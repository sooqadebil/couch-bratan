using System;
using System.Diagnostics;
using System.Windows.Threading;
using CouchBratan.Core;
using CouchBratan.Native;

namespace CouchBratan.Services
{
    public enum Nav
    {
        Up, Down, Left, Right,
        Accept, Back, Context, Add, Menu, View,
        PrevTab, NextTab, PageUp, PageDown,
        LongAccept,
    }

    public static class GamepadService
    {
        public static event Action<Nav> Input;
        public static event Action ToggleCombo;
        /// <summary>Удержана комбинация «закрыть игру» (Alt+F4).</summary>
        public static event Action CloseCombo;
        /// <summary>Любая активность геймпада (для таймеров простоя и курсора).</summary>
        public static event Action Activity;
        /// <summary>Сырые кнопки (для записи комбинаций и экрана проверки).</summary>
        public static event Action<uint, XInput.XINPUT_GAMEPAD> Raw;
        public static event Action<bool> ConnectionChanged;

        public static Func<bool> NavigationEnabled = () => true;
        public static bool SuppressCombo { get; set; }

        public static int Slot { get; private set; } = -1;
        public static bool Connected => Slot >= 0;
        public static double RightX { get; private set; }
        public static double RightY { get; private set; }
        public static double LeftX { get; private set; }
        public static double LeftY { get; private set; }

        private static DispatcherTimer _timer;
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static long _lastScan = -10000;
        private static uint _prev;
        private static Nav? _dir;
        private static long _dirSince, _lastRepeat;
        private static long _aDown = -1;
        private static bool _aLongFired;
        private static long _comboSince = -1;
        private static bool _comboFired;
        private static bool _comboUsedWhileHeld;
        private static long _closeSince = -1;
        private static bool _closeFired;
        private static bool _closeUsedWhileHeld;
        private static bool _useEx = true;
        private static long _vibStopAt = -1;

        public static void Start(Dispatcher dispatcher)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += (_, __) => Poll();
            _timer.Start();
        }

        private static bool Read(int slot, out XInput.XINPUT_STATE st)
        {
            st = default;
            try
            {
                if (_useEx)
                {
                    try { return XInput.GetStateEx(slot, out st) == 0; }
                    catch (EntryPointNotFoundException) { _useEx = false; }
                }
                return XInput.GetState(slot, out st) == 0;
            }
            catch (DllNotFoundException) { return false; }
        }

