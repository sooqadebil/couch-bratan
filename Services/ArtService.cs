using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CouchBratan.Core;
using CouchBratan.Native;

namespace CouchBratan.Services
{
    /// <summary>Обложки, фоны и логотипы: SteamGridDB, Steam, значки из exe.</summary>
    public static class ArtService
    {
        private static readonly HttpClient Http = CreateHttp();
        private const string Sgdb = "https://www.steamgriddb.com/api/v2";

        private static HttpClient CreateHttp()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("CouchBratan/1.0");
            return h;
        }

        public static event Action<LibraryItem> ArtUpdated;

        // ---------------- публичное API ----------------

        /// <summary>Загружает оформление для элемента. force — перезаписать существующее.</summary>
        public static async Task FetchAsync(LibraryItem item, bool force = false)
        {
            if (item == null || item.IsSite) return;
            try
            {
                if (string.IsNullOrEmpty(item.Icon) || force) TryExtractIcon(item);
                var lib = AppSettings.Current.Library;
                bool needCover = force || !Exists(item.Cover);
                bool needHero = force || !Exists(item.Hero);
                bool needLogo = force || !Exists(item.Logo);
                if (!needCover && !needHero && !needLogo) return;

                bool hasKey = !string.IsNullOrWhiteSpace(lib.SgdbKey);
                bool preferSteam = item.IsSteam && (lib.SgdbStyle == "official" || !hasKey);

                if (preferSteam)
                {
                    await FromSteam(item, needCover, needHero, needLogo);
                    needCover &= !Exists(item.Cover); needHero &= !Exists(item.Hero); needLogo &= !Exists(item.Logo);
                }
                if (hasKey && (needCover || needHero || needLogo))
                {
                    await FromSgdb(item, needCover, needHero, needLogo);
                    needCover &= !Exists(item.Cover); needHero &= !Exists(item.Hero); needLogo &= !Exists(item.Logo);
                }
                if (item.IsSteam && (needCover || needHero || needLogo))
                    await FromSteam(item, needCover, needHero, needLogo);

                Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    Library.Save();
                    ArtUpdated?.Invoke(item);
                }));
            }
            catch (Exception ex) { Log.Warn($"Оформление «{item.Name}»: {ex.Message}"); }
        }

        public static async Task<(bool ok, string message)> CheckKeyAsync(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return (false, "Ключ пустой");
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, Sgdb + "/search/autocomplete/portal");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
                using var resp = await Http.SendAsync(req);
                if (resp.IsSuccessStatusCode) return (true, "Ключ работает");
                return (false, resp.StatusCode == System.Net.HttpStatusCode.Unauthorized ? "Ключ не подошёл" : "Ошибка " + (int)resp.StatusCode);
            }
            catch (Exception ex) { return (false, "Нет связи: " + ex.Message); }
        }

        public static long CacheSize()
        {
            try { return new DirectoryInfo(AppPaths.ArtDir).GetFiles().Sum(f => f.Length); } catch { return 0; }
        }

        /// <summary>Удаляет файлы кэша, на которые не ссылается библиотека; с all=true — все загруженные.</summary>
        public static void ClearCache(bool all)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in Library.Data.Items)
                foreach (var p in new[] { i.Cover, i.Hero, i.Logo, i.Icon })
                    if (!string.IsNullOrEmpty(p)) used.Add(Path.GetFullPath(p));
            foreach (var f in Directory.GetFiles(AppPaths.ArtDir))
            {
                if (!all && used.Contains(Path.GetFullPath(f))) continue;
                try { File.Delete(f); } catch { }
            }
            if (all)
            {
                foreach (var i in Library.Data.Items)
                {
                    if (IsInArtDir(i.Cover)) i.Cover = "";
                    if (IsInArtDir(i.Hero)) i.Hero = "";
                    if (IsInArtDir(i.Logo)) i.Logo = "";
                    if (IsInArtDir(i.Icon)) i.Icon = "";
                }
                Library.Save();
            }
            ImageCache.Clear();
        }

        private static bool IsInArtDir(string p) =>
            !string.IsNullOrEmpty(p) && Path.GetFullPath(p).StartsWith(Path.GetFullPath(AppPaths.ArtDir), StringComparison.OrdinalIgnoreCase);

        public static bool Exists(string p) => !string.IsNullOrEmpty(p) && File.Exists(p);

        /// <summary>Копирует выбранную пользователем картинку в папку оформления.</summary>
        public static string ImportImage(LibraryItem item, string kind, string sourcePath)
        {
            var ext = Path.GetExtension(sourcePath);
            var dest = Path.Combine(AppPaths.ArtDir, $"{item.Id}_{kind}_custom{ext}");
            File.Copy(sourcePath, dest, true);
            ImageCache.Invalidate(dest);
            return dest;
        }

        // ---------------- Steam ----------------

        private static async Task FromSteam(LibraryItem item, bool cover, bool hero, bool logo)
        {
            int id = item.SteamAppId;
            var shape = AppSettings.Current.Appearance.TileShape;
            string[] coverNames = shape == "portrait"
                ? new[] { "library_600x900_2x.jpg", "library_600x900.jpg" }
                : new[] { "capsule_616x353.jpg", "header.jpg" };
            if (cover) item.Cover = LocalSteam(id, coverNames) ?? await DownloadFirst(item, "cover", coverNames.Select(n => SteamCdn(id, n))) ?? item.Cover;
            if (hero) item.Hero = LocalSteam(id, new[] { "library_hero.jpg" }) ?? await DownloadFirst(item, "hero", new[] { SteamCdn(id, "library_hero.jpg") }) ?? item.Hero;
            if (logo) item.Logo = LocalSteam(id, new[] { "logo.png" }) ?? await DownloadFirst(item, "logo", new[] { SteamCdn(id, "logo.png") }) ?? item.Logo;
        }

        private static string SteamCdn(int id, string file) => $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/{file}";

        private static string LocalSteam(int appId, string[] names)
        {
            try
            {
                var cache = Path.Combine(SteamLibrary.SteamPath, "appcache", "librarycache");
                if (!Directory.Exists(cache)) return null;
                var dir = Path.Combine(cache, appId.ToString());
                foreach (var n in names)
                {
                    if (Directory.Exists(dir))
                    {
                        var f = Directory.GetFiles(dir, n, SearchOption.AllDirectories).FirstOrDefault();
                        if (f != null) return f;
                    }
                    var old = Path.Combine(cache, $"{appId}_{n}");
                    if (File.Exists(old)) return old;
                }
            }
            catch { }
            return null;
        }

        // ---------------- SteamGridDB ----------------

        private static async Task<JsonElement?> SgdbGet(string path)
        {
            var key = AppSettings.Current.Library.SgdbKey?.Trim();
            using var req = new HttpRequestMessage(HttpMethod.Get, Sgdb + path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) { Log.Debug($"SGDB {path} → {(int)resp.StatusCode}"); return null; }
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("data", out var data)) return null;
            return data.Clone();
        }

        /// <summary>Достаёт ID SteamGridDB из числа или ссылки вида steamgriddb.com/game/5309313/heroes.</summary>
        public static int ParseSgdbId(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            var m = System.Text.RegularExpressions.Regex.Match(text, @"game/(\d+)");
            if (m.Success) return int.Parse(m.Groups[1].Value);
            return int.TryParse(text.Trim(), out var n) && n > 0 ? n : 0;
        }

        private static async Task<int?> SgdbGameId(LibraryItem item)
        {
            if (item.SgdbId > 0)
            {
                var g = await SgdbGet($"/games/id/{item.SgdbId}");
                if (g.HasValue && g.Value.ValueKind == JsonValueKind.Object) return item.SgdbId;
                Log.Info($"SteamGridDB: ID {item.SgdbId} для «{item.Name}» не найден");
            }
            if (item.IsSteam)
            {
                var d = await SgdbGet($"/games/steam/{item.SteamAppId}");
                if (d.HasValue && d.Value.ValueKind == JsonValueKind.Object && d.Value.TryGetProperty("id", out var id)) return id.GetInt32();
                // Номер вписан вручную и в Steam такой игры нет — возможно, это ID SteamGridDB в поле Steam AppID
                if (item.SgdbId == 0 && string.IsNullOrEmpty(item.SteamInstallDir))
                {
                    var g = await SgdbGet($"/games/id/{item.SteamAppId}");
                    if (g.HasValue && g.Value.ValueKind == JsonValueKind.Object)
                    {
                        Log.Info($"«{item.Name}»: {item.SteamAppId} — это ID SteamGridDB, а не Steam AppID; переношу в нужное поле");
                        item.SgdbId = item.SteamAppId;
                        item.SteamAppId = 0;
                        return item.SgdbId;
                    }
                }
            }
            var s = await SgdbGet("/search/autocomplete/" + Uri.EscapeDataString(item.Name));
            if (s.HasValue && s.Value.ValueKind == JsonValueKind.Array && s.Value.GetArrayLength() > 0)
                return s.Value[0].GetProperty("id").GetInt32();
            return null;
        }

        private static async Task FromSgdb(LibraryItem item, bool cover, bool hero, bool logo)
        {
            var gid = await SgdbGameId(item);
            if (!gid.HasValue) { Log.Info($"SteamGridDB: «{item.Name}» не найдена"); return; }
            var lib = AppSettings.Current.Library;
            string filters = lib.HideNsfw ? "&nsfw=false&humor=false" : "&nsfw=any&humor=any";
            filters += "&types=static";
            string style = lib.SgdbStyle switch
            {
                "alternate" => "&styles=alternate",
                "minimal" => "&styles=material,no_logo",
                _ => "",
            };
            string dims = AppSettings.Current.Appearance.TileShape switch
            {
                "portrait" => "&dimensions=600x900,342x482,660x930",
                "square" => "&dimensions=512x512,1024x1024",
                _ => "&dimensions=920x430,460x215",
            };
            if (cover)
            {
                var url = await FirstUrl($"/grids/game/{gid}?{dims.TrimStart('&')}{style}{filters}")
                       ?? await FirstUrl($"/grids/game/{gid}?{dims.TrimStart('&')}{filters}");
                if (url != null) item.Cover = await Download(item, "cover", url) ?? item.Cover;
            }
            if (hero)
            {
                var url = await FirstUrl($"/heroes/game/{gid}?{filters.TrimStart('&')}");
                if (url != null) item.Hero = await Download(item, "hero", url) ?? item.Hero;
            }
            if (logo)
            {
                var url = await FirstUrl($"/logos/game/{gid}?{filters.TrimStart('&')}");
                if (url != null) item.Logo = await Download(item, "logo", url) ?? item.Logo;
            }
        }

        private static async Task<string> FirstUrl(string path)
        {
            var d = await SgdbGet(path);
            if (d.HasValue && d.Value.ValueKind == JsonValueKind.Array && d.Value.GetArrayLength() > 0)
                return d.Value[0].GetProperty("url").GetString();
            return null;
        }

        // ---------------- загрузка ----------------

        private static async Task<string> DownloadFirst(LibraryItem item, string kind, IEnumerable<string> urls)
        {
            foreach (var u in urls)
            {
                var r = await Download(item, kind, u);
                if (r != null) return r;
            }
            return null;
        }

        private static async Task<string> Download(LibraryItem item, string kind, string url)
        {
            try
            {
                using var resp = await Http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) return null;
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.Length < 512) return null;
                var ext = Path.GetExtension(new Uri(url).AbsolutePath);
                if (string.IsNullOrEmpty(ext) || ext.Length > 5) ext = ".jpg";
                var path = Path.Combine(AppPaths.ArtDir, $"{item.Id}_{kind}{ext}");
                await File.WriteAllBytesAsync(path, bytes);
                ImageCache.Invalidate(path);
                Log.Debug($"Скачано {kind} для «{item.Name}»");
                return path;
            }
            catch (Exception ex) { Log.Debug($"Загрузка {url}: {ex.Message}"); return null; }
        }

        // ---------------- значок из exe / ярлыка ----------------

        public static void TryExtractIcon(LibraryItem item)
        {
            var src = item.Path;
            if (item.IsSteam && string.IsNullOrEmpty(src) && !string.IsNullOrEmpty(item.SteamInstallDir) && Directory.Exists(item.SteamInstallDir))
            {
                src = Directory.GetFiles(item.SteamInstallDir, "*.exe", SearchOption.TopDirectoryOnly)
                        .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
            }
            if (string.IsNullOrEmpty(src) || !File.Exists(src)) return;
            try
            {
                var bmp = ShellImage(src, 256);
                if (bmp == null) return;
                var path = Path.Combine(AppPaths.ArtDir, $"{item.Id}_icon.png");
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var fs = File.Create(path)) enc.Save(fs);
                ImageCache.Invalidate(path);
                item.Icon = path;
            }
            catch (Exception ex) { Log.Debug("Значок: " + ex.Message); }
        }

        public static BitmapSource ShellImage(string path, int size)
        {
            var iid = typeof(Win32.IShellItemImageFactory).GUID;
            Win32.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item);
            var factory = (Win32.IShellItemImageFactory)item;
            const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;
            if (factory.GetImage(new Win32.SIZE { cx = size, cy = size }, SIIGBF_BIGGERSIZEOK | SIIGBF_ICONONLY, out var hbm) != 0) return null;
            try
            {
                var ds = new Win32.DIBSECTION();
                if (Win32.GetObject(hbm, Marshal.SizeOf<Win32.DIBSECTION>(), ref ds) == 0 || ds.dsBm.bmBits == IntPtr.Zero) return null;
                int w = ds.dsBm.bmWidth, h = ds.dsBm.bmHeight, stride = ds.dsBm.bmWidthBytes;
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, ds.dsBm.bmBits, stride * h, stride);
                BitmapSource result = bmp;
                if (ds.dsBmih.biHeight > 0)
                    result = new TransformedBitmap(bmp, new ScaleTransform(1, -1));
                var final = new WriteableBitmap(result);
                final.Freeze();
                return final;
            }
            finally { Win32.DeleteObject(hbm); Marshal.ReleaseComObject(factory); }
        }

        // ---------------- ярлыки ----------------

        public static (string target, string args, string workDir) ResolveShortcut(string lnk)
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                dynamic sh = Activator.CreateInstance(t);
                dynamic sc = sh.CreateShortcut(lnk);
                string target = sc.TargetPath, args = sc.Arguments, wd = sc.WorkingDirectory;
                Marshal.FinalReleaseComObject(sc);
                Marshal.FinalReleaseComObject(sh);
                return (target ?? "", args ?? "", wd ?? "");
            }
            catch { return ("", "", ""); }
        }

        /// <summary>Создаёт элемент библиотеки из выбранного файла (exe, lnk, url).</summary>
        public static LibraryItem ItemFromFile(string file)
        {
            var item = new LibraryItem { Kind = "game", Path = file };
            var ext = Path.GetExtension(file).ToLowerInvariant();
            item.Name = Path.GetFileNameWithoutExtension(file);
            if (ext == ".url")
            {
                var url = File.ReadAllLines(file).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))?.Substring(4) ?? "";
                var m = System.Text.RegularExpressions.Regex.Match(url, @"steam://rungameid/(\d+)");
                if (m.Success)
                {
                    item.SteamAppId = int.Parse(m.Groups[1].Value);
                    var sg = SteamLibrary.InstalledGames().FirstOrDefault(g => g.AppId == item.SteamAppId);
                    if (sg != null) { item.SteamInstallDir = sg.InstallDir; item.Name = sg.Name; }
                    item.Path = "";
                }
            }
            else if (ext == ".exe")
            {
                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(file);
                    var desc = !string.IsNullOrWhiteSpace(vi.ProductName) ? vi.ProductName : vi.FileDescription;
                    if (!string.IsNullOrWhiteSpace(desc) && desc.Length < 60) item.Name = desc.Trim();
                }
                catch { }
            }
            return item;
        }
    }

    /// <summary>Асинхронная загрузка и кэш изображений для плиток.</summary>
    public static class ImageCache
    {
        private static readonly Dictionary<string, BitmapSource> Cache = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly object Sync = new object();

        public static void Clear() { lock (Sync) Cache.Clear(); }

        public static void Invalidate(string path)
        {
            lock (Sync)
            {
                foreach (var k in Cache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
                    Cache.Remove(k);
            }
        }

        public static BitmapSource TryGet(string path, int decodeWidth)
        {
            lock (Sync) return Cache.TryGetValue(path + "|" + decodeWidth, out var b) ? b : null;
        }

        public static Task<BitmapSource> LoadAsync(string path, int decodeWidth)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Task.FromResult<BitmapSource>(null);
            var cached = TryGet(path, decodeWidth);
            if (cached != null) return Task.FromResult(cached);
            return Task.Run(() =>
            {
                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
                    using (var fs = File.OpenRead(path)) { bi.StreamSource = fs; bi.EndInit(); }
                    bi.Freeze();
                    lock (Sync) Cache[path + "|" + decodeWidth] = bi;
                    return (BitmapSource)bi;
                }
                catch (Exception ex) { Log.Debug("Картинка " + path + ": " + ex.Message); return null; }
            });
        }
    }
}
