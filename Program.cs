using System;
using System.Linq;
using System.Threading;

namespace CouchBratan
{
    public static class Program
    {
        public const string MutexName = "CouchBratan.SingleInstance";
        public const string ShowEventName = "CouchBratan.Show";
        public const string ToggleEventName = "CouchBratan.Toggle";

        [STAThread]
        public static int Main(string[] args)
        {
            // Служебные режимы (снимки экранов, диагностика) не мешают уже запущенной копии
            if (args.Contains("--snapshot") || args.Contains("--diag") || args.Contains("--test-window") || args.Contains("--test-close") || args.Contains("--test-console") || args.Contains("--test-switch") || args.Contains("--test-focus"))
                return new App().Run();
            using var mutex = new Mutex(true, MutexName, out bool first);
            if (!first)
            {
                // Уже запущено: попросить первую копию показать лаунчер или переключить режим.
                var name = args.Contains("--console") || args.Contains("--toggle") ? ToggleEventName : ShowEventName;
                try
                {
                    using var ev = EventWaitHandle.OpenExisting(name);
                    ev.Set();
                }
                catch { }
                return 0;
            }
            var app = new App();
            return app.Run();
        }
    }
}
