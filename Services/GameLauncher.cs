using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CouchBratan.Core;
using CouchBratan.Native;
using Microsoft.Win32;

namespace CouchBratan.Services
{
    public static class GameLauncher
    {
        public static LibraryItem Current { get; private set; }
        public static bool GameRunning { get; private set; }

        /// <summary>Игра запущена (процесс найден).</summary>
        public static event Action<LibraryItem> Detected;
        /// <summary>Игра закрылась (или не запустилась за отведённое время).</summary>
        public static event Action<LibraryItem, bool> Finished;
        public static event Action<string> Failed;

        private static CancellationTokenSource _cts;
        private static Process _siteProcess;

        private static readonly HashSet<string> IgnoredProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "steam", "steamwebhelper", "steamservice", "gameoverlayui", "gameoverlayui64", "CrashReportClient",
            "UnityCrashHandler64", "UnityCrashHandler32", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "CouchBratan",
        };

        // ---------------- сайты ----------------

        public static void OpenSite(LibraryItem item)
        {
            var b = AppSettings.Current.Browser;
            var url = string.IsNullOrWhiteSpace(item.Url) ? item.Path : item.Url;
            if (string.IsNullOrWhiteSpace(url)) { Failed?.Invoke("У сайта не указан адрес"); return; }
            if (!url.Contains("://")) url = "https://" + url;
            Library.MarkPlayed(item);
            try
            {
                string exe = b.Browser switch
                {
                    "chrome" => AppPath("chrome.exe"),
                    "edge" => AppPath("msedge.exe"),
                    "custom" => b.CustomPath,
                    _ => null,
                };
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                {
                    if (b.Browser != "default") Log.Warn("Браузер не найден, открываю браузером по умолчанию");
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    return;
                }
                var args = new List<string>();
                if (b.SeparateProfile) args.Add($"--user-data-dir=\"{AppPaths.BrowserProfileDir}\"");
                args.Add("--no-first-run");
                switch (b.Mode)
                {
                    case "kiosk": args.Add("--kiosk"); break;
                    case "fullscreen": args.Add("--start-fullscreen"); args.Add("--new-window"); break;
                    default: args.Add("--new-window"); break;
                }
                args.Add($"\"{url}\"");
                _siteProcess = Process.Start(new ProcessStartInfo(exe, string.Join(" ", args)) { UseShellExecute = false });
                Log.Info($"Открыт сайт {url}");
            }
            catch (Exception ex)
            {
                Log.Error("Открытие сайта", ex);
                Failed?.Invoke("Не удалось открыть сайт: " + ex.Message);
            }
        }

        /// <summary>Закрывает браузер, открытый лаунчером (только отдельный профиль).</summary>
        public static void CloseSiteBrowser()
        {
            var b = AppSettings.Current.Browser;
            if (!b.CloseOnReturn || !b.SeparateProfile) return;
            try
            {
                if (_siteProcess != null && !_siteProcess.HasExited) _siteProcess.Kill(true);
            }
            catch { }
            _siteProcess = null;
        }

        public static string AppPath(string exe)
        {
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using var k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                    if (k?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
                }
                catch { }
            }
            var candidates = exe == "chrome.exe"
                ? new[] { @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe" }
                : new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" };
            return candidates.FirstOrDefault(File.Exists);
        }

        // ---------------- игры ----------------

        public static bool Launch(LibraryItem item)
        {
            if (item.IsSite) { OpenSite(item); return true; }
            var s = AppSettings.Current.Launch;
            try
            {
                ConsoleMode.ApplyGameOverride(item);
                if (item.IsSteam && string.IsNullOrWhiteSpace(item.Path))
                {
                    if (s.SteamLaunch == "exe" && File.Exists(SteamLibrary.SteamExe))
                        Process.Start(new ProcessStartInfo(SteamLibrary.SteamExe, $"-applaunch {item.SteamAppId} {item.Args}".Trim()) { UseShellExecute = false });
                    else
                        Process.Start(new ProcessStartInfo($"steam://rungameid/{item.SteamAppId}") { UseShellExecute = true });
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(item.Path)) { Failed?.Invoke("У игры не указан файл запуска"); return false; }
                    var psi = new ProcessStartInfo(item.Path)
                    {
                        UseShellExecute = true,
                        Arguments = item.Args ?? "",
                        WorkingDirectory = !string.IsNullOrWhiteSpace(item.WorkDir) ? item.WorkDir : SafeDir(item.Path),
                    };
                    if (item.RunAsAdmin) psi.Verb = "runas";
                    Process.Start(psi);
                }
                Log.Info($"Запуск «{item.Name}»");
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                Failed?.Invoke("Запуск отменён (нет прав администратора)");
                ConsoleMode.RevertGameOverride();
                return false;
            }
            catch (Exception ex)
            {
                Log.Error("Запуск игры", ex);
                Failed?.Invoke("Не удалось запустить: " + ex.Message);
                ConsoleMode.RevertGameOverride();
                return false;
            }

