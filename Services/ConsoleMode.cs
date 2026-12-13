using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CouchBratan.Core;
using CouchBratan.Native;
using Microsoft.Win32;

namespace CouchBratan.Services
{
    public class ConsoleState
    {
        public bool Active { get; set; }
        public List<string> ActiveKeys { get; set; } = new List<string>();
        public string PrimaryKey { get; set; } = "";
        public string AudioId { get; set; } = "";
        public string CommAudioId { get; set; } = "";
        public int Volume { get; set; } = -1;
        public bool TaskbarHidden { get; set; }
        public int? PrevToastEnabled { get; set; }
        public int? TvPrevScale { get; set; }
        public bool? TvPrevHdr { get; set; }
        public string TvGdi { get; set; } = "";
        // Режим монитора до входа — чтобы вернуть его частоту (144 Гц), когда после выхода включаем только монитор
        public int MonitorW { get; set; }
        public int MonitorH { get; set; }
        public int MonitorHz { get; set; }
    }

    public static class ConsoleMode
    {
        public static bool Active { get; private set; }
        public static bool Busy { get; private set; }
        public static string TvGdiName => _state?.TvGdi ?? "";

        public static event Action<bool> StateChanged;
        public static event Action<string> Error;
        public static event Action<string> Status;

        private static ConsoleState _state;
        private static DisplaySnapshot _snapshot;
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        // Режим ТВ до переопределения для конкретной игры
        private static DisplayModeInfo? _gamePrevMode;
        private static bool? _gamePrevHdr;

        private const string ToastKey = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";

        public static DisplayTarget FindTv()
        {
            var s = AppSettings.Current.Display;
            return DisplayManager.Find(s.TvKey, s.TvName);
        }

        public static Task ToggleAsync() => Active ? ExitAsync() : EnterAsync();

        public static async Task<bool> EnterAsync()
        {
            if (!await Gate.WaitAsync(0)) return false;
            Busy = true;
            try
            {
                if (Active) return true;
                return await Task.Run(EnterCore);
            }
            catch (Exception ex)
            {
                Log.Error("Вход в консольный режим", ex);
                Error?.Invoke("Не удалось включить консольный режим: " + ex.Message);
                return false;
            }
            finally { Busy = false; Gate.Release(); }
        }

        private static bool EnterCore()
        {
            var settings = AppSettings.Current;
            var s = settings.Display;
            var tv = FindTv();
            if (tv == null || (!tv.Available && !tv.Active))
            {
                var name = string.IsNullOrEmpty(s.TvName) ? "ТВ" : s.TvName;
                Log.Warn("ТВ не найден, переключение отменено");
                Error?.Invoke($"Телевизор «{name}» не найден. Включите его и попробуйте снова. Экраны не менялись.");
                return false;
            }
            if (s.CheckTvBeforeSwitch && !tv.Available && !tv.Active)
            {
                Error?.Invoke("Телевизор не отдаёт сигнал. Экраны не менялись.");
                return false;
            }

            Log.Info("=== Вход в консольный режим ===");
            Status?.Invoke("Переключаюсь на телевизор…");
            _snapshot = DisplayManager.Capture();
            _state = new ConsoleState
            {
                Active = true,
                ActiveKeys = _snapshot.ActiveKeys,
                PrimaryKey = _snapshot.PrimaryKey,
            };
            var monBefore = DisplayManager.Find(s.MonitorKey, s.MonitorName);
            if (monBefore != null && monBefore.Active)
            {
                var mm = DisplayManager.GetCurrentMode(monBefore.GdiName);
                if (mm.HasValue) { _state.MonitorW = mm.Value.Width; _state.MonitorH = mm.Value.Height; _state.MonitorHz = mm.Value.Hz; }
            }
            var prevAudio = AudioManager.GetDefault();
            var prevComm = AudioManager.GetDefault(true);
            _state.AudioId = prevAudio?.Id ?? "";
            _state.CommAudioId = prevComm?.Id ?? "";
            _state.Volume = AudioManager.GetVolume();
            SaveState();

            bool ok;
            switch (s.MonitorBehavior)
            {
                case "extend":
                    var mon = DisplayManager.Find(s.MonitorKey, s.MonitorName);
                    ok = mon != null && mon.Key != tv.Key ? DisplayManager.Extend(tv, mon) : DisplayManager.ShowOnly(tv);
                    break;
                case "clone":
                    ok = DisplayManager.Clone();
                    break;
                default:
                    ok = tv.Active && DisplayManager.GetTargets().Count(t => t.Active) == 1 || DisplayManager.ShowOnly(tv);
                    break;
            }
            if (!ok)
            {
                Error?.Invoke("Windows не дала переключить экраны. Всё осталось как было.");
                DisplayManager.Restore(_snapshot);
                ClearState();
                return false;
            }

            Thread.Sleep(Math.Max(0, s.SwitchDelaySec) * 1000);
            tv = WaitTvActive(10000);
            if (tv != null)
            {
                _state.TvGdi = tv.GdiName;
                if (s.MonitorBehavior != "clone")
                    DisplayManager.SetMode(tv.GdiName, s.TvWidth, s.TvHeight, s.TvHz);
                tv = FindTv() ?? tv;
                var scale = DisplayManager.GetScale(tv);
                if (scale.HasValue && scale.Value.current != s.TvScale)
                {
                    _state.TvPrevScale = scale.Value.current;
                    DisplayManager.SetScale(tv, s.TvScale);
                }
                if (s.Hdr != "keep")
                {
                    var hdr = DisplayManager.GetHdr(tv);
                    if (hdr.HasValue && hdr.Value.supported && hdr.Value.enabled != (s.Hdr == "on"))
                    {
                        _state.TvPrevHdr = hdr.Value.enabled;
                        DisplayManager.SetHdr(tv, s.Hdr == "on");
                    }
                }
            }

            // Звук
            var a = settings.Audio;
            var target = ResolveConsoleAudio();
            if (target != null)
            {
                AudioManager.SetDefault(target.Id, a.SwitchCommunications);
                if (a.VolumeOnEnter >= 0) { Thread.Sleep(200); AudioManager.SetVolume(a.VolumeOnEnter); }
            }
            else Log.Warn("Аудиоустройство ТВ не найдено");

            var power = settings.Power;
            if (power.SuppressNotifications)
            {
                try
                {
                    using var k = Registry.CurrentUser.CreateSubKey(ToastKey);
                    _state.PrevToastEnabled = k.GetValue("ToastEnabled") as int? ?? 1;
                    k.SetValue("ToastEnabled", 0, RegistryValueKind.DWord);
                }
                catch (Exception ex) { Log.Warn("Уведомления: " + ex.Message); }
            }
            if (power.HideTaskbar)
            {
                Win32.SetTaskbarVisible(false);
                _state.TaskbarHidden = true;
            }

            SaveState();
            Active = true;
            Log.Info("Консольный режим включён");
            StateChanged?.Invoke(true);
            return true;
        }

