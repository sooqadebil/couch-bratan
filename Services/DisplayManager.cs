using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using CouchBratan.Core;
using static CouchBratan.Native.DisplayNative;

namespace CouchBratan.Services
{
    public class DisplayTarget
    {
        internal LUID Adapter;
        public uint TargetId;
        public string Name = "";
        public string DevicePath = "";
        public bool Available;
        public bool Active;
        public uint SourceId;
        public string GdiName = "";
        public bool Primary;
        public string Key => string.IsNullOrEmpty(DevicePath) ? Name : DevicePath;
        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? (GdiName != "" ? GdiName : "Дисплей " + TargetId) : Name;
        public override string ToString() => $"{DisplayName} [{(Active ? "активен" : Available ? "подключён" : "нет сигнала")}]";
    }

    public struct DisplayModeInfo
    {
        public int Width, Height, Hz;
        public override string ToString() => $"{Width}×{Height} @ {Hz} Гц";
    }

    public class DisplaySnapshot
    {
        internal DISPLAYCONFIG_PATH_INFO[] Paths;
        internal DISPLAYCONFIG_MODE_INFO[] Modes;
        public List<string> ActiveKeys { get; set; } = new List<string>();
        public string PrimaryKey { get; set; } = "";
    }

    public static class DisplayManager
    {
        private static bool Query(uint flags, out DISPLAYCONFIG_PATH_INFO[] paths, out DISPLAYCONFIG_MODE_INFO[] modes)
        {
            paths = Array.Empty<DISPLAYCONFIG_PATH_INFO>();
            modes = Array.Empty<DISPLAYCONFIG_MODE_INFO>();
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (GetDisplayConfigBufferSizes(flags, out var np, out var nm) != 0) return false;
                var p = new DISPLAYCONFIG_PATH_INFO[np];
                var m = new DISPLAYCONFIG_MODE_INFO[nm];
                int r = QueryDisplayConfig(flags, ref np, p, ref nm, m, IntPtr.Zero);
                if (r == 0)
                {
                    Array.Resize(ref p, (int)np);
                    Array.Resize(ref m, (int)nm);
                    paths = p; modes = m;
                    return true;
                }
                if (r != 122 /*ERROR_INSUFFICIENT_BUFFER*/) { Log.Warn("QueryDisplayConfig error " + r); return false; }
            }
            return false;
        }

        private static (string name, string path) TargetName(LUID adapter, uint targetId)
        {
            var info = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
            info.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            info.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
            info.header.adapterId = adapter;
            info.header.id = targetId;
            if (DisplayConfigGetDeviceInfo(ref info) == 0)
                return (info.monitorFriendlyDeviceName ?? "", info.monitorDevicePath ?? "");
            return ("", "");
        }

        private static string SourceGdiName(LUID adapter, uint sourceId)
        {
            var info = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            info.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            info.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
            info.header.adapterId = adapter;
            info.header.id = sourceId;
            return DisplayConfigGetDeviceInfo(ref info) == 0 ? info.viewGdiDeviceName ?? "" : "";
        }

