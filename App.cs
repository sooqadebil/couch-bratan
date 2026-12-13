using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CouchBratan.Core;
using CouchBratan.Services;
using CouchBratan.UI;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace CouchBratan
{
    public class App : Application
    {
        public static bool Exiting { get; private set; }
        public static System.Windows.Media.ImageSource WindowIcon { get; private set; }

        private static Forms.NotifyIcon _tray;
        private static Forms.ToolStripMenuItem _trayConsole;
        private static LauncherWindow _window;
        private static Icon _icon;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            DispatcherUnhandledException += (_, ex) =>
            {
                Log.Error("Необработанная ошибка", ex.Exception);
                ex.Handled = true;
                try { _window?.Toast("Что-то пошло не так: " + ex.Exception.Message, true); } catch { }
            };
            AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
            {
                Log.Error("Критическая ошибка", ex.ExceptionObject as Exception);
                try { ConsoleMode.ExitOnShutdown(); } catch { }
            };

            AppPaths.Ensure();
            AppSettings.Load();
            Log.Verbose = AppSettings.Current.Debug.VerboseLog;
            Log.Info($"=== Couch Bratan запущен ({string.Join(" ", e.Args)}) ===");
            Library.Load();
            Theme.Apply();

            if (e.Args.Contains("--test-window"))
            {
                // Пустое окно для проверки закрытия с геймпада
                var w = new Window { Title = "Couch Bratan — тестовое окно", Width = 500, Height = 300 };
                w.Closed += (_, __) => { Log.Info("TEST WINDOW closed"); Shutdown(); };
                if (e.Args.Contains("--minimized")) w.WindowState = WindowState.Minimized;
                w.Show();
                if (!e.Args.Contains("--minimized")) w.Activate();
                return;
            }
            if (e.Args.Contains("--test-focus"))
            {
                // «Игра» — тестовое окно из соседнего процесса этого же exe
                int fi = Array.IndexOf(e.Args, "--test-focus");
                var exePath = fi + 1 < e.Args.Length ? e.Args[fi + 1] : System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                var item = new LibraryItem { Name = "Тестовая игра", Path = exePath };
                bool running = GameLauncher.IsRunningNow(item);
                bool focused = GameLauncher.FocusRunning(item);
                System.Threading.Thread.Sleep(500);
                var fg = Native.Win32.GetForegroundWindow();
                Native.Win32.GetWindowThreadProcessId(fg, out uint fgPid);
                Log.Info($"TEST focus: running={running} focused={focused} foregroundPid={fgPid} iconic={Native.Win32.IsIconic(fg)}");
                GameLauncher.StopWatching();
                Shutdown();
                return;
            }
            if (e.Args.Contains("--test-close"))
            {
                CloseForegroundWindow();
                Shutdown();
                return;
            }
            int diag = Array.IndexOf(e.Args, "--diag");
            if (diag >= 0 && diag + 1 < e.Args.Length)
            {
                // Только чтение: что приложение видит в системе
                var sb = new System.Text.StringBuilder();
                var ds = AppSettings.Current.Display;
                if (string.IsNullOrEmpty(ds.TvKey)) DisplayManager.AutoDetect(ds);
                sb.AppendLine($"Settings TV: {ds.TvName} | {ds.TvKey}");
                sb.AppendLine($"Settings Monitor: {ds.MonitorName} | {ds.MonitorKey}");
                sb.AppendLine($"FindTv: {ConsoleMode.FindTv()?.DisplayName ?? "NULL"}");
                foreach (var t in DisplayManager.GetTargets())
                {
                    sb.AppendLine($"- {t.DisplayName} gdi={t.GdiName} avail={t.Available} active={t.Active} primary={t.Primary} path={t.DevicePath}");
                    if (t.Active)
                    {
                        sb.AppendLine($"    current={DisplayManager.GetCurrentMode(t.GdiName)} scale={DisplayManager.GetScale(t)} hdr={DisplayManager.GetHdr(t)} bounds={DisplayManager.Bounds(t.GdiName)}");
                        var modes = DisplayManager.GetModes(t.GdiName);
                        sb.AppendLine("    modes: " + string.Join(", ", modes.Where(m => m.Width >= 1920).Select(m => $"{m.Width}x{m.Height}@{m.Hz}").Distinct()));
                    }
                }
                sb.AppendLine("Audio default: " + AudioManager.GetDefault(false)?.Name);
                foreach (var a in AudioManager.GetOutputs()) sb.AppendLine($"  audio: {a.Name} | {a.Id}");
                sb.AppendLine("Resolved console audio: " + ConsoleMode.ResolveConsoleAudio()?.Name);
                System.IO.File.WriteAllText(e.Args[diag + 1], sb.ToString());
                Shutdown();
                return;
            }
            int tc = Array.IndexOf(e.Args, "--test-console");
            if (tc >= 0)
            {
                // Полный вход в консольный режим и выход через N секунд — проверка на живых экранах
                var ds = AppSettings.Current.Display;
                if (string.IsNullOrEmpty(ds.TvKey)) DisplayManager.AutoDetect(ds);
                ConsoleMode.Error += m => Log.Warn("TEST ERROR: " + m);
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        await ConsoleMode.EnterAsync();
                        Log.Info("TEST console active=" + ConsoleMode.Active);
                        await Task.Delay(int.Parse(e.Args[tc + 1]) * 1000);
                        await ConsoleMode.ExitAsync();
                        Log.Info("TEST console exited, active=" + ConsoleMode.Active);
                    }
                    catch (Exception ex) { Log.Error("TEST console", ex); }
                    Shutdown();
                }));
                return;
            }
            int test = Array.IndexOf(e.Args, "--test-switch");
            if (test >= 0)
            {
                var ds = AppSettings.Current.Display;
                if (string.IsNullOrEmpty(ds.TvKey)) DisplayManager.AutoDetect(ds);
                ConsoleMode.Error += m => Log.Warn("TEST ERROR: " + m);
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        bool ok = await ConsoleMode.TestSwitchAsync(int.Parse(e.Args[test + 1]), s => Log.Info("TEST tick " + s));
                        Log.Info("TEST result " + ok);
                    }
                    catch (Exception ex) { Log.Error("TEST", ex); }
                    Shutdown();
                }));
                return;
            }
            int snap = Array.IndexOf(e.Args, "--snapshot");
            if (snap >= 0 && snap + 1 < e.Args.Length)
            {
                // Режим проверки: только рисует экраны в PNG, ничего не меняет в системе.
                CreateIcons();
                _window = new LauncherWindow();
                if (e.Args.Contains("--import-steam"))
                {
                    var have = Library.Data.Items.Where(i => i.SteamAppId > 0).Select(i => i.SteamAppId).ToHashSet();
                    var added = SteamLibrary.InstalledGames().Where(g => !have.Contains(g.AppId)).Take(12).Select(SteamLibrary.ToItem).ToList();
                    foreach (var i in added) Library.Add(i);
                    if (added.Count > 0) Library.Data.Items[^1].LastPlayed = DateTime.Now.AddHours(-3);
                    if (added.Count > 1) Library.Data.Items[^2].LastPlayed = DateTime.Now.AddDays(-2);
                    Library.Save();
                }
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        foreach (var i in Library.Games.Where(i => !ArtService.Exists(i.Cover)).ToList()) await ArtService.FetchAsync(i);
                        int sw = 1920, sh = 1080;
                        int size = Array.IndexOf(e.Args, "--size");
                        if (size >= 0) { var p = e.Args[size + 1].Split('x'); sw = int.Parse(p[0]); sh = int.Parse(p[1]); }
                        await _window.RenderSnapshotsAsync(e.Args[snap + 1], sw, sh);
                    }
                    catch (Exception ex) { Log.Error("Снимки", ex); }
                    Exiting = true;
                    Shutdown();
                }));
                return;
            }

            ConsoleMode.RecoverAfterCrash();

            var s = AppSettings.Current;
            if (!s.FirstRunDone)
            {
                DisplayManager.AutoDetect(s.Display);
                s.FirstRunDone = true;
                Log.Info($"Первый запуск: ТВ = {s.Display.TvName}, монитор = {s.Display.MonitorName}");
                AppSettings.Save();
            }
            else if (DisplayManager.Find(s.Display.TvKey, s.Display.TvName) == null && string.IsNullOrEmpty(s.Display.TvKey))
            {
                DisplayManager.AutoDetect(s.Display);
                AppSettings.Save();
            }
            Autostart.Apply(s.Power.Autostart);

            CreateIcons();
            _window = new LauncherWindow();
            new WindowInteropHelper(_window).EnsureHandle();

            HotkeyService.Init();
            RegisterHotkeys();
            GamepadService.Start(Dispatcher);
            GamepadService.ToggleCombo += () => Toggle();
            GamepadService.CloseCombo += CloseForegroundWindow;

            ConsoleMode.StateChanged += active => Dispatcher.BeginInvoke(new Action(() => OnConsoleChanged(active)));
            ConsoleMode.Error += msg => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_window.IsVisible) _window.Toast(msg, true); else TrayBalloon(msg, true);
            }));

            CreateTray();
            ListenForSignals();
            SystemEvents.SessionEnding += (_, __) => { try { ConsoleMode.ExitOnShutdown(); } catch { } };

            if (e.Args.Contains("--console"))
            {
                // Даём Windows и ТВ проснуться после входа в систему
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                t.Tick += (_, __) => { t.Stop(); _ = ConsoleMode.EnterAsync(); };
                t.Start();
            }
            else if (!e.Args.Contains("--tray"))
            {
                _window.ShowWindowed();
            }
        }

        private void OnConsoleChanged(bool active)
        {
            if (_trayConsole != null) _trayConsole.Checked = active;
            if (active)
            {
                Theme.Apply();
                _window.ApplyAppearance();
                _window.ShowConsole(ConsoleMode.TvGdiName);
                if (AppSettings.Current.Launch.PreStartSteam) Task.Run(GameLauncher.EnsureSteamRunning);
            }
            else
            {
                _window.LeaveConsole();
                TrayBalloon("Консольный режим выключен, экраны возвращены.", false);
            }
        }

        public static void Toggle()
        {
            if (ConsoleMode.Busy) return;
            Log.Info("Переключение режима");
            _ = ConsoleMode.ToggleAsync();
        }

        /// <summary>Комбинация геймпада «закрыть игру»: нажать Alt+F4 в активном окне.</summary>
        public static void CloseForegroundWindow()
        {
            var fg = Native.Win32.GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            Native.Win32.GetWindowThreadProcessId(fg, out uint pid);
            var cls = new System.Text.StringBuilder(256);
            Native.Win32.GetClassName(fg, cls, cls.Capacity);
            string name = "";
            try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); name = p.ProcessName; } catch { }

            // Лаунчер не закрываем, а на рабочем столе и панели задач Alt+F4 открыл бы окно выключения Windows
            bool own = pid == (uint)Environment.ProcessId;
            string c = cls.ToString();
            bool shell = c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "Progman" || c == "WorkerW";
            if (own || shell)
            {
                Log.Info($"Alt+F4 с геймпада пропущен: активно {(own ? "окно лаунчера" : "рабочий стол или панель задач")}");
                SoundService.Play(UiSound.Error);
                return;
            }

            Log.Info($"Alt+F4 с геймпада: {name} ({c})");
            GamepadService.Pulse();
            const byte VK_MENU = 0x12, VK_F4 = 0x73;
            const uint KEYUP = 0x0002;
            Native.Win32.keybd_event(VK_MENU, 0x38, 0, UIntPtr.Zero);
            Native.Win32.keybd_event(VK_F4, 0x3E, 0, UIntPtr.Zero);
            Native.Win32.keybd_event(VK_F4, 0x3E, KEYUP, UIntPtr.Zero);
            Native.Win32.keybd_event(VK_MENU, 0x38, KEYUP, UIntPtr.Zero);
        }

        public static void RegisterHotkeys()
        {
            HotkeyService.UnregisterAll();
            var c = AppSettings.Current.Control;
            if (!string.IsNullOrEmpty(c.ToggleHotkey)) HotkeyService.Register(c.ToggleHotkey, Toggle);
            if (!string.IsNullOrEmpty(c.EmergencyHotkey)) HotkeyService.Register(c.EmergencyHotkey, () => _ = ConsoleMode.EmergencyRestoreAsync());
        }

        /// <summary>Применить настройки, которые действуют вне интерфейса.</summary>
        public static void ApplySettings()
        {
            var s = AppSettings.Current;
            Log.Verbose = s.Debug.VerboseLog;
            Autostart.Apply(s.Power.Autostart);
            RegisterHotkeys();
            Theme.Apply();
        }

        public static void Quit()
        {
            Exiting = true;
            Log.Info("Выход из Couch Bratan");
            try { ConsoleMode.ExitOnShutdown(); } catch { }
            try { Native.Win32.SetTaskbarVisible(true); } catch { }
            HotkeyService.UnregisterAll();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            Current.Shutdown();
        }

        // ---------------- сигналы от второй копии ----------------

        private void ListenForSignals()
        {
            var show = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
            var toggle = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ToggleEventName);
            var th = new Thread(() =>
            {
                var handles = new WaitHandle[] { show, toggle };
                while (true)
                {
                    int i = WaitHandle.WaitAny(handles);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (i == 0) _window.ShowWindowed();
                        else Toggle();
                    }));
                }
            }) { IsBackground = true, Name = "Signals" };
            th.Start();
        }

        // ---------------- трей ----------------

        private void CreateTray()
        {
            var menu = new Forms.ContextMenuStrip();
            _trayConsole = new Forms.ToolStripMenuItem("Консольный режим", null, (_, __) => Toggle()) { CheckOnClick = false };
            menu.Items.Add(_trayConsole);
            menu.Items.Add("Открыть лаунчер", null, (_, __) => _window.ShowWindowed());
            menu.Items.Add("Настройки", null, (_, __) => { _window.ShowWindowed(); _window.OpenSettings(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Вернуть экраны на монитор", null, (_, __) => _ = ConsoleMode.EmergencyRestoreAsync());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Выход", null, (_, __) => Quit());
            _tray = new Forms.NotifyIcon
            {
                Icon = _icon,
                Text = "Couch Bratan",
                ContextMenuStrip = menu,
                Visible = true,
            };
            _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) _window.ShowWindowed(); };
        }

        public static void TrayBalloon(string text, bool error)
        {
            if (_tray == null) return;
            try
            {
                _tray.BalloonTipTitle = "Couch Bratan";
                _tray.BalloonTipText = text.Length > 250 ? text.Substring(0, 250) : text;
                _tray.BalloonTipIcon = error ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info;
                _tray.ShowBalloonTip(4000);
            }
            catch { }
        }

        // ---------------- значок ----------------

        public static Bitmap DrawLogo(int size)
        {
            var bmp = new Bitmap(size, size);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float s = size;
            using (var bg = RoundRect(0, 0, s, s, s * 0.24f))
            using (var brush = new LinearGradientBrush(new PointF(0, 0), new PointF(0, s), Color.FromArgb(58, 58, 70), Color.FromArgb(22, 22, 28)))
                g.FillPath(brush, bg);
            using var white = new SolidBrush(Color.White);
            // Диван: спинка, сиденье, подлокотники, ножки
            using (var back = RoundRect(s * 0.24f, s * 0.26f, s * 0.52f, s * 0.26f, s * 0.07f)) g.FillPath(white, back);
            using (var seat = RoundRect(s * 0.2f, s * 0.48f, s * 0.6f, s * 0.17f, s * 0.05f)) g.FillPath(white, seat);
            using (var armL = RoundRect(s * 0.12f, s * 0.4f, s * 0.14f, s * 0.27f, s * 0.06f)) g.FillPath(white, armL);
            using (var armR = RoundRect(s * 0.74f, s * 0.4f, s * 0.14f, s * 0.27f, s * 0.06f)) g.FillPath(white, armR);
            g.FillRectangle(white, s * 0.2f, s * 0.66f, s * 0.06f, s * 0.08f);
            g.FillRectangle(white, s * 0.74f, s * 0.66f, s * 0.06f, s * 0.08f);
            return bmp;
        }

        private static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static void CreateIcons()
        {
            using var small = DrawLogo(32);
            _icon = Icon.FromHandle(small.GetHicon());
            using var big = DrawLogo(256);
            using var ms = new System.IO.MemoryStream();
            big.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            ms.Position = 0;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            WindowIcon = bi;
        }
    }
}