        public static AudioDevice ResolveConsoleAudio()
        {
            var a = AppSettings.Current.Audio;
            var outs = AudioManager.GetOutputs();
            var dev = outs.FirstOrDefault(o => o.Id == a.ConsoleDeviceId);
            if (dev != null) return dev;
            var tvName = AppSettings.Current.Display.TvName;
            if (!string.IsNullOrEmpty(tvName))
                dev = outs.FirstOrDefault(o => o.Name.IndexOf(tvName, StringComparison.OrdinalIgnoreCase) >= 0);
            return dev ?? outs.FirstOrDefault(o => o.Name.IndexOf("NVIDIA High Definition", StringComparison.OrdinalIgnoreCase) >= 0
                                                || o.Name.IndexOf("HDMI", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public static async Task ExitAsync()
        {
            await Gate.WaitAsync();
            Busy = true;
            try
            {
                if (!Active && _state == null) return;
                await Task.Run(ExitCore);
            }
            catch (Exception ex)
            {
                Log.Error("Выход из консольного режима", ex);
                Error?.Invoke("Ошибка при возврате экранов: " + ex.Message);
            }
            finally { Busy = false; Gate.Release(); }
        }

        private static void ExitCore()
        {
            Log.Info("=== Выход из консольного режима ===");
            var st = _state ?? new ConsoleState();
            var settings = AppSettings.Current;
            StateChanged?.Invoke(false);

            // Звук
            try
            {
                if (settings.Audio.ExitMode == "device" && !string.IsNullOrEmpty(settings.Audio.ExitDeviceId))
                    AudioManager.SetDefault(settings.Audio.ExitDeviceId, settings.Audio.SwitchCommunications);
                else if (!string.IsNullOrEmpty(st.AudioId))
                {
                    AudioManager.SetDefault(st.AudioId, false);
                    if (!string.IsNullOrEmpty(st.CommAudioId)) AudioManager.SetCommunicationsDefault(st.CommAudioId);
                }
                if (st.Volume >= 0 && settings.Audio.VolumeOnEnter >= 0) AudioManager.SetVolume(st.Volume);
            }
            catch (Exception ex) { Log.Warn("Восстановление звука: " + ex.Message); }

            if (st.PrevToastEnabled.HasValue)
            {
                try
                {
                    using var k = Registry.CurrentUser.CreateSubKey(ToastKey);
                    k.SetValue("ToastEnabled", st.PrevToastEnabled.Value, RegistryValueKind.DWord);
                }
                catch { }
            }
            if (st.TaskbarHidden) Win32.SetTaskbarVisible(true);

            var tv = FindTv();
            if (tv != null && tv.Active)
            {
                if (st.TvPrevHdr.HasValue) DisplayManager.SetHdr(tv, st.TvPrevHdr.Value);
                if (st.TvPrevScale.HasValue) DisplayManager.SetScale(tv, st.TvPrevScale.Value);
            }

            bool restored = false;
            if (settings.Display.ExitDisplays == "monitor") restored = MonitorOnly(st);
            if (!restored)
                restored = _snapshot != null ? DisplayManager.Restore(_snapshot) : DisplayManager.RestoreByKeys(st.ActiveKeys, st.PrimaryKey);
            if (!restored)
            {
                var s = settings.Display;
                var keys = new List<string> { s.MonitorKey };
                restored = DisplayManager.RestoreByKeys(keys, s.MonitorKey);
            }
            Log.Info(restored ? "Экраны восстановлены" : "Экраны восстановить не удалось");

            Active = false;
            _snapshot = null;
            _gamePrevMode = null;
            _gamePrevHdr = null;
            ClearState();
            Log.Info("Консольный режим выключен");
        }

        /// <summary>Аварийный возврат: всё на монитор без лишних проверок.</summary>
        public static async Task EmergencyRestoreAsync()
        {
            Log.Warn("Аварийный возврат на монитор");
            if (Active || _state != null) { await ExitAsync(); return; }
            await Task.Run(() =>
            {
                Win32.SetTaskbarVisible(true);
                var s = AppSettings.Current.Display;
                if (!DisplayManager.RestoreByKeys(new List<string> { s.MonitorKey }, s.MonitorKey))
                    DisplayManager.RestoreByKeys(new List<string>(), "");
            });
        }

        /// <summary>Если прошлый запуск завершился аварийно в консольном режиме, вернуть всё назад.</summary>
        public static void RecoverAfterCrash()
        {
            try
            {
                if (!File.Exists(AppPaths.StateFile)) return;
                var st = JsonStore.Load<ConsoleState>(AppPaths.StateFile);
                if (!st.Active) { ClearState(); return; }
                if (!AppSettings.Current.Power.RestoreOnExitOrCrash) { ClearState(); return; }
                Log.Warn("Найден незавершённый консольный режим, восстанавливаю");
                _state = st;
                _snapshot = null;
                ExitCore();
            }
            catch (Exception ex) { Log.Error("Восстановление после сбоя", ex); }
        }

        /// <summary>Синхронный выход при закрытии программы.</summary>
        public static void ExitOnShutdown()
        {
            if (!Active) return;
            if (!AppSettings.Current.Power.RestoreOnExitOrCrash) return;
            try { ExitCore(); } catch (Exception ex) { Log.Error("Выход при закрытии", ex); }
        }

        private static void SaveState()
        {
            if (_state != null) JsonStore.Save(AppPaths.StateFile, _state);
        }

        private static void ClearState()
        {
            _state = null;
            try { File.Delete(AppPaths.StateFile); } catch { }
        }

        // ---- Переопределение режима ТВ для игры ----
        public static void ApplyGameOverride(LibraryItem item)
        {
            if (!Active || item == null || !item.OverrideTv) return;
            var tv = FindTv();
            if (tv == null || !tv.Active) return;
            _gamePrevMode = DisplayManager.GetCurrentMode(tv.GdiName);
            DisplayManager.SetMode(tv.GdiName, item.OvWidth, item.OvHeight, item.OvHz);
            if (item.OvHdr != "keep")
            {
                var hdr = DisplayManager.GetHdr(tv);
                if (hdr.HasValue && hdr.Value.supported && hdr.Value.enabled != (item.OvHdr == "on"))
                {
                    _gamePrevHdr = hdr.Value.enabled;
                    DisplayManager.SetHdr(tv, item.OvHdr == "on");
                }
            }
        }

        public static void RevertGameOverride()
        {
            if (!_gamePrevMode.HasValue && !_gamePrevHdr.HasValue) return;
            var tv = FindTv();
            if (tv != null && tv.Active)
            {
                if (_gamePrevMode.HasValue)
                    DisplayManager.SetMode(tv.GdiName, _gamePrevMode.Value.Width, _gamePrevMode.Value.Height, _gamePrevMode.Value.Hz);
                if (_gamePrevHdr.HasValue) DisplayManager.SetHdr(tv, _gamePrevHdr.Value);
            }
            _gamePrevMode = null;
            _gamePrevHdr = null;
        }

        /// <summary>Применить текущие настройки экрана ТВ без выхода из режима.</summary>
        public static Task ReapplyTvSettingsAsync() => Task.Run(() =>
        {
            if (!Active) return;
            var s = AppSettings.Current.Display;
            var tv = FindTv();
            if (tv == null || !tv.Active) return;
            if (s.MonitorBehavior != "clone") DisplayManager.SetMode(tv.GdiName, s.TvWidth, s.TvHeight, s.TvHz);
            tv = FindTv() ?? tv;
            var sc = DisplayManager.GetScale(tv);
            if (sc.HasValue && sc.Value.current != s.TvScale) DisplayManager.SetScale(tv, s.TvScale);
            if (s.Hdr != "keep")
            {
                var hdr = DisplayManager.GetHdr(tv);
                if (hdr.HasValue && hdr.Value.supported && hdr.Value.enabled != (s.Hdr == "on")) DisplayManager.SetHdr(tv, s.Hdr == "on");
            }
        });

        /// <summary>Пробное переключение экранов на ТВ на заданное время.</summary>
        /// <summary>После выхода оставить включённым только монитор: ТВ отключается от рабочего стола.</summary>
        private static bool MonitorOnly(ConsoleState st)
        {
            var s = AppSettings.Current.Display;
            var mon = DisplayManager.Find(s.MonitorKey, s.MonitorName);
            if (mon == null || !mon.Available && !mon.Active)
            {
                Log.Warn("Монитор не найден, возвращаю экраны как было до входа");
                return false;
            }
            if (!DisplayManager.ShowOnly(mon)) return false;

            // Ждём, пока монитор станет активным, и возвращаем ему прежний режим (частоту)
            var sw = System.Diagnostics.Stopwatch.StartNew();
            DisplayTarget fresh = null;
            while (sw.ElapsedMilliseconds < 8000)
            {
                fresh = DisplayManager.Find(s.MonitorKey, s.MonitorName);
                if (fresh != null && fresh.Active && !string.IsNullOrEmpty(fresh.GdiName) && DisplayManager.GetModes(fresh.GdiName).Count > 0) break;
                fresh = null;
                Thread.Sleep(250);
            }
            if (fresh == null) { Log.Warn("Монитор не стал активным после переключения"); return false; }
            if (st.MonitorW > 0) DisplayManager.SetMode(fresh.GdiName, st.MonitorW, st.MonitorH, st.MonitorHz);
            Log.Info("Экраны: оставлен только монитор " + fresh.DisplayName);
            return true;
        }

        /// <summary>Ждать, пока Windows включит ТВ как активный экран (после смены схемы это занимает разное время).</summary>
        private static DisplayTarget WaitTvActive(int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                var tv = FindTv();
                if (tv != null && tv.Active && !string.IsNullOrEmpty(tv.GdiName) && DisplayManager.GetModes(tv.GdiName).Count > 0)
                {
                    Log.Info($"ТВ активен через {sw.ElapsedMilliseconds} мс: {tv.GdiName}, режим {DisplayManager.GetCurrentMode(tv.GdiName)}");
                    return tv;
                }
                if (sw.ElapsedMilliseconds > timeoutMs)
                {
                    Log.Warn("ТВ так и не стал активным: " + string.Join("; ", DisplayManager.GetTargets().Select(x => $"{x.DisplayName} active={x.Active} gdi={x.GdiName}")));
                    return null;
                }
                Thread.Sleep(250);
            }
        }

        public static async Task<bool> TestSwitchAsync(int seconds, Action<int> tick)
        {
            if (Active || !await Gate.WaitAsync(0)) return false;
            Busy = true;
            try
            {
                var tv = FindTv();
                if (tv == null || (!tv.Available && !tv.Active))
                {
                    Error?.Invoke("Телевизор не найден, тест отменён.");
                    return false;
                }
                var snap = await Task.Run(DisplayManager.Capture);
                var ok = await Task.Run(() => DisplayManager.ShowOnly(tv));
                if (!ok) { Error?.Invoke("Не удалось переключить на ТВ."); await Task.Run(() => DisplayManager.Restore(snap)); return false; }
                await Task.Run(() =>
                {
                    var t2 = WaitTvActive(10000);
                    var s = AppSettings.Current.Display;
                    if (t2 != null) DisplayManager.SetMode(t2.GdiName, s.TvWidth, s.TvHeight, s.TvHz);
                });
                for (int i = seconds; i > 0; i--) { tick?.Invoke(i); await Task.Delay(1000); }
                await Task.Run(() => DisplayManager.Restore(snap));
                tick?.Invoke(0);
                return true;
            }
            finally { Busy = false; Gate.Release(); }
        }
    }
}