        public static List<DisplayTarget> GetTargets()
        {
            var list = new List<DisplayTarget>();
            if (!Query(QDC_ALL_PATHS, out var paths, out _)) return list;
            foreach (var p in paths)
            {
                var t = list.FirstOrDefault(x => x.Adapter.Same(p.targetInfo.adapterId) && x.TargetId == p.targetInfo.id);
                if (t == null)
                {
                    var (name, path) = TargetName(p.targetInfo.adapterId, p.targetInfo.id);
                    t = new DisplayTarget { Adapter = p.targetInfo.adapterId, TargetId = p.targetInfo.id, Name = name, DevicePath = path };
                    list.Add(t);
                }
                if (p.targetInfo.targetAvailable != 0) t.Available = true;
                if ((p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0)
                {
                    t.Active = true;
                    t.SourceId = p.sourceInfo.id;
                    t.GdiName = SourceGdiName(p.sourceInfo.adapterId, p.sourceInfo.id);
                }
            }
            // Только реально подключённые мониторы (у «пустых» выходов видеокарты нет имени и сигнала).
            list = list.Where(t => t.Available || t.Active).ToList();
            foreach (var t in list.Where(t => t.Active && t.GdiName != ""))
            {
                var dm = DEVMODE.Create();
                if (EnumDisplaySettings(t.GdiName, ENUM_CURRENT_SETTINGS, ref dm) && dm.dmPositionX == 0 && dm.dmPositionY == 0)
                    t.Primary = true;
            }
            return list;
        }

        public static DisplayTarget Find(string key, string name)
        {
            var all = GetTargets();
            return all.FirstOrDefault(t => !string.IsNullOrEmpty(key) && t.Key == key)
                ?? all.FirstOrDefault(t => !string.IsNullOrEmpty(name) && t.Name == name);
        }

        /// <summary>Подбирает ТВ и монитор при первом запуске.</summary>
        public static void AutoDetect(DisplaySettings s)
        {
            var all = GetTargets();
            if (all.Count == 0) return;
            if (Find(s.TvKey, s.TvName) == null)
            {
                var tv = all.FirstOrDefault(t => t.Name.IndexOf("TV", StringComparison.OrdinalIgnoreCase) >= 0)
                         ?? all.OrderByDescending(t => MaxPixels(t)).First();
                s.TvKey = tv.Key; s.TvName = tv.DisplayName;
            }
            if (Find(s.MonitorKey, s.MonitorName) == null)
            {
                var mon = all.FirstOrDefault(t => t.Key != s.TvKey && t.Primary) ?? all.FirstOrDefault(t => t.Key != s.TvKey);
                if (mon != null) { s.MonitorKey = mon.Key; s.MonitorName = mon.DisplayName; }
            }
        }

        private static long MaxPixels(DisplayTarget t)
        {
            if (!t.Active || t.GdiName == "") return 0;
            return GetModes(t.GdiName).Select(m => (long)m.Width * m.Height).DefaultIfEmpty(0).Max();
        }

        public static DisplaySnapshot Capture()
        {
            var snap = new DisplaySnapshot();
            if (Query(QDC_ONLY_ACTIVE_PATHS, out var paths, out var modes))
            {
                snap.Paths = paths;
                snap.Modes = modes;
            }
            foreach (var t in GetTargets().Where(t => t.Active))
            {
                snap.ActiveKeys.Add(t.Key);
                if (t.Primary) snap.PrimaryKey = t.Key;
            }
            return snap;
        }

        private static int Apply(DISPLAYCONFIG_PATH_INFO[] paths)
        {
            for (int i = 0; i < paths.Length; i++)
            {
                paths[i].flags = DISPLAYCONFIG_PATH_ACTIVE;
                paths[i].sourceInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                paths[i].targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
            }
            int r = SetDisplayConfig((uint)paths.Length, paths, 0, null,
                SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);
            if (r != 0) Log.Warn("SetDisplayConfig вернул " + r);
            return r;
        }

        /// <summary>Подбирает пути для набора мониторов так, чтобы источники не пересекались.</summary>
        private static DISPLAYCONFIG_PATH_INFO[] BuildPaths(IList<DisplayTarget> targets)
        {
            if (!Query(QDC_ALL_PATHS, out var all, out _)) return null;
            var chosen = new List<DISPLAYCONFIG_PATH_INFO>();
            foreach (var t in targets)
            {
                var candidates = all.Where(p => p.targetInfo.adapterId.Same(t.Adapter) && p.targetInfo.id == t.TargetId).ToList();
                // Сначала текущий активный путь, затем любой свободный источник.
                var ordered = candidates.OrderByDescending(p => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0).ThenBy(p => p.sourceInfo.id);
                bool ok = false;
                foreach (var c in ordered)
                {
                    if (chosen.Any(x => x.sourceInfo.adapterId.Same(c.sourceInfo.adapterId) && x.sourceInfo.id == c.sourceInfo.id)) continue;
                    chosen.Add(c); ok = true; break;
                }
                if (!ok) Log.Warn("Не найден свободный источник для " + t.DisplayName);
            }
            return chosen.ToArray();
        }

        public static bool ShowOnly(DisplayTarget tv)
        {
            var paths = BuildPaths(new[] { tv });
            if (paths == null || paths.Length == 0) return false;
            Log.Info("Экраны: только " + tv.DisplayName);
            return Apply(paths) == 0;
        }

        public static bool Extend(DisplayTarget primary, DisplayTarget secondary)
        {
            var paths = BuildPaths(new[] { primary, secondary });
            if (paths == null || paths.Length == 0) return false;
            Log.Info($"Экраны: расширение, основной {primary.DisplayName}");
            if (Apply(paths) != 0) return false;
            System.Threading.Thread.Sleep(500);
            var fresh = Find(primary.Key, primary.Name);
            if (fresh != null && fresh.GdiName != "") SetPrimary(fresh.GdiName);
            return true;
        }

        public static bool Clone()
        {
            Log.Info("Экраны: дублирование");
            int r = SetDisplayConfig(0, null, 0, null, SDC_APPLY | SDC_TOPOLOGY_CLONE);
            return r == 0;
        }

        public static bool Restore(DisplaySnapshot snap)
        {
            if (snap == null) return false;
            if (snap.Paths != null && snap.Paths.Length > 0)
            {
                int r = SetDisplayConfig((uint)snap.Paths.Length, snap.Paths, (uint)snap.Modes.Length, snap.Modes,
                    SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);
                if (r == 0) { Log.Info("Экраны восстановлены из снимка"); return true; }
                Log.Warn("Восстановление из снимка не удалось (" + r + "), пробую по именам");
            }
            return RestoreByKeys(snap.ActiveKeys, snap.PrimaryKey);
        }

        public static bool RestoreByKeys(List<string> keys, string primaryKey)
        {
            var all = GetTargets();
            var targets = all.Where(t => keys.Contains(t.Key)).ToList();
            if (targets.Count == 0)
            {
                Log.Warn("Нет мониторов из снимка, включаю расширенный режим");
                return SetDisplayConfig(0, null, 0, null, SDC_APPLY | SDC_TOPOLOGY_EXTEND) == 0;
            }
            var primary = targets.FirstOrDefault(t => t.Key == primaryKey) ?? targets[0];
            targets.Remove(primary);
            targets.Insert(0, primary);
            var paths = BuildPaths(targets);
            if (paths == null || Apply(paths) != 0) return false;
            System.Threading.Thread.Sleep(500);
            var fresh = Find(primary.Key, primary.Name);
            if (fresh != null && fresh.GdiName != "" && targets.Count > 1) SetPrimary(fresh.GdiName);
            return true;
        }

        public static void SetPrimary(string gdiName)
        {
            var active = GetTargets().Where(t => t.Active && t.GdiName != "").ToList();
            var target = DEVMODE.Create();
            if (!EnumDisplaySettings(gdiName, ENUM_CURRENT_SETTINGS, ref target)) return;
            int ox = target.dmPositionX, oy = target.dmPositionY;
            if (ox == 0 && oy == 0) return;
            foreach (var t in active)
            {
                var dm = DEVMODE.Create();
                if (!EnumDisplaySettings(t.GdiName, ENUM_CURRENT_SETTINGS, ref dm)) continue;
                dm.dmFields = DM_POSITION;
                dm.dmPositionX -= ox;
                dm.dmPositionY -= oy;
                uint flags = CDS_UPDATEREGISTRY | CDS_NORESET;
                if (t.GdiName == gdiName) flags |= CDS_SET_PRIMARY;
                ChangeDisplaySettingsEx(t.GdiName, ref dm, IntPtr.Zero, flags, IntPtr.Zero);
            }
            ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
            Log.Info("Основной экран: " + gdiName);
        }

        public static List<DisplayModeInfo> GetModes(string gdiName)
        {
            var set = new HashSet<(int, int, int)>();
            var list = new List<DisplayModeInfo>();
            if (string.IsNullOrEmpty(gdiName)) return list;
            var dm = DEVMODE.Create();
            for (int i = 0; EnumDisplaySettings(gdiName, i, ref dm); i++)
            {
                if (dm.dmBitsPerPel != 32 && dm.dmBitsPerPel != 0) continue;
                var k = ((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency);
                if (set.Add(k)) list.Add(new DisplayModeInfo { Width = k.Item1, Height = k.Item2, Hz = k.Item3 });
                dm = DEVMODE.Create();
            }
            return list.OrderByDescending(m => m.Width * m.Height).ThenByDescending(m => m.Hz).ToList();
        }

        public static DisplayModeInfo? GetCurrentMode(string gdiName)
        {
            var dm = DEVMODE.Create();
            if (!EnumDisplaySettings(gdiName, ENUM_CURRENT_SETTINGS, ref dm)) return null;
            return new DisplayModeInfo { Width = (int)dm.dmPelsWidth, Height = (int)dm.dmPelsHeight, Hz = (int)dm.dmDisplayFrequency };
        }

        public static bool SetMode(string gdiName, int w, int h, int hz)
        {
            var modes = GetModes(gdiName);
            if (modes.Count == 0) return false;
            var exact = modes.Where(m => m.Width == w && m.Height == h).ToList();
            DisplayModeInfo pick;
            if (exact.Count > 0)
                pick = exact.OrderBy(m => Math.Abs(m.Hz - hz)).ThenByDescending(m => m.Hz).First();
            else
            {
                Log.Warn($"Режим {w}×{h} недоступен на {gdiName}, беру ближайший");
                pick = modes.OrderBy(m => Math.Abs(m.Width * m.Height - w * h)).ThenBy(m => Math.Abs(m.Hz - hz)).First();
            }
            var cur = GetCurrentMode(gdiName);
            if (cur.HasValue && cur.Value.Width == pick.Width && cur.Value.Height == pick.Height && cur.Value.Hz == pick.Hz) { Log.Info($"Режим {gdiName}: уже {pick}"); return true; }
            var dm = DEVMODE.Create();
            EnumDisplaySettings(gdiName, ENUM_CURRENT_SETTINGS, ref dm);
            dm.dmPelsWidth = (uint)pick.Width;
            dm.dmPelsHeight = (uint)pick.Height;
            dm.dmDisplayFrequency = (uint)pick.Hz;
            dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
            int r = ChangeDisplaySettingsEx(gdiName, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
            Log.Info($"Режим {gdiName}: {pick} → {(r == DISP_CHANGE_SUCCESSFUL ? "ок" : "ошибка " + r)}");
            return r == DISP_CHANGE_SUCCESSFUL;
        }

        // ---- Масштаб (DPI) ----
        public static readonly int[] DpiValues = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };

        public static (int current, int recommended, int max)? GetScale(DisplayTarget t)
        {
            if (t == null || !t.Active) return null;
            var g = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET();
            g.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE;
            g.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>();
            g.header.adapterId = t.Adapter;
            g.header.id = t.SourceId;
            if (DisplayConfigGetDeviceInfo(ref g) != 0) return null;
            int rec = Math.Abs(g.minScaleRel);
            int cur = Math.Clamp(rec + g.curScaleRel, 0, DpiValues.Length - 1);
            int max = Math.Clamp(rec + g.maxScaleRel, 0, DpiValues.Length - 1);
            return (DpiValues[cur], DpiValues[Math.Min(rec, DpiValues.Length - 1)], DpiValues[max]);
        }

        public static bool SetScale(DisplayTarget t, int percent)
        {
            if (t == null || !t.Active) return false;
            var g = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET();
            g.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE;
            g.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>();
            g.header.adapterId = t.Adapter;
            g.header.id = t.SourceId;
            if (DisplayConfigGetDeviceInfo(ref g) != 0) return false;
            int rec = Math.Abs(g.minScaleRel);
            int idx = Array.IndexOf(DpiValues, percent);
            if (idx < 0) idx = Array.FindIndex(DpiValues, v => v >= percent);
            if (idx < 0) idx = DpiValues.Length - 1;
            int rel = Math.Clamp(idx - rec, g.minScaleRel, g.maxScaleRel);
            var s = new DISPLAYCONFIG_SOURCE_DPI_SCALE_SET();
            s.header.type = DISPLAYCONFIG_DEVICE_INFO_SET_DPI_SCALE;
            s.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_SET>();
            s.header.adapterId = t.Adapter;
            s.header.id = t.SourceId;
            s.scaleRel = rel;
            int r = DisplayConfigSetDeviceInfo(ref s);
            Log.Info($"Масштаб {t.DisplayName}: {percent}% → {(r == 0 ? "ок" : "ошибка " + r)}");
            return r == 0;
        }

        // ---- HDR ----
        public static (bool supported, bool enabled, int bits)? GetHdr(DisplayTarget t)
        {
            if (t == null) return null;
            var i = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
            i.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
            i.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>();
            i.header.adapterId = t.Adapter;
            i.header.id = t.TargetId;
            if (DisplayConfigGetDeviceInfo(ref i) != 0) return null;
            return ((i.value & 1) != 0, (i.value & 2) != 0, (int)i.bitsPerColorChannel);
        }

        public static bool SetHdr(DisplayTarget t, bool enable)
        {
            if (t == null) return false;
            var s = new DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE();
            s.header.type = DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE;
            s.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>();
            s.header.adapterId = t.Adapter;
            s.header.id = t.TargetId;
            s.enableAdvancedColor = enable ? 1u : 0u;
            int r = DisplayConfigSetDeviceInfo(ref s);
            Log.Info($"HDR {t.DisplayName}: {(enable ? "вкл" : "выкл")} → {(r == 0 ? "ок" : "ошибка " + r)}");
            return r == 0;
        }

        /// <summary>Границы экрана в физических пикселях.</summary>
        public static System.Drawing.Rectangle? Bounds(string gdiName)
        {
            foreach (var (dev, r, _) in Native.Win32.Monitors())
                if (string.Equals(dev, gdiName, StringComparison.OrdinalIgnoreCase))
                    return new System.Drawing.Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            return null;
        }

        public static System.Drawing.Rectangle PrimaryBounds()
        {
            foreach (var (_, r, primary) in Native.Win32.Monitors())
                if (primary) return new System.Drawing.Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            return new System.Drawing.Rectangle(0, 0, 1920, 1080);
        }
    }
}