            Library.MarkPlayed(item);
            Current = item;
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            var ui = SynchronizationContext.Current;
            Task.Run(() => Watch(item, token, ui));
            return true;
        }

        private static string SafeDir(string path)
        {
            try { return Path.GetDirectoryName(path) ?? ""; } catch { return ""; }
        }

        /// <summary>Перестать ждать игру (лаунчер возвращается, игра продолжает работать).</summary>
        public static void StopWatching()
        {
            _cts?.Cancel();
            GameRunning = false;
            Current = null;
            ConsoleMode.RevertGameOverride();
        }

        private class WatchSpec
        {
            public string Folder;
            public HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private static WatchSpec BuildSpec(LibraryItem item)
        {
            var s = AppSettings.Current.Launch;
            var spec = new WatchSpec();
            if (!string.IsNullOrWhiteSpace(item.WatchProcess))
            {
                foreach (var n in item.WatchProcess.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    spec.Names.Add(Path.GetFileNameWithoutExtension(n.Trim()));
                return spec;
            }
            string target = item.Path;
            if (!string.IsNullOrEmpty(target) && target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                target = ArtService.ResolveShortcut(target).target;

            if (item.IsSteam && !string.IsNullOrEmpty(item.SteamInstallDir) && string.IsNullOrWhiteSpace(item.Path))
            {
                spec.Folder = item.SteamInstallDir;
                return spec;
            }
            if (s.DetectMode == "exe" && !string.IsNullOrEmpty(target))
            {
                spec.Names.Add(Path.GetFileNameWithoutExtension(target));
                return spec;
            }
            if (!string.IsNullOrEmpty(target) && File.Exists(target))
            {
                var dir = new DirectoryInfo(Path.GetDirectoryName(target));
                var generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bin", "x64", "x86", "win64", "win32", "binaries", "retail", "game", "bin64", "bin32" };
                while (dir.Parent != null && generic.Contains(dir.Name) && dir.Parent.Parent != null) dir = dir.Parent;
                spec.Folder = dir.FullName;
                spec.Names.Add(Path.GetFileNameWithoutExtension(target));
            }
            else if (!string.IsNullOrEmpty(target))
            {
                spec.Names.Add(Path.GetFileNameWithoutExtension(target));
            }
            return spec;
        }

        /// <summary>Работает ли игра сейчас (в том числе запущенная не из лаунчера).</summary>
        public static bool IsRunningNow(LibraryItem item)
        {
            try
            {
                var spec = BuildSpec(item);
                if (string.IsNullOrEmpty(spec.Folder) && spec.Names.Count == 0) return false;
                return IsRunning(spec);
            }
            catch { return false; }
        }

        /// <summary>
        /// Перевести фокус на окно уже запущенной игры: развернуть, если свёрнуто, и вывести на передний план.
        /// Если игру запускали не из лаунчера — заодно начать следить за ней, чтобы после закрытия вернуться.
        /// </summary>
        public static bool FocusRunning(LibraryItem item)
        {
            var spec = BuildSpec(item);
            var pids = MatchingPids(spec);
            if (pids.Count == 0) return false;

            // Главное окно игры: видимое, верхнего уровня, не служебное, с заголовком; берём самое большое
            IntPtr best = IntPtr.Zero;
            long bestArea = -1;
            Win32.EnumWindows((h, _) =>
            {
                Win32.GetWindowThreadProcessId(h, out uint pid);
                if (!pids.Contains((int)pid)) return true;
                if (!Win32.IsWindowVisible(h)) return true;
                if (Win32.GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
                long ex = Win32.GetWindowLongPtr(h, -20 /* GWL_EXSTYLE */).ToInt64();
                if ((ex & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return true;
                if (Win32.GetWindowTextLength(h) == 0 && !Win32.IsIconic(h)) return true;
                Win32.GetWindowRect(h, out var r);
                long area = Win32.IsIconic(h) ? 1 : (long)(r.Right - r.Left) * (r.Bottom - r.Top);
                if (area > bestArea) { bestArea = area; best = h; }
                return true;
            }, IntPtr.Zero);

            if (best == IntPtr.Zero)
            {
                Log.Info($"«{item.Name}» запущена, но окно не найдено");
                return false;
            }
            Win32.ForceForeground(best);
            Log.Info($"Фокус на уже запущенную «{item.Name}»");

            if (!GameRunning || Current?.Id != item.Id)
            {
                Current = item;
                _cts?.Cancel();
                _cts = new CancellationTokenSource();
                var token = _cts.Token;
                var ui = SynchronizationContext.Current;
                Task.Run(() => Watch(item, token, ui));
            }
            return true;
        }

        private static HashSet<int> MatchingPids(WatchSpec spec)
        {
            var result = new HashSet<int>();
            int me = Environment.ProcessId;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == me || p.Id <= 4 || IgnoredProcesses.Contains(p.ProcessName)) continue;
                    if (spec.Names.Contains(p.ProcessName)) { result.Add(p.Id); continue; }
                    if (!string.IsNullOrEmpty(spec.Folder))
                    {
                        var path = Win32.ProcessPath(p.Id);
                        if (path != null && path.StartsWith(spec.Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) result.Add(p.Id);
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return result;
        }

        private static bool IsRunning(WatchSpec spec)
        {
            int me = Environment.ProcessId;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == me || p.Id <= 4 || IgnoredProcesses.Contains(p.ProcessName)) continue;
                    if (spec.Names.Contains(p.ProcessName)) return true;
                    if (!string.IsNullOrEmpty(spec.Folder))
                    {
                        var path = Win32.ProcessPath(p.Id);
                        if (path != null && path.StartsWith(spec.Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return false;
        }

        private static void Watch(LibraryItem item, CancellationToken token, SynchronizationContext ui)
        {
            void Post(Action a) { if (ui != null) ui.Post(_ => a(), null); else a(); }
            var spec = BuildSpec(item);
            Log.Debug($"Отслеживание «{item.Name}»: папка={spec.Folder}, процессы={string.Join(",", spec.Names)}");
            if (string.IsNullOrEmpty(spec.Folder) && spec.Names.Count == 0)
            {
                Post(() => { Current = null; Finished?.Invoke(item, false); });
                return;
            }
            var timeout = TimeSpan.FromSeconds(Math.Max(10, AppSettings.Current.Launch.LaunchTimeoutSec));
            var sw = Stopwatch.StartNew();
            bool found = false;
            while (!token.IsCancellationRequested && sw.Elapsed < timeout)
            {
                if (IsRunning(spec)) { found = true; break; }
                Thread.Sleep(1000);
            }
            if (token.IsCancellationRequested) return;
            if (!found)
            {
                Log.Warn($"«{item.Name}»: процесс игры не найден за {timeout.TotalSeconds:0} с");
                Post(() => { Current = null; GameRunning = false; ConsoleMode.RevertGameOverride(); Finished?.Invoke(item, false); });
                return;
            }
            Log.Info($"«{item.Name}» запущена");
            Post(() => { GameRunning = true; Detected?.Invoke(item); });
            int misses = 0;
            while (!token.IsCancellationRequested)
            {
                Thread.Sleep(2000);
                if (IsRunning(spec)) misses = 0;
                else if (++misses >= 2) break;
            }
            if (token.IsCancellationRequested) return;
            Log.Info($"«{item.Name}» закрыта");
            Post(() =>
            {
                GameRunning = false;
                Current = null;
                ConsoleMode.RevertGameOverride();
                Finished?.Invoke(item, true);
            });
        }

        public static void EnsureSteamRunning()
        {
            try
            {
                if (SteamLibrary.IsRunning()) return;
                var exe = SteamLibrary.SteamExe;
                if (File.Exists(exe))
                {
                    Process.Start(new ProcessStartInfo(exe, "-silent") { UseShellExecute = false });
                    Log.Info("Steam запущен заранее");
                }
            }
            catch (Exception ex) { Log.Warn("Запуск Steam: " + ex.Message); }
        }
    }
}
