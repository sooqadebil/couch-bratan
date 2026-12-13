using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using CouchBratan.Core;
using CouchBratan.Services;
using Microsoft.Win32;

namespace CouchBratan.UI
{
    public static class Dialogs
    {
        private static LauncherWindow W => LauncherWindow.Instance;

        // ---------------- меню плитки ----------------

        public static void TileActions(LibraryItem item, string section)
        {
            var d = new DialogLayer(item.Name, item.IsSite ? item.Url : (item.IsSteam ? "Игра Steam" : item.Path), 720);
            d.Form.SetRows(new FormRow[]
            {
                new ButtonRow(item.IsSite ? "Открыть" : "Играть", () => { d.Close(); W.Launch(item); }, icon: ""),
                new ButtonRow("Переместить", () => { d.Close(); W.Home.StartMove(item, section); }, icon: "",
                    desc: "Стрелками или стиком двигайте плитку, A или B — готово"),
                new ButtonRow("Изменить", () => { d.Close(); EditItem(item); }, icon: ""),
                new ButtonRow(item.Favorite ? "Убрать из избранного" : "В избранное", () =>
                {
                    d.Close();
                    item.Favorite = !item.Favorite;
                    Library.Save();
                    if (item.Favorite && !AppSettings.Current.Home.ShowFavorites)
                        W.Toast("Добавлено в избранное. Раздел «Избранное» включается в Настройках → Главный экран.");
                }, icon: item.Favorite ? "" : ""),
                new ButtonRow("Скрыть", () =>
                {
                    d.Close();
                    item.Hidden = true;
                    Library.Save();
                    W.Toast($"«{item.Name}» скрыта. Вернуть: Настройки → Главный экран → Скрытые плитки.");
                }, icon: ""),
                new ButtonRow("Обновить оформление", () =>
                {
                    d.Close();
                    if (item.IsSite) { W.Toast("Для сайтов выберите картинку вручную в «Изменить»."); return; }
                    W.Toast("Загружаю оформление…");
                    _ = ArtService.FetchAsync(item, true);
                }, icon: ""),
                new ButtonRow("Удалить", () => { d.Close(); ConfirmDelete(item); }, icon: "") { Danger = true },
            });
            W.ShowLayer(d);
        }

        public static void ConfirmDelete(LibraryItem item, Action after = null)
        {
            W.ShowLayer(new ConfirmLayer("Удалить плитку?", $"«{item.Name}» пропадёт из лаунчера. Сама игра и её файлы останутся на диске.", "Удалить", () =>
            {
                if (item.SteamAppId > 0 && !Library.Data.SeenSteamApps.Contains(item.SteamAppId)) Library.Data.SeenSteamApps.Add(item.SteamAppId);
                Library.Remove(item);
                SoundService.Play(UiSound.Back);
                after?.Invoke();
            }, danger: true));
        }

        // ---------------- добавление ----------------

        public static void AddMenu()
        {
            var d = new DialogLayer("Добавить", null, 720);
            d.Form.SetRows(new FormRow[]
            {
                new ButtonRow("Игру: выбрать exe или ярлык", () => { d.Close(); AddGameFromFile(); }, icon: ""),
                new ButtonRow("Импорт из Steam", () => { d.Close(); SteamImport(SteamLibrary.InstalledGames(), false); }, icon: ""),
                new ButtonRow("Сайт", () => { d.Close(); AddSite(); }, icon: ""),
            });
            W.ShowLayer(d);
        }

        public static void AddGameMenu()
        {
            var d = new DialogLayer("Добавить игру", null, 720);
            d.Form.SetRows(new FormRow[]
            {
                new ButtonRow("Выбрать exe или ярлык", () => { d.Close(); AddGameFromFile(); }, icon: ""),
                new ButtonRow("Импорт из Steam", () => { d.Close(); SteamImport(SteamLibrary.InstalledGames(), false); }, icon: ""),
            });
            W.ShowLayer(d);
        }

        public static void AddGameFromFile()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Выберите игру",
                Filter = "Игры и ярлыки (*.exe;*.lnk;*.url)|*.exe;*.lnk;*.url|Все файлы|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            };
            W.ShowMouseCursor();
            if (dlg.ShowDialog(W) != true) return;
            var item = ArtService.ItemFromFile(dlg.FileName);
            if (item.SteamAppId > 0 && Library.Data.Items.Any(i => i.SteamAppId == item.SteamAppId))
            {
                W.Toast("Эта игра Steam уже есть в лаунчере.", true);
                return;
            }
            Library.Add(item);
            if (AppSettings.Current.Library.AutoArt) _ = ArtService.FetchAsync(item);
            else ArtService.TryExtractIcon(item);
            EditItem(item, true);
        }

        public static void AddSite()
        {
            var item = new LibraryItem { Kind = "site", Name = "", Url = "https://" };
            EditItem(item, false, isNew: true);
        }

