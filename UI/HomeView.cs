using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using CouchBratan.Core;
using CouchBratan.Native;
using CouchBratan.Services;

namespace CouchBratan.UI
{
    public class HomeView : Layer
    {
        private const double SidePad = 96;
        private readonly List<List<TileView>> _rows = new List<List<TileView>>();
        private readonly Dictionary<int, FrameworkElement> _rowHeaders = new Dictionary<int, FrameworkElement>();
        private readonly List<FrameworkElement> _rowElements = new List<FrameworkElement>();
        private int _r = -1, _c;
        private TileView _moving;

        private readonly ScrollHost _content = new ScrollHost();
        private readonly StackPanel _shelf = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        private readonly TranslateTransform _shelfShift = new TranslateTransform();
        private double _shelfOffset;

        private readonly Grid _banner = new Grid();
        private readonly Image _heroA = new Image { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
        private readonly Image _heroB = new Image { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top, Opacity = 0 };
        private bool _heroFront;
        private string _heroPath;
        private readonly Image _logo = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxHeight = 170, MaxWidth = 620 };
        private readonly TextBlock _title = new TextBlock();
        private readonly TextBlock _meta = new TextBlock();
        private readonly StackPanel _bannerText = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };

        private readonly TextBlock _greeting = new TextBlock();
        private readonly TextBlock _clock = new TextBlock();
        private readonly TextBlock _date = new TextBlock();
        private readonly TextBlock _net = new TextBlock();
        private readonly StackPanel _battery = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel _hints = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };

        private readonly DispatcherTimer _bannerDelay;
        private TileView _pendingBanner;

        public HomeView()
        {
            _bannerDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _bannerDelay.Tick += (_, __) => { _bannerDelay.Stop(); UpdateBanner(_pendingBanner); };
            _shelf.RenderTransform = _shelfShift;
            _content.Children.Add(_shelf);
            // Плавное исчезновение плиток у верхнего и нижнего края полки
            // Маска в пикселях видимой области: иначе WPF берёт границы всего содержимого полки
            // и прячет заголовки и подписи, даже когда они на экране.
            var fade = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, 1000) };
            var fadeTop = new GradientStop(Colors.Black, 0);
            var fadeBottom = new GradientStop(Colors.Black, 1);
            fade.GradientStops.Add(new GradientStop(Colors.Black, 0));
            fade.GradientStops.Add(fadeTop);
            fade.GradientStops.Add(fadeBottom);
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            _content.OpacityMask = fade;
            _content.SizeChanged += (_, __) =>
            {
                double hgt = Math.Max(1, _content.ActualHeight);
                fade.EndPoint = new Point(0, hgt);
                fadeTop.Offset = 0;
                fadeBottom.Offset = Math.Max(0, 1 - 36 / hgt);
            };
            _content.PreviewMouseWheel += (_, e) => { ScrollBy(-e.Delta * 1.2); e.Handled = true; };
            Build();
        }

        public TileView Focused => _r >= 0 && _r < _rows.Count && _c < _rows[_r].Count ? _rows[_r][_c] : null;

        // ================= построение =================

        public void Build()
        {
            var keepSection = Focused?.Section;
            var keepId = Focused?.Item?.Id ?? Focused?.AddKind;
            Children.Clear();
            // Постоянные элементы переиспользуются — отцепляем их от старых контейнеров
            foreach (FrameworkElement el in new FrameworkElement[] { _heroA, _heroB, _logo, _title, _meta, _bannerText, _greeting, _clock, _date, _net, _battery, _hints })
                Detach(el);
            RowDefinitions.Clear();
            var a = AppSettings.Current.Appearance;
            double stageH = LauncherWindow.Instance?.StageHeight ?? 1080;

            RowDefinitions.Add(new RowDefinition { Height = new GridLength(100) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(a.Banner ? stageH * Math.Clamp(a.BannerHeightPct, 20, 70) / 100.0 - 100 : 0) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(76) });

            // Баннер растянут под верхнюю панель
            BuildBanner();
            Grid.SetRow(_banner, 0);
            Grid.SetRowSpan(_banner, 2);
            Children.Add(_banner);
            _banner.Visibility = a.Banner ? Visibility.Visible : Visibility.Collapsed;

            var top = BuildTopBar();
            Grid.SetRow(top, 0);
            Children.Add(top);

            Grid.SetRow(_content, 2);
            Children.Add(_content);

            BuildHints();
            var hintsHost = new Border { Child = _hints, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(hintsHost, 3);
            Children.Add(hintsHost);

            BuildShelf();
            UpdateStatus();

            // Вернуть фокус туда, где он был
            int fr = -1, fc = 0;
            for (int r = 0; r < _rows.Count && fr < 0; r++)
                for (int c = 0; c < _rows[r].Count; c++)
                {
                    var t = _rows[r][c];
                    if ((t.Item?.Id ?? t.AddKind) == keepId && (keepSection == null || t.Section == keepSection)) { fr = r; fc = c; break; }
                }
            if (fr < 0)
                for (int r = 0; r < _rows.Count && fr < 0; r++)
                    for (int c = 0; c < _rows[r].Count; c++)
                        if ((_rows[r][c].Item?.Id ?? _rows[r][c].AddKind) == keepId) { fr = r; fc = c; break; }
            _r = -1;
            if (_rows.Count > 0)
            {
                if (fr < 0) { fr = 0; fc = 0; }
                Dispatcher.BeginInvoke(new Action(() => SetFocus(fr, fc, 0, 0, false)), DispatcherPriority.Loaded);
            }
        }

        private static void Detach(FrameworkElement el)
        {
            switch (el.Parent)
            {
                case Panel p: p.Children.Remove(el); break;
                case Decorator d: d.Child = null; break;
                case ContentControl c: c.Content = null; break;
            }
        }

        private FrameworkElement BuildTopBar()
        {
            var dock = new DockPanel { Margin = new Thickness(SidePad, 26, SidePad - 10, 0), LastChildFill = true };
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(right, Dock.Right);

            Brush fg = Brushes.White;
            _net.FontFamily = Theme.Icons; _net.FontSize = 26; _net.Foreground = fg; _net.Margin = new Thickness(0, 0, 26, 0); _net.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(_net);
            _battery.Margin = new Thickness(0, 0, 28, 0);
            right.Children.Add(_battery);
            var clockStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _clock.FontFamily = Theme.Font; _clock.FontSize = 34; _clock.Foreground = fg; _clock.FontWeight = FontWeights.Medium; _clock.HorizontalAlignment = HorizontalAlignment.Right;
            _date.FontFamily = Theme.Font; _date.FontSize = 18; _date.Foreground = Theme.B("#B3FFFFFF"); _date.HorizontalAlignment = HorizontalAlignment.Right;
            clockStack.Children.Add(_clock);
            clockStack.Children.Add(_date);
            right.Children.Add(clockStack);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(30, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            buttons.Children.Add(IconButton("", "Добавить", () => Dialogs.AddMenu()));
            buttons.Children.Add(IconButton("", "Настройки", () => LauncherWindow.Instance.OpenSettings()));
            buttons.Children.Add(IconButton("", "Центр управления", () => LauncherWindow.Instance.OpenControlCenter()));
            right.Children.Add(buttons);
            dock.Children.Add(right);

            _greeting.FontFamily = Theme.Font; _greeting.FontSize = 30; _greeting.FontWeight = FontWeights.SemiBold; _greeting.Foreground = fg;
            _greeting.VerticalAlignment = VerticalAlignment.Center;
            _greeting.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.6 };
            dock.Children.Add(_greeting);
            return dock;
        }

        private FrameworkElement IconButton(string glyph, string tip, Action click)
        {
            var b = new Border
            {
                Width = 54, Height = 54, CornerRadius = new CornerRadius(27), Margin = new Thickness(8, 0, 0, 0),
                Background = Theme.B("#26FFFFFF"), Cursor = Cursors.Hand, ToolTip = tip,
                Child = new TextBlock { Text = glyph, FontFamily = Theme.Icons, FontSize = 22, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            b.MouseEnter += (_, __) => b.Background = Theme.B("#55FFFFFF");
            b.MouseLeave += (_, __) => b.Background = Theme.B("#26FFFFFF");
            b.MouseLeftButtonUp += (_, e) => { SoundService.Play(UiSound.Select); click(); e.Handled = true; };
            return b;
        }

        private void BuildBanner()
        {
            _banner.Children.Clear();
            var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            mask.GradientStops.Add(new GradientStop(Colors.Black, 0));
            mask.GradientStops.Add(new GradientStop(Colors.Black, 0.55));
            mask.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            var heroHost = new Grid { OpacityMask = mask, ClipToBounds = true };
            heroHost.Children.Add(_heroA);
            heroHost.Children.Add(_heroB);
            _banner.Children.Add(heroHost);
            // Затемнения лежат под той же маской, что и картинка, — без резкого края снизу
            var side = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            side.GradientStops.Add(new GradientStop(Color.FromArgb(170, 0, 0, 0), 0));
            side.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.65));
            heroHost.Children.Add(new Rectangle { Fill = side, IsHitTestVisible = false });
            var topShade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            topShade.GradientStops.Add(new GradientStop(Color.FromArgb(120, 0, 0, 0), 0));
            topShade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.3));
            heroHost.Children.Add(new Rectangle { Fill = topShade, IsHitTestVisible = false });
            Panel.SetZIndex(_heroA, 0); Panel.SetZIndex(_heroB, 0);

            _bannerText.Children.Clear();
            _bannerText.Margin = new Thickness(SidePad, 0, 0, 34);
            _title.FontFamily = Theme.Font; _title.FontSize = 64; _title.FontWeight = FontWeights.Bold; _title.Foreground = Brushes.White;
            _title.TextTrimming = TextTrimming.CharacterEllipsis; _title.MaxWidth = 1100;
            _meta.FontFamily = Theme.Font; _meta.FontSize = 24; _meta.Foreground = Theme.B("#CCFFFFFF"); _meta.Margin = new Thickness(0, 12, 0, 0);
            _bannerText.Children.Add(_logo);
            _bannerText.Children.Add(_title);
            _bannerText.Children.Add(_meta);
            _bannerText.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.5 };
            _banner.Children.Add(_bannerText);
        }

        private void BuildHints()
        {
            _hints.Children.Clear();
            if (_moving != null)
            {
                _hints.Children.Add(Hint("DPad", "Переместить"));
                _hints.Children.Add(Hint("A", "Готово"));
                _hints.Children.Add(Hint("B", "Готово"));
                return;
            }
            var t = Focused;
            string open = t == null ? "Открыть" : t.Item == null ? "Добавить" : t.Item.IsSite ? "Открыть" : "Играть";
            _hints.Children.Add(Hint("A", open));
            if (t?.Item != null) _hints.Children.Add(Hint("Y", "Действия"));
            _hints.Children.Add(Hint("X", "Добавить"));
            _hints.Children.Add(Hint("Menu", "Настройки"));
            _hints.Children.Add(Hint("View", "Центр управления"));
        }

        private FrameworkElement Hint(string key, string text)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 0, 22, 0) };
            var glyph = ButtonGlyph.Create(key, 36);
            glyph.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(glyph);
            var tb = Theme.Label(text, 20, Theme.B("#CCFFFFFF"));
            tb.VerticalAlignment = VerticalAlignment.Center;
            tb.Margin = new Thickness(10, 0, 0, 0);
            sp.Children.Add(tb);
            return sp;
        }

        private IEnumerable<LibraryItem> Sorted(IEnumerable<LibraryItem> items)
        {
            switch (AppSettings.Current.Home.Sort)
            {
                case "alpha": return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase);
                case "lastplayed": return items.OrderByDescending(i => i.LastPlayed ?? DateTime.MinValue).ThenBy(i => i.Order);
                case "added": return items.OrderByDescending(i => i.Added);
                default: return items.OrderBy(i => i.Order);
            }
        }

        private void BuildShelf()
        {
            foreach (var row in _rows) foreach (var t in row) t.SetWiggle(false);
            _shelf.Children.Clear();
            _rows.Clear();
            _rowHeaders.Clear();
            _rowElements.Clear();
            _shelfOffset = 0;
            _shelfShift.BeginAnimation(TranslateTransform.YProperty, null);
            _shelfShift.Y = 0;

            var a = AppSettings.Current.Appearance;
            var h = AppSettings.Current.Home;
            double stageW = LauncherWindow.Instance?.StageWidth ?? 1920;
            int cols = Math.Clamp(a.TilesPerRow, 3, 8);
            double cellW = (stageW - SidePad * 2) / cols;
            double sizeF = a.TileSize switch { "small" => 0.8, "large" => 0.97, _ => 0.9 };
            double tileW = cellW * sizeF;
            double ratio = a.TileShape switch { "portrait" => 1.5, "square" => 1.0, _ => 9.0 / 16.0 };
            double tileH = tileW * ratio;
            double labelH = a.Labels == "never" ? 0 : 46;
            double gap = Math.Max(26, cellW - tileW);

            var visible = Library.Data.Items.Where(i => !i.Hidden).ToList();
            foreach (var key in h.SectionOrder)
            {
                List<LibraryItem> items; string title; string addKind = null;
                switch (key)
                {
                    case "recent":
                        if (!h.ShowRecent) continue;
                        items = visible.Where(i => i.LastPlayed.HasValue).OrderByDescending(i => i.LastPlayed).Take(Math.Max(1, h.RecentCount)).ToList();
                        title = "Недавние";
                        break;
                    case "games":
                        items = Sorted(visible.Where(i => !i.IsSite)).ToList();
                        title = "Игры"; addKind = "game";
                        break;
                    case "sites":
                        items = Sorted(visible.Where(i => i.IsSite)).ToList();
                        title = "Приложения и сайты"; addKind = "site";
                        break;
                    case "favorites":
                        if (!h.ShowFavorites) continue;
                        items = Sorted(visible.Where(i => i.Favorite)).ToList();
                        title = "Избранное";
                        break;
                    default: continue;
                }
                if (items.Count == 0 && addKind == null) continue;

                var header = Theme.Label(title, 26, Theme.B("#D9FFFFFF"), FontWeights.SemiBold);
                header.Margin = new Thickness(SidePad + (cellW - tileW) / 2, 18, 0, 16);
                header.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = 0.5 };
                _shelf.Children.Add(header);
                bool firstRow = true;

                var cells = items.Select(i => (item: i, add: (string)null)).ToList();
                if (addKind != null) cells.Add((null, addKind));
                for (int start = 0; start < cells.Count; start += cols)
                {
                    var rowPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(SidePad, 0, 0, gap * 0.55) };
                    var rowTiles = new List<TileView>();
                    int rIndex = _rows.Count;
                    for (int k = start; k < Math.Min(cells.Count, start + cols); k++)
                    {
                        var (item, add) = cells[k];
                        var tile = new TileView(item, key, tileW, tileH, labelH, add) { Row = rIndex, Col = k - start };
                        tile.Clicked += t => { FocusTile(t); Activate(t); };
                        tile.RightClicked += t => { FocusTile(t); if (t.Item != null) Dialogs.TileActions(t.Item, t.Section); };
                        // Наведение только выделяет, без прокрутки; и только если мышь правда двигалась
                        // (при прокрутке колесом плитки сами проезжают под неподвижным курсором)
                        tile.Hovered += t => { if (_moving == null && LauncherWindow.Instance.MouseRecentlyMoved) FocusTile(t); };
                        var cell = new Grid { Width = cellW, Height = tileH + labelH };
                        tile.HorizontalAlignment = HorizontalAlignment.Center;
                        cell.Children.Add(tile);
                        rowPanel.Children.Add(cell);
                        rowTiles.Add(tile);
                    }
                    _shelf.Children.Add(rowPanel);
                    _rows.Add(rowTiles);
                    _rowElements.Add(rowPanel);
                    if (firstRow) { _rowHeaders[rIndex] = header; firstRow = false; }
                }
            }
            // Запас снизу, чтобы последний ряд не прилипал к краю
            _shelf.Children.Add(new Border { Height = 80 });
        }

        // ================= статус =================

        public void UpdateStatus()
        {
            var h = AppSettings.Current.Home;
            _greeting.Text = h.Greeting ?? "";
            _clock.Visibility = h.ShowClock ? Visibility.Visible : Visibility.Collapsed;
            _clock.Text = DateTime.Now.ToString(h.Clock24 ? (h.ClockSeconds ? "HH:mm:ss" : "HH:mm") : (h.ClockSeconds ? "h:mm:ss tt" : "h:mm tt"));
            _date.Visibility = h.ShowDate ? Visibility.Visible : Visibility.Collapsed;
            _date.Text = DateTime.Now.ToString("dddd, d MMMM");

            _net.Visibility = h.ShowNetwork ? Visibility.Visible : Visibility.Collapsed;
            if (h.ShowNetwork)
            {
                try
                {
                    var up = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel &&
                        !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) && !n.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)).ToList();
                    bool wifi = up.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
                    bool online = NetworkInterface.GetIsNetworkAvailable() && up.Count > 0;
                    _net.Text = !online ? "" : wifi && !up.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet) ? "" : "";
                    _net.Opacity = online ? 0.9 : 0.4;
                    _net.ToolTip = online ? "Сеть подключена" : "Нет сети";
                }
                catch { _net.Text = ""; }
            }

            _battery.Children.Clear();
            _battery.Visibility = h.ShowBattery ? Visibility.Visible : Visibility.Collapsed;
            if (h.ShowBattery)
            {
                var pad = Theme.Glyph("", 28, Brushes.White);
                pad.Opacity = GamepadService.Connected ? 0.95 : 0.35;
                _battery.Children.Add(pad);
                var bat = GamepadService.Battery();
                if (bat.HasValue && bat.Value.type != XInput.BATTERY_TYPE_WIRED && bat.Value.type != XInput.BATTERY_TYPE_DISCONNECTED && bat.Value.type != XInput.BATTERY_TYPE_UNKNOWN)
                {
                    var bars = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                    for (int i = 0; i < 3; i++)
                        bars.Children.Add(new Border { Width = 7, Height = 16, Margin = new Thickness(1.5, 0, 1.5, 0), CornerRadius = new CornerRadius(2), Background = i < bat.Value.level ? (bat.Value.level <= 1 ? Theme.B("#FF453A") : Brushes.White) : Theme.B("#44FFFFFF") });
                    _battery.Children.Add(bars);
                }
                _battery.ToolTip = GamepadService.Connected ? "Геймпад подключён" : "Геймпад не подключён";
            }
        }

        // ================= фокус и навигация =================

        /// <summary>Выделение мышью: без прокрутки полки.</summary>
        private void FocusTile(TileView t)
        {
            if (t == null) return;
            SetFocus(t.Row, t.Col, 0, 0, true, scroll: false);
        }

        /// <summary>Прокрутка полки колесом мыши: двигается только полка, выделение остаётся на месте.</summary>
        private void ScrollBy(double delta)
        {
            double max = Math.Max(0, _shelf.ActualHeight - _content.ActualHeight);
            double target = Math.Clamp(_shelfOffset + delta, 0, max);
            if (Math.Abs(target - _shelfOffset) < 0.5) return;
            _shelfOffset = target;
            Theme.AnimateTo(_shelfShift, TranslateTransform.YProperty, -target, 180);
        }

        public void SetFocus(int r, int c, int dx, int dy, bool sound, bool scroll = true)
        {
            if (_rows.Count == 0) return;
            r = Math.Clamp(r, 0, _rows.Count - 1);
            c = Math.Clamp(c, 0, _rows[r].Count - 1);
            var old = Focused;
            if (old != null && _r == r && _c == c) return;
            old?.SetFocused(false);
            _r = r; _c = c;
            var t = Focused;
            t?.SetFocused(true, dx, dy);
            if (scroll) EnsureRowVisible(r);
            _pendingBanner = t;
            _bannerDelay.Stop();
            _bannerDelay.Start();
            BuildHints();
            if (sound) { SoundService.Play(UiSound.Move); GamepadService.Pulse(); }
        }

        private void EnsureRowVisible(int r)
        {
            if (r < 0 || r >= _rowElements.Count) return;
            UpdateLayout();
            var rowEl = _rowElements[r];
            double viewport = _content.ActualHeight;
            if (viewport <= 0) return;
            var top = rowEl.TranslatePoint(new Point(0, 0), _shelf).Y;
            if (_rowHeaders.TryGetValue(r, out var hdr)) top = hdr.TranslatePoint(new Point(0, 0), _shelf).Y;
            var bottom = rowEl.TranslatePoint(new Point(0, rowEl.ActualHeight), _shelf).Y;
            double target = _shelfOffset;
            double pad = 50;
            if (r == 0) target = 0;
            else if (top - pad < _shelfOffset) target = top - pad;
            else if (bottom + pad > _shelfOffset + viewport) target = bottom + pad - viewport;
            target = Math.Max(0, target);
            if (Math.Abs(target - _shelfOffset) < 0.5) return;
            _shelfOffset = target;
            Theme.AnimateTo(_shelfShift, TranslateTransform.YProperty, -target, 320);
        }

        private void MoveFocus(int dx, int dy)
        {
            if (_rows.Count == 0) return;
            if (_r < 0) { SetFocus(0, 0, 0, 0, true); return; }
            if (dy != 0)
            {
                int nr = _r + dy;
                if (nr < 0 || nr >= _rows.Count) return;
                // Сохраняем столбец (по позиции), как на Apple TV
                SetFocus(nr, Math.Min(_c, _rows[nr].Count - 1), 0, dy, true);
            }
            else if (dx != 0)
            {
                int nc = _c + dx;
                if (nc < 0 || nc >= _rows[_r].Count) return;
                SetFocus(_r, nc, dx, 0, true);
            }
        }

        private void JumpSection(int dir)
        {
            if (_r < 0) return;
            var headerRows = _rowHeaders.Keys.OrderBy(k => k).ToList();
            int cur = headerRows.LastOrDefault(k => k <= _r);
            int idx = headerRows.IndexOf(cur) + dir;
            if (dir < 0 && cur < _r) idx = headerRows.IndexOf(cur);
            if (idx < 0 || idx >= headerRows.Count) return;
            SetFocus(headerRows[idx], 0, 0, dir, true);
        }

        public override bool Handle(Nav n)
        {
            if (_moving != null) return HandleMove(n);
            switch (n)
            {
                case Nav.Up: MoveFocus(0, -1); return true;
                case Nav.Down: MoveFocus(0, 1); return true;
                case Nav.Left: MoveFocus(-1, 0); return true;
                case Nav.Right: MoveFocus(1, 0); return true;
                case Nav.Accept: if (Focused != null) Activate(Focused); return true;
                case Nav.LongAccept:
                case Nav.Context:
                    if (Focused?.Item != null) Dialogs.TileActions(Focused.Item, Focused.Section);
                    else if (n == Nav.LongAccept && Focused != null) Activate(Focused);
                    return true;
                case Nav.Add: Dialogs.AddMenu(); return true;
                case Nav.Menu: LauncherWindow.Instance.OpenSettings(); return true;
                case Nav.View: LauncherWindow.Instance.OpenControlCenter(); return true;
                case Nav.PrevTab: case Nav.PageUp: JumpSection(-1); return true;
                case Nav.NextTab: case Nav.PageDown: JumpSection(1); return true;
                case Nav.Back:
                    if (_r > 0) { SetFocus(0, 0, 0, -1, true); }
                    return true;
            }
            return false;
        }

        private void Activate(TileView t)
        {
            if (t.Item == null)
            {
                SoundService.Play(UiSound.Select);
                if (t.AddKind == "site") Dialogs.AddSite(); else Dialogs.AddGameMenu();
                return;
            }
            LauncherWindow.Instance.Launch(t.Item);
        }

        // ================= перемещение плиток =================

        public void StartMove(LibraryItem item, string section)
        {
            if (AppSettings.Current.Home.Sort != "manual")
            {
                LauncherWindow.Instance.Toast("Перемещать плитки можно при сортировке «Вручную» (Настройки → Главный экран).", true);
                return;
            }
            string target = item.IsSite ? "sites" : "games";
            var tile = _rows.SelectMany(r => r).FirstOrDefault(t => t.Item?.Id == item.Id && t.Section == target);
            if (tile == null) return;
            FocusTile(tile);
            _moving = tile;
            tile.SetWiggle(true);
            BuildHints();
        }

        private bool HandleMove(Nav n)
        {
            var item = _moving.Item;
            var list = Library.Data.Items.Where(i => i.Kind == item.Kind && !i.Hidden).OrderBy(i => i.Order).ToList();
            int idx = list.IndexOf(item);
            int cols = Math.Clamp(AppSettings.Current.Appearance.TilesPerRow, 3, 8);
            int to = idx;
            switch (n)
            {
                case Nav.Left: to = idx - 1; break;
                case Nav.Right: to = idx + 1; break;
                case Nav.Up: to = idx - cols; break;
                case Nav.Down: to = idx + cols; break;
                case Nav.Accept: case Nav.Back: case Nav.LongAccept: case Nav.Context:
                    EndMove(); return true;
                default: return true;
            }
            if (to < 0 || to >= list.Count) return true;
            list.RemoveAt(idx);
            list.Insert(to, item);
            for (int i = 0; i < list.Count; i++) list[i].Order = i;
            Library.Normalize(item.Kind);
            JsonStore.Save(AppPaths.LibraryFile, Library.Data);
            SoundService.Play(UiSound.Move);
            var section = _moving.Section;
            _moving = null;
            BuildShelf();
            var tile = _rows.SelectMany(r => r).FirstOrDefault(t => t.Item?.Id == item.Id && t.Section == section);
            if (tile != null)
            {
                _r = -1;
                SetFocus(tile.Row, tile.Col, 0, 0, false);
                _moving = tile;
                tile.SetWiggle(true);
            }
            BuildHints();
            return true;
        }

        private void EndMove()
        {
            _moving?.SetWiggle(false);
            _moving = null;
            SoundService.Play(UiSound.Select);
            Library.Save();
            BuildHints();
        }

        // ================= баннер =================

        private void UpdateBanner(TileView t)
        {
            var w = LauncherWindow.Instance;
            if (t == null) return;
            if (t.Item == null)
            {
                SetHero(null);
                _logo.Source = null; _logo.Visibility = Visibility.Collapsed;
                _title.Visibility = Visibility.Visible;
                _title.Text = t.AddKind == "site" ? "Добавить сайт" : "Добавить игру";
                _meta.Text = t.AddKind == "site" ? "Ярлык на любой сайт, например Twitch или кинотеатр" : "Выберите exe или ярлык, либо импортируйте игры из Steam";
                w.SetBackdrop(null, null);
                return;
            }
            var item = t.Item;
            var heroPath = ArtService.Exists(item.Hero) ? item.Hero : (ArtService.Exists(item.Cover) ? item.Cover : null);
            SetHero(heroPath);
            w.SetBackdrop(heroPath, item);
            _title.Text = item.Name;
            if (ArtService.Exists(item.Logo))
            {
                ImageCache.LoadAsync(item.Logo, 900).ContinueWith(task => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (Focused?.Item?.Id != item.Id) return;
                    _logo.Source = task.Result;
                    bool ok = task.Result != null;
                    _logo.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
                    _title.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
                })));
            }
            else { _logo.Source = null; _logo.Visibility = Visibility.Collapsed; _title.Visibility = Visibility.Visible; }
            _meta.Text = Meta(item);
        }

        private static string Meta(LibraryItem i)
        {
            var parts = new List<string>();
            if (i.IsSite)
            {
                parts.Add("Сайт");
                try { parts.Add(new Uri(i.Url.Contains("://") ? i.Url : "https://" + i.Url).Host.Replace("www.", "")); } catch { }
            }
            else parts.Add(i.IsSteam ? "Steam" : "Игра");
            if (i.Favorite) parts.Add("★ Избранное");
            if (i.LastPlayed.HasValue) parts.Add("Последний запуск: " + Ago(i.LastPlayed.Value));
            return string.Join("  ·  ", parts);
        }

        private static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalMinutes < 2) return "только что";
            if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} мин назад";
            if (d.TotalDays < 1) return $"{(int)d.TotalHours} ч назад";
            if (d.TotalDays < 2) return "вчера";
            if (d.TotalDays < 30) return $"{(int)d.TotalDays} дн назад";
            return t.ToString("d MMMM yyyy");
        }

        private void SetHero(string path)
        {
            if (path == _heroPath) return;
            _heroPath = path;
            var target = _heroFront ? _heroA : _heroB;
            var other = _heroFront ? _heroB : _heroA;
            if (path == null)
            {
                Theme.AnimateTo(_heroA, OpacityProperty, 0, 300);
                Theme.AnimateTo(_heroB, OpacityProperty, 0, 300);
                return;
            }
            ImageCache.LoadAsync(path, 1920).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_heroPath != path || t.Result == null) return;
                _heroFront = !_heroFront;
                target.Source = t.Result;
                Panel.SetZIndex(target, 1); Panel.SetZIndex(other, 0);
                target.Opacity = 0;
                Theme.AnimateTo(target, OpacityProperty, 1, 380);
                Theme.AnimateTo(other, OpacityProperty, 0, 500);
            })));
        }

        public void ApplyRightStick(double x, double y)
        {
            if (Focused != null && AppSettings.Current.Appearance.Parallax && (Math.Abs(x) > 0.15 || Math.Abs(y) > 0.15))
                Focused.SetParallax(x, -y);
        }
    }
}
