using System;
using System.Collections.Generic;
using System.IO;

namespace CouchBratan.Core
{
    public static class Log
    {
        private static readonly object Sync = new object();
        public static bool Verbose { get; set; }
        public static string FilePath => Path.Combine(AppPaths.LogDir, "couch-bratan.log");
        public static event Action<string> Written;
        private static readonly LinkedList<string> Recent = new LinkedList<string>();

        public static void Info(string msg) => Write("INFO", msg);
        public static void Debug(string msg) { if (Verbose) Write("DBG ", msg); }
        public static void Warn(string msg) => Write("WARN", msg);
        public static void Error(string msg, Exception ex = null) => Write("ERR ", ex == null ? msg : msg + ": " + ex);

        public static IReadOnlyCollection<string> RecentLines { get { lock (Sync) return new List<string>(Recent); } }

        private static void Write(string level, string msg)
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {msg}";
            lock (Sync)
            {
                Recent.AddLast(line);
                while (Recent.Count > 300) Recent.RemoveFirst();
                try
                {
                    Directory.CreateDirectory(AppPaths.LogDir);
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        File.Copy(FilePath, FilePath + ".old", true);
                        File.Delete(FilePath);
                    }
                    File.AppendAllText(FilePath, line + Environment.NewLine);
                }
                catch { }
            }
            try { Written?.Invoke(line); } catch { }
        }
    }
}