        // ---------------- Steam ----------------

        public static void SteamImport(List<SteamGame> games, bool onlyNew)
        {
            if (games.Count == 0)
            {
                W.Toast(string.IsNullOrEmpty(SteamLibrary.SteamPath) ? "Steam не найден. Укажите путь в Настройках → Библиотека." : "Установленных игр Steam не найдено.", true);
                return;
            }
            var have = new HashSet<int>(Library.Data.Items.Where(i => i.SteamAppId > 0).Select(i => i.SteamAppId));
            var pick = new Dictionary<int, bool>();
            foreach (var g in games) pick[g.AppId] = !have.Contains(g.AppId);
            var d = new DialogLayer(onlyNew ? "Новые игры Steam" : "Импорт из Steam",
                onlyNew ? $"Найдено новых игр: {games.Count}. Отметьте, какие добавить." : "Отметьте игры, которые нужны в лаунчере.", 900);
            var rows = new List<FormRow>
            {
                new ButtonRow("Импортировать выбранные", () =>
                {
                    d.Close();
                    var added = new List<LibraryItem>();
                    foreach (var g in games)
                    {
                        if (!Library.Data.SeenSteamApps.Contains(g.AppId)) Library.Data.SeenSteamApps.Add(g.AppId);
                        if (!pick[g.AppId] || have.Contains(g.AppId)) continue;
                        var item = SteamLibrary.ToItem(g);
                        Library.Add(item);
                        added.Add(item);
                    }
                    Library.Save();
                    W.Toast(added.Count == 0 ? "Ничего не добавлено" : $"Добавлено игр: {added.Count}. Оформление загружается…");
                    if (AppSettings.Current.Library.AutoArt) FetchAll(added);
                    else foreach (var i in added) ArtService.TryExtractIcon(i);
                }, () => $"{pick.Count(p => p.Value && !have.Contains(p.Key))} шт.", icon: ""),
                new ButtonRow("Выбрать все", () => { foreach (var k in pick.Keys.ToList()) pick[k] = true; d.Form.RefreshValues(); }),
                new ButtonRow("Снять все", () => { foreach (var k in pick.Keys.ToList()) pick[k] = false; d.Form.RefreshValues(); }),
                new HeaderRow("Игры"),
            };
            foreach (var g in games)
            {
                var game = g;
                if (have.Contains(g.AppId))
                    rows.Add(new InfoRow($"{g.Name} — уже в лаунчере"));
                else
                    rows.Add(new ToggleRow(g.Name, () => pick[game.AppId], v => pick[game.AppId] = v));
            }
            d.Form.MaxHeight = 620;
            d.Form.SetRows(rows);
            d.OnBack = () =>
            {
                if (onlyNew)
                    foreach (var g in games) if (!Library.Data.SeenSteamApps.Contains(g.AppId)) Library.Data.SeenSteamApps.Add(g.AppId);
                Library.Save();
                d.Close();
            };
            W.ShowLayer(d);
        }

        public static async void FetchAll(IEnumerable<LibraryItem> items)
        {
            foreach (var i in items.ToList())
            {
                await ArtService.FetchAsync(i);
                await Task.Delay(150);
            }
        }

        // ---------------- скрытые ----------------

        public static void HiddenTiles()
        {
            var hidden = Library.Data.Items.Where(i => i.Hidden).ToList();
            if (hidden.Count == 0) { W.Toast("Скрытых плиток нет"); return; }
            var d = new DialogLayer("Скрытые плитки", "Включите, чтобы вернуть плитку на главный экран.", 820);
            d.Form.SetRows(hidden.Select(i => (FormRow)new ToggleRow(i.Name, () => !i.Hidden, v => { i.Hidden = !v; Library.Save(); })));
            W.ShowLayer(d);
        }

        // ---------------- редактирование ----------------

        private static List<Opt> ResolutionOptions()
        {
            var tv = ConsoleMode.FindTv();
            var modes = tv != null && tv.Active ? DisplayManager.GetModes(tv.GdiName) : new List<DisplayModeInfo>();
            var res = modes.Select(m => $"{m.Width}x{m.Height}").Distinct().ToList();
            if (res.Count == 0) res = new List<string> { "3840x2160", "2560x1440", "1920x1080", "1280x720" };
            return res.Select(r => new Opt(r, r.Replace("x", " × "))).ToList();
        }

        private static List<Opt> HzOptions(int w, int h)
        {
            var tv = ConsoleMode.FindTv();
            var modes = tv != null && tv.Active ? DisplayManager.GetModes(tv.GdiName) : new List<DisplayModeInfo>();
            var hz = modes.Where(m => m.Width == w && m.Height == h).Select(m => m.Hz).Distinct().OrderBy(x => x).ToList();
            if (hz.Count == 0) hz = new List<int> { 24, 30, 50, 60, 100, 120, 144 };
            return hz.Select(x => new Opt(x, x + " Гц")).ToList();
        }

