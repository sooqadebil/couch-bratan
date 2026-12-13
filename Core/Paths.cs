using System;
using System.IO;

namespace CouchBratan.Core
{
    public static class AppPaths
    {
        public static readonly string Root = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("COUCHBRATAN_DATA"))
            ? Environment.GetEnvironmentVariable("COUCHBRATAN_DATA")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CouchBratan");
        public static readonly string SettingsFile = Path.Combine(Root, "settings.json");
        public static readonly string LibraryFile = Path.Combine(Root, "library.json");
        public static readonly string StateFile = Path.Combine(Root, "console-state.json");
        public static readonly string ArtDir = Path.Combine(Root, "art");
        public static readonly string LogDir = Path.Combine(Root, "logs");
        public static readonly string BrowserProfileDir = Path.Combine(Root, "browser-profile");

        public static void Ensure()
        {
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(ArtDir);
            Directory.CreateDirectory(LogDir);
        }

        public static string ExePath => Environment.ProcessPath;
    }
}