        private static void Poll()
        {
            long now = Clock.ElapsedMilliseconds;
            if (_vibStopAt > 0 && now >= _vibStopAt) { StopVibration(); _vibStopAt = -1; }

            var c = AppSettings.Current.Control;
            XInput.XINPUT_STATE st = default;
            bool ok = false;
            if (c.GamepadSlot >= 0)
            {
                ok = Read(c.GamepadSlot, out st);
                SetSlot(ok ? c.GamepadSlot : -1);
            }
            else
            {
                if (Slot >= 0) ok = Read(Slot, out st);
                if (!ok)
                {
                    if (Slot >= 0) SetSlot(-1);
                    if (now - _lastScan > 1500)
                    {
                        _lastScan = now;
                        for (int i = 0; i < 4; i++)
                            if (Read(i, out st)) { SetSlot(i); ok = true; break; }
                    }
                }
            }
            if (!ok) { _prev = 0; _dir = null; return; }

            var g = st.Gamepad;
            uint b = g.wButtons;
            if (g.bLeftTrigger > 128) b |= XInput.LT;
            if (g.bRightTrigger > 128) b |= XInput.RT;

            LeftX = g.sThumbLX / 32768.0; LeftY = g.sThumbLY / 32768.0;
            RightX = g.sThumbRX / 32768.0; RightY = g.sThumbRY / 32768.0;

            Raw?.Invoke(b, g);
            if (b != _prev || Math.Abs(LeftX) > 0.3 || Math.Abs(LeftY) > 0.3 || Math.Abs(RightX) > 0.3 || Math.Abs(RightY) > 0.3)
                Activity?.Invoke();

            // Запоминаем до обновления: в кадре, где отпущена последняя кнопка комбинации, отметка уже сбросится
            bool comboWasUsed = _comboUsedWhileHeld || _closeUsedWhileHeld;

            // ---- Комбинация переключения режима (работает всегда) ----
            uint combo = c.ToggleCombo;
            bool comboHeld = combo != 0 && (b & combo) == combo;
            if (comboHeld)
            {
                if (_comboSince < 0) { _comboSince = now; _comboFired = false; }
                _comboUsedWhileHeld = true;
                if (!_comboFired && !SuppressCombo && now - _comboSince >= c.ComboHoldSec * 1000)
                {
                    _comboFired = true;
                    Log.Info("Комбинация геймпада: переключение режима");
                    ToggleCombo?.Invoke();
                }
            }
            else
            {
                _comboSince = -1;
                if ((b & combo) == 0) _comboUsedWhileHeld = false;
            }

            // ---- Комбинация «закрыть игру» (Alt+F4), тоже работает всегда ----
            uint close = c.CloseCombo;
            bool closeHeld = close != 0 && (b & close) == close && !comboHeld;
            if (closeHeld)
            {
                if (_closeSince < 0) { _closeSince = now; _closeFired = false; }
                _closeUsedWhileHeld = true;
                if (!_closeFired && !SuppressCombo && now - _closeSince >= c.CloseComboHoldSec * 1000)
                {
                    _closeFired = true;
                    Log.Info("Комбинация геймпада: закрыть игру (Alt+F4)");
                    CloseCombo?.Invoke();
                }
            }
            else
            {
                _closeSince = -1;
                if ((b & close) == 0) _closeUsedWhileHeld = false;
            }

            bool comboUsed = comboWasUsed || _comboUsedWhileHeld || _closeUsedWhileHeld;
            bool nav = NavigationEnabled();
            uint pressed = b & ~_prev;
            uint released = _prev & ~b;
            _prev = b;
            if (!nav) { _dir = null; _aDown = -1; return; }

            bool nintendo = c.Layout == "nintendo";
            uint bA = nintendo ? XInput.B : XInput.A;
            uint bB = nintendo ? XInput.A : XInput.B;
            uint bX = nintendo ? XInput.Y : XInput.X;
            uint bY = nintendo ? XInput.X : XInput.Y;

            // ---- Направления с автоповтором ----
            Nav? dir = null;
            if ((b & XInput.DPAD_UP) != 0) dir = Nav.Up;
            else if ((b & XInput.DPAD_DOWN) != 0) dir = Nav.Down;
            else if ((b & XInput.DPAD_LEFT) != 0) dir = Nav.Left;
            else if ((b & XInput.DPAD_RIGHT) != 0) dir = Nav.Right;
            else if (c.StickNavigation)
            {
                double dz = Math.Clamp(c.StickDeadzone, 5, 90) / 100.0;
                if (Math.Abs(LeftX) > dz || Math.Abs(LeftY) > dz)
                    dir = Math.Abs(LeftX) > Math.Abs(LeftY) ? (LeftX > 0 ? Nav.Right : Nav.Left) : (LeftY > 0 ? Nav.Up : Nav.Down);
            }
            if (dir != _dir)
            {
                _dir = dir;
                if (dir.HasValue) { Fire(dir.Value); _dirSince = now; _lastRepeat = now; }
            }
            else if (dir.HasValue)
            {
                int interval = c.RepeatSpeed switch { "slow" => 180, "fast" => 60, _ => 110 };
                if (now - _dirSince >= c.RepeatDelayMs && now - _lastRepeat >= interval)
                {
                    _lastRepeat = now;
                    Fire(dir.Value);
                }
            }

            // ---- A: короткое нажатие = открыть, долгое = действия ----
            if ((pressed & bA) != 0) { _aDown = now; _aLongFired = false; }
            if (_aDown >= 0 && (b & bA) != 0 && !_aLongFired && !((((combo | close) & bA) != 0) && comboUsed) && now - _aDown >= c.LongPressSec * 1000)
            {
                _aLongFired = true;
                Fire(Nav.LongAccept);
            }
            if ((released & bA) != 0)
            {
                bool aInCombo = ((combo | close) & bA) != 0;
                if (_aDown >= 0 && !_aLongFired && !(aInCombo && comboUsed)) Fire(Nav.Accept);
                _aDown = -1;
            }

            // Кнопки, входящие в комбинацию, срабатывают по отпусканию и только если комбинация не использовалась.
            void Btn(uint mask, Nav action)
            {
                bool inCombo = ((combo | close) & mask) != 0;
                if (!inCombo) { if ((pressed & mask) != 0) Fire(action); }
                else if ((released & mask) != 0 && !comboUsed) Fire(action);
            }
            Btn(bB, Nav.Back);
            Btn(bX, Nav.Add);
            Btn(bY, Nav.Context);
            Btn(XInput.START, Nav.Menu);
            Btn(XInput.BACK, Nav.View);
            Btn(XInput.LB, Nav.PrevTab);
            Btn(XInput.RB, Nav.NextTab);
            Btn(XInput.LT, Nav.PageUp);
            Btn(XInput.RT, Nav.PageDown);
        }

        private static void Fire(Nav n)
        {
            try { Input?.Invoke(n); } catch (Exception ex) { Log.Error("Обработка ввода", ex); }
        }

        private static void SetSlot(int s)
        {
            if (s == Slot) return;
            Slot = s;
            Log.Info(s >= 0 ? $"Геймпад подключён (слот {s + 1})" : "Геймпад отключён");
            ConnectionChanged?.Invoke(s >= 0);
        }

        public static void Pulse()
        {
            var mode = AppSettings.Current.Control.Vibration;
            if (mode == "off" || Slot < 0) return;
            ushort strength = mode == "medium" ? (ushort)26000 : (ushort)12000;
            var v = new XInput.XINPUT_VIBRATION { wLeftMotorSpeed = 0, wRightMotorSpeed = strength };
            try { XInput.SetState(Slot, ref v); } catch { }
            _vibStopAt = Clock.ElapsedMilliseconds + 35;
        }

        private static void StopVibration()
        {
            if (Slot < 0) return;
            var v = new XInput.XINPUT_VIBRATION();
            try { XInput.SetState(Slot, ref v); } catch { }
        }

        /// <summary>Тип и уровень батареи (уровень 0–3), или null.</summary>
        public static (byte type, byte level)? Battery()
        {
            if (Slot < 0) return null;
            try
            {
                if (XInput.GetBatteryInformation(Slot, 0, out var bi) == 0) return (bi.BatteryType, bi.BatteryLevel);
            }
            catch { }
            return null;
        }
    }
}