        public static IList<Opt> ColorOptions(bool withAuto)
        {
            var list = new List<Opt>();
            if (withAuto) list.Add(new Opt("", "Автоматически"));
            list.AddRange(new[]
            {
                ("#FF0033", "Красный"), ("#E50914", "Тёмно-красный"), ("#9146FF", "Фиолетовый"), ("#0A84FF", "Синий"),
                ("#30D158", "Зелёный"), ("#FF9F0A", "Оранжевый"), ("#FF375F", "Розовый"), ("#64D2FF", "Голубой"),
                ("#FFD60A", "Жёлтый"), ("#3A3D5C", "Графит"), ("#1C1C1E", "Чёрный"), ("#8E8E93", "Серый"),
            }.Select(c => new Opt(c.Item1, c.Item2)));
            return list;
        }

        public static Brush SwatchBrush(Opt o)
        {
            var s = o.Value as string;
            return string.IsNullOrEmpty(s) ? Theme.Row : new SolidColorBrush(Theme.ParseColor(s, Colors.Gray));
        }

        public static void EditItem(LibraryItem original, bool justAdded = false, bool isNew = false)
        {
            var e = JsonStore.Clone(original);
            bool site = e.IsSite;
            var title = isNew ? "Новый сайт" : justAdded ? "Игра добавлена" : "Изменить";
            var d = new DialogLayer(title, justAdded ? "Проверьте название и путь. Оформление загружается автоматически." : null, 1080);
            bool artTouched = false;
            string ArtName(string p) => string.IsNullOrEmpty(p) ? "нет" : (File.Exists(p) ? Path.GetFileName(p) : "файл не найден");

            void PickImage(string kind)
            {
                var dlg = new OpenFileDialog { Title = "Выберите картинку", Filter = "Картинки|*.png;*.jpg;*.jpeg;*.bmp;*.webp|Все файлы|*.*" };
                W.ShowMouseCursor();
                if (dlg.ShowDialog(W) != true) return;
                try
                {
                    var path = ArtService.ImportImage(e, kind, dlg.FileName);
                    if (kind == "cover") e.Cover = path; else if (kind == "hero") e.Hero = path; else e.Logo = path;
                    artTouched = true;
                    d.Form.RefreshValues();
                }
                catch (Exception ex) { W.Toast("Не удалось скопировать картинку: " + ex.Message, true); }
            }

            var rows = new List<FormRow>
            {
                new TextRow("Название", () => e.Name, v => e.Name = v),
            };
            if (site)
            {
                rows.Add(new TextRow("Адрес сайта", () => e.Url, v => e.Url = v, "Например https://www.twitch.tv"));
            }
            else
            {
                rows.Add(new TextRow("Файл запуска", () => e.Path, v => e.Path = v, e.IsSteam ? "Для игр Steam можно оставить пустым: запуск пойдёт через Steam." : "exe, ярлык (.lnk) или интернет-ярлык (.url)"));
                rows.Add(new ButtonRow("Выбрать файл…", () =>
                {
                    var dlg = new OpenFileDialog { Filter = "Игры и ярлыки (*.exe;*.lnk;*.url)|*.exe;*.lnk;*.url|Все файлы|*.*" };
                    W.ShowMouseCursor();
                    if (dlg.ShowDialog(W) == true) { e.Path = dlg.FileName; d.Form.RefreshValues(); }
                }, icon: ""));
                rows.Add(new TextRow("Аргументы запуска", () => e.Args, v => e.Args = v, "Параметры командной строки, например -fullscreen"));
                rows.Add(new TextRow("Рабочая папка", () => e.WorkDir, v => e.WorkDir = v, "Пусто — папка, где лежит exe") { Placeholder = "автоматически" });
                rows.Add(new ToggleRow("Запускать от администратора", () => e.RunAsAdmin, v => e.RunAsAdmin = v, "Windows покажет запрос прав (UAC) при запуске"));
                rows.Add(new TextRow("Процесс для отслеживания", () => e.WatchProcess, v => e.WatchProcess = v,
                    "Имя процесса игры без .exe (можно несколько через запятую). Пусто — определять автоматически. Нужно, если лаунчер не замечает закрытие игры.") { Placeholder = "автоматически" });
                rows.Add(new TextRow("Steam AppID", () => e.SteamAppId > 0 ? e.SteamAppId.ToString() : "", v => e.SteamAppId = int.TryParse(v, out var n) ? n : 0,
                    "Номер игры в магазине Steam (store.steampowered.com/app/НОМЕР). Нужен для запуска через Steam и официальных обложек. ID SteamGridDB сюда не вписывайте — для него поле ниже.") { Placeholder = "нет" });
            }

            rows.Add(new HeaderRow("Оформление"));
            if (!site)
                rows.Add(new TextRow("ID SteamGridDB", () => e.SgdbId > 0 ? e.SgdbId.ToString() : "", v => e.SgdbId = ArtService.ParseSgdbId(v),
                    "Номер или ссылка на страницу игры на SteamGridDB, например steamgriddb.com/game/5309313. Пусто — искать по названию. После ввода нажмите «Загрузить оформление автоматически».") { Placeholder = "по названию" });
            rows.Add(new ButtonRow("Обложка плитки", () => PickImage("cover"), () => ArtName(e.Cover), "Выбрать свою картинку", ""));
            rows.Add(new ButtonRow("Фон баннера", () => PickImage("hero"), () => ArtName(e.Hero), "Широкая картинка для верхнего баннера и фона", ""));
            rows.Add(new ButtonRow("Логотип", () => PickImage("logo"), () => ArtName(e.Logo), "Прозрачный PNG с названием игры", ""));
            if (!site)
            {
                rows.Add(new ButtonRow("Загрузить оформление автоматически", () =>
                {
                    W.Toast("Загружаю оформление…");
                    artTouched = true;
                    var temp = e;
                    _ = ArtService.FetchAsync(temp, true).ContinueWith(_ => W.Dispatcher.BeginInvoke(new Action(() => d.Form.RefreshValues())));
                }, icon: ""));
            }
            rows.Add(new ButtonRow("Сбросить оформление", () => { e.Cover = ""; e.Hero = ""; e.Logo = ""; artTouched = true; d.Form.RefreshValues(); }, icon: ""));
            rows.Add(new ChoiceRow("Цвет плитки без обложки", ColorOptions(true), () => e.Color ?? "", v => e.Color = (string)v) { Swatch = SwatchBrush });

            if (!site)
            {
                rows.Add(new HeaderRow("Экран ТВ для этой игры"));
                rows.Add(new ToggleRow("Свой режим экрана", () => e.OverrideTv, v => e.OverrideTv = v, "На время игры поставить другое разрешение, частоту или HDR, потом вернуть обратно"));
                rows.Add(new ChoiceRow("Разрешение", () => ResolutionOptions(), () => $"{e.OvWidth}x{e.OvHeight}", v =>
                {
                    var p = ((string)v).Split('x');
                    e.OvWidth = int.Parse(p[0]); e.OvHeight = int.Parse(p[1]);
                }) { Visible = () => e.OverrideTv });
                rows.Add(new ChoiceRow("Частота", () => HzOptions(e.OvWidth, e.OvHeight), () => e.OvHz, v => e.OvHz = (int)v) { Visible = () => e.OverrideTv });
                rows.Add(new ChoiceRow("HDR", new[] { new Opt("keep", "Не трогать"), new Opt("on", "Включать"), new Opt("off", "Выключать") }, () => e.OvHdr, v => e.OvHdr = (string)v) { Visible = () => e.OverrideTv });
            }

            rows.Add(new HeaderRow("Показ"));
            rows.Add(new ToggleRow("В избранном", () => e.Favorite, v => e.Favorite = v));
            rows.Add(new ToggleRow("Скрыта", () => e.Hidden, v => e.Hidden = v, "Скрытые плитки не показываются на главном экране"));

            rows.Add(new HeaderRow(""));
            rows.Add(new ButtonRow("Сохранить", () =>
            {
                if (string.IsNullOrWhiteSpace(e.Name)) { W.Toast("Укажите название", true); return; }
                if (site && (string.IsNullOrWhiteSpace(e.Url) || e.Url == "https://")) { W.Toast("Укажите адрес сайта", true); return; }
                d.Close();
                // Оформление могло догрузиться в фоне, пока был открыт редактор
                var live = Library.Find(original.Id);
                if (!artTouched && live != null) { e.Cover = live.Cover; e.Hero = live.Hero; e.Logo = live.Logo; }
                if (string.IsNullOrEmpty(e.Icon) && live != null) e.Icon = live.Icon;
                if (isNew)
                {
                    Library.Add(e);
                }
                else
                {
                    var idx = Library.Data.Items.FindIndex(i => i.Id == original.Id);
                    if (idx >= 0) Library.Data.Items[idx] = e; else Library.Data.Items.Add(e);
                    Library.Save();
                }
                ImageCache.Clear();
                W.Toast("Сохранено");
            }, icon: ""));
            rows.Add(new ButtonRow("Отмена", () => d.Close(), icon: ""));
            if (!isNew)
                rows.Add(new ButtonRow("Удалить", () => { d.Close(); ConfirmDelete(original); }, icon: "") { Danger = true });

            d.Form.MaxHeight = 640;
            d.Form.SetRows(rows);
            W.ShowLayer(d);
        }
    }
}
