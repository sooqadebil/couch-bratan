using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Media;
using CouchBratan.Core;
using CouchBratan.Native;
using Microsoft.Win32;

namespace CouchBratan.Services
{
    public static class Autostart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "CouchBratan";

        public static void Apply(string mode)
        {
            // Запуск с отдельной папкой данных (проверки, тесты) не должен трогать автозапуск Windows
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("COUCHBRATAN_DATA"))) return;
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                if (mode == "off") { k.DeleteValue(Name, false); return; }
                var cmd = $"\"{AppPaths.ExePath}\" --tray" + (mode == "console" ? " --console" : "");
                k.SetValue(Name, cmd);
            }
            catch (Exception ex) { Log.Error("Автозапуск", ex); }
        }
    }

    public static class PowerService
    {
        public static void Sleep() => Win32.SetSuspendState(false, false, false);
        public static void Hibernate() => Win32.SetSuspendState(true, false, false);
        public static void Restart() => Run("shutdown", "/r /t 0");
        public static void Shutdown() => Run("shutdown", "/s /t 0");

        private static void Run(string exe, string args)
        {
            try { Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false }); }
            catch (Exception ex) { Log.Error("Питание", ex); }
        }

        public static void KeepAwakePing(bool display)
        {
            Win32.SetThreadExecutionState(Win32.ES_SYSTEM_REQUIRED | (display ? Win32.ES_DISPLAY_REQUIRED : 0));
        }

        /// <summary>Сколько миллисекунд не было ввода в системе.</summary>
        public static uint SystemIdleMs()
        {
            var li = new Win32.LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32.LASTINPUTINFO>() };
            if (!Win32.GetLastInputInfo(ref li)) return 0;
            return (uint)Environment.TickCount - li.dwTime;
        }
    }

    public enum UiSound { Move, Select, Back, Error, Toggle }

    /// <summary>Звуки интерфейса: синтезируются на лету, без файлов.</summary>
    public static class SoundService
    {
        private static readonly Dictionary<string, byte[]> Cache = new Dictionary<string, byte[]>();
        private static SoundPlayer _player;

        public static void Play(UiSound s)
        {
            var a = AppSettings.Current.Audio;
            if (!a.UiSounds || a.UiSoundVolume <= 0) return;
            if (a.SoundSet == "confirm" && s == UiSound.Move) return;
            var key = $"{a.SoundSet}|{s}|{a.UiSoundVolume}";
            if (!Cache.TryGetValue(key, out var wav))
            {
                wav = Synth(a.SoundSet, s, a.UiSoundVolume / 100.0);
                Cache[key] = wav;
            }
            try
            {
                _player?.Stop();
                _player = new SoundPlayer(new MemoryStream(wav));
                _player.Play();
            }
            catch { }
        }

        private static byte[] Synth(string set, UiSound s, double volume)
        {
            const int rate = 44100;
            bool clicks = set == "clicks";
            double freq, freq2, dur;
            switch (s)
            {
                case UiSound.Select: freq = 880; freq2 = 1320; dur = 0.09; break;
                case UiSound.Back: freq = 660; freq2 = 440; dur = 0.08; break;
                case UiSound.Error: freq = 220; freq2 = 180; dur = 0.16; break;
                case UiSound.Toggle: freq = 1040; freq2 = 1040; dur = 0.05; break;
                default: freq = 1400; freq2 = 1400; dur = clicks ? 0.012 : 0.035; break;
            }
            int n = (int)(rate * dur);
            var samples = new short[n];
            var rnd = new Random(42);
            double amp = 0.22 * volume;
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / n;
                double f = freq + (freq2 - freq) * t;
                phase += 2 * Math.PI * f / rate;
                double env = clicks ? Math.Exp(-t * 9) : Math.Sin(Math.PI * Math.Min(1, t * 6)) * Math.Exp(-t * 4.5);
                double v = clicks && s == UiSound.Move ? (rnd.NextDouble() * 2 - 1) * 0.6 : Math.Sin(phase) + 0.15 * Math.Sin(phase * 2);
                samples[i] = (short)(Math.Clamp(v * env * amp, -1, 1) * short.MaxValue);
            }
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            int dataLen = n * 2;
            w.Write("RIFF".ToCharArray()); w.Write(36 + dataLen); w.Write("WAVE".ToCharArray());
            w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(dataLen);
            foreach (var x in samples) w.Write(x);
            w.Flush();
            return ms.ToArray();
        }
    }
}
