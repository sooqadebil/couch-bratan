using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CouchBratan.Core;
using Microsoft.Win32;

namespace CouchBratan.Services
{
    public class SteamGame
    {
        public int AppId;
        public string Name = "";
        public string InstallDir = "";
        public override string ToString() => Name;
    }

    public static class SteamLibrary
    {
        private static readonly HashSet<int> Excluded = new HashSet<int>
        {
            228980,  // Steamworks Common Redistributables
            1070560, 1391110, 1628350, // Steam Linux Runtime
            1493710, 1826330, 2180100, 2348590, 2805730, // Proton
            961940,  // Proton 3.16 / прочие инструменты
            1007,    // Steam client
        };

        public static string DetectPath()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                var p = k?.GetValue("SteamPath") as string;
                if (!string.IsNullOrEmpty(p)) return Path.GetFullPath(p.Replace('/', '\\'));
            }
            catch { }
            foreach (var p in new[] { @"C:\Program Files (x86)\Steam", @"C:\Program Files\Steam" })
                if (Directory.Exists(p)) return p;
            return "";
        }

        public static string SteamPath
        {
            get
            {
                var s = AppSettings.Current.Library.SteamPath;
                return !string.IsNullOrWhiteSpace(s) && Directory.Exists(s) ? s : DetectPath();
            }
        }

        public static string SteamExe => Path.Combine(SteamPath, "steam.exe");

        public static List<string> LibraryFolders()
        {
            var result = new List<string>();
            var root = SteamPath;
            if (string.IsNullOrEmpty(root)) return result;
            result.Add(root);
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"(.+?)\""))
                {
                    var p = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (Directory.Exists(p) && !result.Any(r => string.Equals(Path.GetFullPath(r), Path.GetFullPath(p), StringComparison.OrdinalIgnoreCase)))
                        result.Add(p);
                }
            }
            return result;
        }

        public static List<SteamGame> InstalledGames()
        {
            var list = new List<SteamGame>();
            foreach (var lib in LibraryFolders())
            {
                var apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (var acf in Directory.GetFiles(apps, "appmanifest_*.acf"))
                {
                    try
                    {
                        var text = File.ReadAllText(acf);
                        var id = Regex.Match(text, "\"appid\"\\s+\"(\\d+)\"");
                        var name = Regex.Match(text, "\"name\"\\s+\"(.+?)\"");
                        var dir = Regex.Match(text, "\"installdir\"\\s+\"(.+?)\"");
                        if (!id.Success || !name.Success) continue;
                        int appId = int.Parse(id.Groups[1].Value);
                        string n = name.Groups[1].Value;
                        if (Excluded.Contains(appId)) continue;
                        if (n.StartsWith("Proton", StringComparison.OrdinalIgnoreCase) ||
                            n.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase) ||
                            n.IndexOf("Redistributable", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            n.StartsWith("Steamworks", StringComparison.OrdinalIgnoreCase)) continue;
                        list.Add(new SteamGame
                        {
                            AppId = appId,
                            Name = n,
                            InstallDir = dir.Success ? Path.Combine(apps, "common", dir.Groups[1].Value) : "",
                        });
                    }
                    catch (Exception ex) { Log.Warn("Чтение " + acf + ": " + ex.Message); }
                }
            }
            return list.GroupBy(g => g.AppId).Select(g => g.First()).OrderBy(g => g.Name).ToList();
        }

        /// <summary>Игры Steam, которых нет в библиотеке и о которых ещё не спрашивали.</summary>
        public static List<SteamGame> NewGames()
        {
            var have = new HashSet<int>(Library.Data.Items.Where(i => i.SteamAppId > 0).Select(i => i.SteamAppId));
            var seen = new HashSet<int>(Library.Data.SeenSteamApps);
            return InstalledGames().Where(g => !have.Contains(g.AppId) && !seen.Contains(g.AppId)).ToList();
        }

        public static LibraryItem ToItem(SteamGame g) => new LibraryItem
        {
            Kind = "game",
            Name = g.Name,
            SteamAppId = g.AppId,
            SteamInstallDir = g.InstallDir,
        };

        public static bool IsRunning() => System.Diagnostics.Process.GetProcessesByName("steam").Length > 0;
    }
}
