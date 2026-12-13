using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using System.Windows.Interop;
using CouchBratan.Core;
using CouchBratan.Native;

namespace CouchBratan.Services
{
    public static class HotkeyService
    {
        private static HwndSource _src;
        private static readonly Dictionary<int, Action> Handlers = new Dictionary<int, Action>();
        private static int _nextId = 1;

        public static void Init()
        {
            var p = new HwndSourceParameters("CouchBratanHotkeys") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) };
            _src = new HwndSource(p);
            _src.AddHook(WndProc);
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == Win32.WM_HOTKEY && Handlers.TryGetValue(w.ToInt32(), out var a))
            {
                handled = true;
                try { a(); } catch (Exception ex) { Log.Error("Горячая клавиша", ex); }
            }
            return IntPtr.Zero;
        }

        public static void UnregisterAll()
        {
            if (_src == null) return;
            foreach (var id in Handlers.Keys.ToList()) Win32.UnregisterHotKey(_src.Handle, id);
            Handlers.Clear();
        }

        public static bool Register(string text, Action action)
        {
            if (_src == null || !TryParse(text, out var mods, out var key)) return false;
            int id = _nextId++;
            uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
            if (!Win32.RegisterHotKey(_src.Handle, id, mods | Win32.MOD_NOREPEAT, vk))
            {
                Log.Warn($"Не удалось зарегистрировать горячую клавишу {text} (занята другой программой?)");
                return false;
            }
            Handlers[id] = action;
            Log.Debug("Горячая клавиша: " + text);
            return true;
        }

        public static bool TryParse(string text, out uint mods, out Key key)
        {
            mods = 0; key = Key.None;
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (var raw in text.Split('+'))
            {
                var p = raw.Trim();
                switch (p.ToLowerInvariant())
                {
                    case "ctrl": case "control": mods |= Win32.MOD_CONTROL; break;
                    case "alt": mods |= Win32.MOD_ALT; break;
                    case "shift": mods |= Win32.MOD_SHIFT; break;
                    case "win": mods |= Win32.MOD_WIN; break;
                    default:
                        if (!Enum.TryParse(p, true, out key)) return false;
                        break;
                }
            }
            return key != Key.None;
        }

        public static string Format(ModifierKeys mods, Key key)
        {
            var parts = new List<string>();
            if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(key.ToString());
            return string.Join("+", parts);
        }
    }
}
