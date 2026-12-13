using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using CouchBratan.Core;
using CouchBratan.Native;
using CouchBratan.Services;

namespace CouchBratan.UI
{
    public class LauncherWindow : Window
    {
        public static LauncherWindow Instance { get; private set; }

        public double StageWidth { get; private set; } = 1920;
        public double StageHeight { get; private set; } = 1080;
        public HomeView Home { get; private set; }
        public bool ConsoleView { get; private set; }
        public bool LastInputWasKeyboard { get; private set; }
        public bool LastInputWasGamepad { get; private set; }

        private readonly Grid _stage = new Grid { Focusable = true, FocusVisualStyle = null };
        private readonly Viewbox _viewbox = new Viewbox { Stretch = Stretch.Fill };
        private readonly Image _bgA = new Image { Stretch = Stretch.UniformToFill };
        private readonly Image _bgB = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        private readonly Grid _bgHost = new Grid { ClipToBounds = true };
        private readonly Rectangle _bgSolid = new Rectangle();
        private readonly Rectangle _bgDim = new Rectangle { Fill = Brushes.Black };
        private bool _bgFront;
        private string _bgPath;
        private readonly Grid _layerHost = new Grid();
        private readonly List<Layer> _layers = new List<Layer>();
        private readonly Border _toast;
        private readonly TextBlock _toastText;
        private readonly DispatcherTimer _toastTimer;
        private readonly DispatcherTimer _tick;
        private readonly DispatcherTimer _rebuildDelay;
        private DateTime _lastActivity = DateTime.Now;
        private DateTime _lastMouseMove = DateTime.MinValue;
        private Point _lastMousePos;
        private long _suppressGamepadUntil;
        private LoadingLayer _loading;
        private ScreensaverLayer _saver;
        private bool _idleShutdownShown;
        private bool _siteOpen;
        private DateTime _lastKeepAwake = DateTime.MinValue;
        private bool _hiddenForGame;

        public LauncherWindow()
        {
            Instance = this;
            Title = "Couch Bratan";
            Background = Brushes.Black;
            Width = 1600; Height = 900;
            MinWidth = 960; MinHeight = 540;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            UseLayoutRounding = true;
            Icon = App.WindowIcon;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

            _bgHost.Children.Add(_bgSolid);
            _bgHost.Children.Add(_bgA);
            _bgHost.Children.Add(_bgB);
            _bgHost.Children.Add(_bgDim);
            _stage.Children.Add(_bgHost);

            Home = new HomeView();
            _stage.Children.Add(Home);
            _stage.Children.Add(_layerHost);

            _toastText = Theme.Label("", 24, Brushes.White);
            _toastText.TextWrapping = TextWrapping.Wrap;
            _toastText.TextTrimming = TextTrimming.None;
            _toast = new Border
            {
                Child = _toastText,
                Background = Theme.B("#E62C2C34"),
                CornerRadius = new CornerRadius(22),
                Padding = new Thickness(30, 16, 30, 16),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 30, 0, 0),
                MaxWidth = 1100,
                Opacity = 0,
                IsHitTestVisible = false,
                Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.4 },
                RenderTransform = new TranslateTransform(0, -30),
            };
            _stage.Children.Add(_toast);
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
            _toastTimer.Tick += (_, __) => { _toastTimer.Stop(); HideToast(); };

            _viewbox.Child = _stage;
            Content = _viewbox;

            SizeChanged += (_, __) => UpdateStage();
            PreviewKeyDown += OnKey;
            PreviewMouseMove += OnMouseMove;
            PreviewMouseDown += (_, __) => { MarkActivity(); LastInputWasGamepad = false; ShowMouseCursor(); if (_saver != null) CloseLayer(_saver); };
            Activated += (_, __) =>
            {
                if (_siteOpen) { _siteOpen = false; GameLauncher.CloseSiteBrowser(); }
                FocusWindow();
            };
            Closing += OnClosing;

            GamepadService.Input += OnGamepad;
            GamepadService.Activity += OnGamepadActivity;
            GamepadService.Raw += (b, g) => { if (NavigationAllowed() && _layers.Count == 0) Home.ApplyRightStick(GamepadService.RightX, GamepadService.RightY); };
            GamepadService.ConnectionChanged += c => Dispatcher.BeginInvoke(new Action(() =>
            {
                Home.UpdateStatus();
                if (IsVisible) Toast(c ? "Геймпад подключён" : "Геймпад отключён", !c);
            }));
            GamepadService.NavigationEnabled = NavigationAllowed;

            _rebuildDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _rebuildDelay.Tick += (_, __) => { _rebuildDelay.Stop(); RebuildHomeNow(); };
            Library.Changed += () => Dispatcher.BeginInvoke(new Action(RebuildHome));
            ArtService.ArtUpdated += _ => RebuildHome();

            GameLauncher.Detected += OnGameDetected;
            GameLauncher.Finished += OnGameFinished;
            GameLauncher.Failed += msg => Dispatcher.BeginInvoke(new Action(() => { CloseLoading(); Toast(msg, true); }));

            _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _tick.Tick += (_, __) => OnTick();
            _tick.Start();

            ApplyBackgroundSettings();
        }

        // ================= сцена =================

        private void UpdateStage()
        {
            double w = ActualWidth, h = ActualHeight;
            if (Content is FrameworkElement fe && fe.ActualWidth > 0) { w = fe.ActualWidth; h = fe.ActualHeight; }
            if (w <= 0 || h <= 0) return;
            double scale = Math.Clamp(AppSettings.Current.Appearance.UiScale, 50, 200) / 100.0;
            double sw = Math.Round(1920 / scale);
            double sh = Math.Round(sw * h / w);
            bool changed = Math.Abs(sw - StageWidth) > 1 || Math.Abs(sh - StageHeight) > 1;
            StageWidth = sw; StageHeight = sh;
            _stage.Width = sw; _stage.Height = sh;
            if (changed) RebuildHome();
        }

        public void RebuildHome()
        {
            _rebuildDelay.Stop();
            _rebuildDelay.Start();
        }

        private void RebuildHomeNow()
        {
            Home.Build();
        }

        /// <summary>Применить изменения настроек оформления.</summary>
        public void ApplyAppearance()
        {
            Theme.Apply();
            UpdateStage();
            ApplyBackgroundSettings();
            RebuildHome();
        }

        private void ApplyBackgroundSettings()
        {
            var a = AppSettings.Current.Appearance;
            _bgSolid.Fill = Theme.Bg;
            _bgDim.Opacity = Math.Clamp(a.Dim, 0, 90) / 100.0;
            double blur = a.Background == "blur" ? Math.Clamp(a.Blur, 0, 100) * 0.9 : 0;
            foreach (var img in new[] { _bgA, _bgB })
            {
                img.Effect = blur > 0 ? new BlurEffect { Radius = blur, RenderingBias = RenderingBias.Performance, KernelType = KernelType.Gaussian } : null;
                img.RenderTransformOrigin = new Point(0.5, 0.5);
                img.RenderTransform = new ScaleTransform(blur > 0 ? 1.1 : 1, blur > 0 ? 1.1 : 1);
            }
            if (a.Background == "image") SetBackdropImage(a.BackgroundImagePath);
            else if (a.Background == "solid") SetBackdropImage(null);
        }

        public void SetBackdrop(string path, LibraryItem item)
        {
            var mode = AppSettings.Current.Appearance.Background;
            if (mode == "solid" || mode == "image") return;
            SetBackdropImage(path);
        }

        private void SetBackdropImage(string path)
        {
            if (path == _bgPath) return;
            _bgPath = path;
            if (string.IsNullOrEmpty(path))
            {
                Theme.AnimateTo(_bgA, OpacityProperty, 0, 400);
                Theme.AnimateTo(_bgB, OpacityProperty, 0, 400);
                return;
            }
            var target = _bgFront ? _bgA : _bgB;
            var other = _bgFront ? _bgB : _bgA;
            ImageCache.LoadAsync(path, 1280).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_bgPath != path || t.Result == null) return;
                _bgFront = !_bgFront;
                target.Source = t.Result;
                Panel.SetZIndex(target, 2); Panel.SetZIndex(other, 1); Panel.SetZIndex(_bgDim, 3);
                target.Opacity = 0;
                Theme.AnimateTo(target, OpacityProperty, 1, 500);
                Theme.AnimateTo(other, OpacityProperty, 0, 700);
            })));
        }

        // ================= слои =================

        public void ShowLayer(Layer layer)
        {
            if (layer == null) return;
            _layers.Add(layer);
            _layerHost.Children.Add(layer);
            layer.OnShown();
        }

        public void CloseLayer(Layer layer)
        {
            if (!_layers.Remove(layer)) return;
            _layerHost.Children.Remove(layer);
            if (layer == _saver) _saver = null;
            if (layer == _loading) _loading = null;
            layer.RaiseClosed();
            FocusWindow();
        }

        public void CloseAllLayers()
        {
            foreach (var l in _layers.ToList()) CloseLayer(l);
        }

        public Layer TopLayer => _layers.Count > 0 ? _layers[_layers.Count - 1] : Home;

        public void ShowPicker(string title, IList<Opt> options, int selected, Action<object> pick, Func<Opt, Brush> swatch = null)
            => ShowLayer(new PickerLayer(title, options, selected, pick, swatch));

        public void Confirm(string title, string message, string yes, Action onYes, bool danger = false)
            => ShowLayer(new ConfirmLayer(title, message, yes, onYes, danger: danger));

        public void OpenSettings(string section = null)
        {
            if (_layers.OfType<SettingsLayer>().Any()) return;
            SoundService.Play(UiSound.Select);
            ShowLayer(new SettingsLayer(section));
        }

        public void OpenControlCenter()
        {
            if (_layers.OfType<ControlCenterLayer>().Any()) return;
            SoundService.Play(UiSound.Select);
            ShowLayer(new ControlCenterLayer());
        }

        // ================= уведомления =================

        public void Toast(string text, bool error = false)
        {
            Log.Info("Сообщение: " + text);
            if (!IsVisible || WindowState == WindowState.Minimized)
            {
                App.TrayBalloon(text, error);
                return;
            }
            if (error) SoundService.Play(UiSound.Error);
            _toastText.Text = text;
            _toast.Background = error ? Theme.B("#E6B3261E") : Theme.B("#E62C2C34");
            Theme.AnimateTo(_toast, OpacityProperty, 1, 200);
            Theme.AnimateTo((TranslateTransform)_toast.RenderTransform, TranslateTransform.YProperty, 0, 260);
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private void HideToast()
        {
            Theme.AnimateTo(_toast, OpacityProperty, 0, 250);
            Theme.AnimateTo((TranslateTransform)_toast.RenderTransform, TranslateTransform.YProperty, -30, 250);
        }

        // ================= ввод =================

        public bool MouseRecentlyMoved => (DateTime.Now - _lastMouseMove).TotalMilliseconds < 200;

        public void SuppressGamepadFor(int ms) => _suppressGamepadUntil = Environment.TickCount64 + ms;

        public void FocusWindow()
        {
            if (Keyboard.FocusedElement is TextBox) return;
            _stage.Focus();
            Keyboard.Focus(_stage);
        }

        private bool NavigationAllowed()
        {
            if (!IsVisible || WindowState == WindowState.Minimized || _hiddenForGame) return false;
            if (IsActive) return true;
            // Активно окно проводника/рабочего стола — значит, на экране фактически лаунчер
            var fg = Win32.GetForegroundWindow();
            Win32.GetWindowThreadProcessId(fg, out var pid);
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById((int)pid);
                return p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase) && ConsoleView;
            }
            catch { return false; }
        }

        private void OnGamepad(Nav n)
        {
            if (Environment.TickCount64 < _suppressGamepadUntil) return;
            if (TopLayer.CapturingInput) return;
            LastInputWasKeyboard = false;
            LastInputWasGamepad = true;
            if (!IsActive && ConsoleView) Win32.ForceForeground(new WindowInteropHelper(this).Handle);
            Dispatch(n);
        }

        private void OnGamepadActivity()
        {
            MarkActivity();
            HideMouseCursor();
        }

        private void Dispatch(Nav n)
        {
            MarkActivity();
            if (_saver != null) { CloseLayer(_saver); return; }
            var top = TopLayer;
            try
            {
                if (!top.Handle(n) && (n == Nav.Left || n == Nav.Right || n == Nav.Up || n == Nav.Down))
                {
                    // упёрлись в край — лёгкий отклик без звука
                }
            }
            catch (Exception ex)
            {
                Log.Error("Обработка действия " + n, ex);
                Toast("Ошибка: " + ex.Message, true);
            }
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            MarkActivity();
            LastInputWasKeyboard = true;
            LastInputWasGamepad = false;
            HideMouseCursor();
            if (_saver != null) { CloseLayer(_saver); e.Handled = true; return; }
            if (TopLayer.PreviewKey(e)) { e.Handled = true; return; }
            if (Keyboard.FocusedElement is TextBox) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt) return;
            Nav? n = key switch
            {
                Key.Up => Nav.Up,
                Key.Down => Nav.Down,
                Key.Left => Nav.Left,
                Key.Right => Nav.Right,
                Key.Enter or Key.Space => Nav.Accept,
                Key.Escape or Key.Back or Key.BrowserBack => Nav.Back,
                Key.E or Key.Apps => Nav.Context,
                Key.N or Key.Insert => Nav.Add,
                Key.F2 or Key.S => Nav.Menu,
                Key.F3 or Key.Tab => Nav.View,
                Key.PageUp => Nav.PageUp,
                Key.PageDown => Nav.PageDown,
                Key.Q => Nav.PrevTab,
                Key.W => Nav.NextTab,
                _ => null,
            };
            if (key == Key.Delete && TopLayer == Home && Home.Focused?.Item != null) { Dialogs.ConfirmDelete(Home.Focused.Item); e.Handled = true; return; }
            if (n.HasValue)
            {
                Dispatch(n.Value);
                e.Handled = true;
            }
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            var p = PointToScreen(e.GetPosition(this));
            if ((p - _lastMousePos).Length < 2) return;
            _lastMousePos = p;
            _lastMouseMove = DateTime.Now;
            MarkActivity();
            ShowMouseCursor();
            if (_saver != null) CloseLayer(_saver);
        }

        private void MarkActivity()
        {
            _lastActivity = DateTime.Now;
            _idleShutdownShown = false;
        }

        public void ShowMouseCursor()
        {
            _lastMouseMove = DateTime.Now;
            if (Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;
        }

        private void HideMouseCursor()
        {
            if (AppSettings.Current.Appearance.CursorHideSec > 0 && ConsoleView && IsActive) Mouse.OverrideCursor = Cursors.None;
        }

        // ================= таймер =================

        private void OnTick()
        {
            if (!IsVisible) return;
            Home.UpdateStatus();
            var a = AppSettings.Current.Appearance;
            var p = AppSettings.Current.Power;
            if (a.CursorHideSec > 0 && IsActive && (DateTime.Now - _lastMouseMove).TotalSeconds > a.CursorHideSec && Mouse.OverrideCursor == null)
                Mouse.OverrideCursor = Cursors.None;

            double idleMin = (DateTime.Now - _lastActivity).TotalMinutes;
            bool free = !GameLauncher.GameRunning && _loading == null && (IsActive || NavigationAllowed());
            if (free && _saver == null && p.Screensaver != "off" && idleMin >= Math.Max(1, p.ScreensaverMin) && ConsoleView)
            {
                _saver = new ScreensaverLayer(p.Screensaver == "slideshow");
                ShowLayer(_saver);
            }
            if (free && ConsoleView && p.IdleShutdownMin > 0 && idleMin >= p.IdleShutdownMin && !_idleShutdownShown)
            {
                _idleShutdownShown = true;
                if (_saver != null) CloseLayer(_saver);
                ShowLayer(new IdleShutdownLayer());
            }
            if (GameLauncher.GameRunning && AppSettings.Current.Launch.KeepAwake && (DateTime.Now - _lastKeepAwake).TotalSeconds > 30)
            {
                _lastKeepAwake = DateTime.Now;
                PowerService.KeepAwakePing(true);
            }
        }

        // ================= режимы окна =================

        public void ShowConsole(string gdiName)
        {
            ConsoleView = true;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            if (!IsVisible) Show();
            WindowState = WindowState.Normal;
            PlaceOnScreen(gdiName);
            Dispatcher.BeginInvoke(new Action(() => PlaceOnScreen(gdiName)), DispatcherPriority.Background);
            Activate();
            Win32.ForceForeground(new WindowInteropHelper(this).Handle);
            FocusWindow();
            MarkActivity();
            HideMouseCursor();
            if (AppSettings.Current.Library.SteamScan != "off") Dispatcher.BeginInvoke(new Action(CheckNewSteamGames), DispatcherPriority.ApplicationIdle);
        }

        private void PlaceOnScreen(string gdiName)
        {
            var b = DisplayManager.Bounds(gdiName) ?? DisplayManager.PrimaryBounds();
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            Win32.SetWindowPos(hwnd, Win32.HWND_TOP, b.X, b.Y, b.Width, b.Height, Win32.SWP_SHOWWINDOW | Win32.SWP_FRAMECHANGED);
        }

        public void ShowWindowed()
        {
            if (ConsoleView) { BringBack(); return; }
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = true;
            if (!IsVisible)
            {
                var wa = SystemParameters.WorkArea;
                Width = Math.Min(1600, wa.Width * 0.85);
                Height = Width * 9 / 16 + 30;
                Left = wa.Left + (wa.Width - Width) / 2;
                Top = wa.Top + (wa.Height - Height) / 2;
                Show();
            }
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            ShowMouseCursor();
            FocusWindow();
            if (AppSettings.Current.Library.SteamScan != "off") Dispatcher.BeginInvoke(new Action(CheckNewSteamGames), DispatcherPriority.ApplicationIdle);
        }

        public void LeaveConsole()
        {
            ConsoleView = false;
            _hiddenForGame = false;
            CloseAllLayers();
            Mouse.OverrideCursor = null;
            Hide();
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (App.Exiting) return;
            e.Cancel = true;
            if (ConsoleView) return;
            Hide();
        }

        private void BringBack()
        {
            _hiddenForGame = false;
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (ConsoleView) PlaceOnScreen(ConsoleMode.TvGdiName);
            Activate();
            Win32.ForceForeground(new WindowInteropHelper(this).Handle);
            FocusWindow();
            MarkActivity();
        }

        // ================= запуск =================

        public void Launch(LibraryItem item)
        {
            SoundService.Play(UiSound.Select);
            if (item.IsSite)
            {
                _siteOpen = true;
                GameLauncher.OpenSite(item);
                return;
            }
            if ((GameLauncher.GameRunning && GameLauncher.Current?.Id == item.Id) || GameLauncher.IsRunningNow(item))
            {
                // Игра уже идёт (из лаунчера или нет) — не запускаем второй раз, а переключаемся на неё
                if (GameLauncher.FocusRunning(item))
                {
                    ApplyLauncherOnGame();
                    Toast($"«{item.Name}» уже запущена — переключаюсь на неё");
                }
                else Toast($"«{item.Name}» уже запущена, но её окно не найдено");
                return;
            }
            if (AppSettings.Current.Launch.LoadingScreen)
            {
                _loading = new LoadingLayer(item);
                ShowLayer(_loading);
            }
            Dispatcher.BeginInvoke(new Action(() =>
            {
                bool ok = GameLauncher.Launch(item);
                if (!ok) { CloseLoading(); return; }
                if (!AppSettings.Current.Launch.LoadingScreen) ApplyLauncherOnGame();
            }), DispatcherPriority.Background);
        }

        private void ApplyLauncherOnGame()
        {
            switch (AppSettings.Current.Launch.LauncherOnGame)
            {
                case "hide": _hiddenForGame = true; Hide(); break;
                case "minimize": _hiddenForGame = true; WindowState = WindowState.Minimized; break;
            }
            Mouse.OverrideCursor = null;
        }

        private void OnGameDetected(LibraryItem item)
        {
            CloseLoading();
            ApplyLauncherOnGame();
        }

        private void OnGameFinished(LibraryItem item, bool ran)
        {
            CloseLoading();
            if (!ran)
            {
                BringBack();
                Toast($"Не дождался запуска «{item.Name}». Если игра всё же открылась, укажите её процесс: меню плитки → Изменить.", true);
                return;
            }
            if (AppSettings.Current.Launch.ReturnAfterGame) BringBack();
            else _hiddenForGame = false;
            RebuildHome();
        }

        private void CloseLoading()
        {
            if (_loading != null) CloseLayer(_loading);
            _loading = null;
        }

        public void CancelLoading()
        {
            CloseLoading();
            BringBack();
            Toast("Ожидание отменено. Игра может продолжить запуск в фоне.");
        }

        // ================= питание =================

        public void PowerAction(string kind, bool confirm = true)
        {
            var p = AppSettings.Current.Power;
            string title = kind switch { "sleep" => "Перевести в сон?", "restart" => "Перезагрузить компьютер?", "shutdown" => "Выключить компьютер?", "hibernate" => "Гибернация?", _ => "" };
            if (confirm && p.ConfirmPower && kind != "exitmode")
            {
                Confirm(title, kind == "sleep" || kind == "hibernate" ? "Консольный режим сохранится." : "Перед выключением экраны вернутся в обычный режим.",
                    kind switch { "sleep" => "Сон", "restart" => "Перезагрузить", "shutdown" => "Выключить", _ => "Да" },
                    () => PowerAction(kind, false), kind == "shutdown" || kind == "restart");
                return;
            }
            Log.Info("Питание: " + kind);
            switch (kind)
            {
                case "sleep": PowerService.Sleep(); break;
                case "hibernate": PowerService.Hibernate(); break;
                case "exitmode": _ = ConsoleMode.ExitAsync(); break;
                case "restart":
                case "shutdown":
                    _ = Task.Run(async () =>
                    {
                        if (ConsoleMode.Active) await ConsoleMode.ExitAsync();
                        if (kind == "restart") PowerService.Restart(); else PowerService.Shutdown();
                    });
                    break;
            }
        }

        // ================= снимки для проверки (режим разработчика) =================

        public async Task RenderSnapshotsAsync(string dir, int width, int height)
        {
            System.IO.Directory.CreateDirectory(dir);
            StageWidth = 1920; StageHeight = Math.Round(1920.0 * height / width);
            _stage.Width = StageWidth; _stage.Height = StageHeight;
            async Task Layout(int waitMs)
            {
                for (int i = 0; i < waitMs / 100; i++)
                {
                    _viewbox.Measure(new Size(width, height));
                    _viewbox.Arrange(new Rect(0, 0, width, height));
                    _viewbox.UpdateLayout();
                    await Task.Delay(100);
                }
            }
            async Task Shot(string name, int waitMs = 1500)
            {
                await Layout(waitMs);
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(_viewbox);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using var fs = System.IO.File.Create(System.IO.Path.Combine(dir, name + ".png"));
                enc.Save(fs);
            }
            Home.Build();
            await Layout(400);
            await Shot("01-home", 2500);
            Dispatch(Nav.Down); Dispatch(Nav.Right);
            await Shot("02-home-moved", 2000);
            Dispatch(Nav.Down); Dispatch(Nav.Down);
            await Shot("02b-home-scrolled", 2000);
            Dispatch(Nav.Up); Dispatch(Nav.Up);
            OpenSettings();
            await Shot("03-settings-sections");
            Dispatch(Nav.Accept);
            await Shot("04-settings-display");
            for (int i = 0; i < 20; i++) Dispatch(Nav.Down);
            await Shot("04b-settings-display-bottom");
            for (int i = 0; i < 20; i++) Dispatch(Nav.Up);
            // Меняем «Монитор в консольном режиме» и уходим в другой раздел — должен появиться вопрос
            var before = AppSettings.Current.Display.MonitorBehavior;
            Dispatch(Nav.Down); Dispatch(Nav.Down); Dispatch(Nav.Right);
            var changed = AppSettings.Current.Display.MonitorBehavior;
            Dispatch(Nav.NextTab);
            await Shot("04c-save-prompt");
            Dispatch(Nav.Down); Dispatch(Nav.Accept); // «Не сохранять»
            Log.Info($"SNAP save-prompt: было {before}, стало {changed}, после «Не сохранять» {AppSettings.Current.Display.MonitorBehavior}, top={TopLayer.GetType().Name}");
            Dispatch(Nav.NextTab);
            await Shot("05-settings-control");
            Dispatch(Nav.NextTab);
            await Shot("06-settings-appearance");
            CloseAllLayers();
            OpenControlCenter();
            await Shot("07-control-center");
            CloseAllLayers();
            if (Home.Focused?.Item != null)
            {
                Dialogs.TileActions(Home.Focused.Item, Home.Focused.Section);
                await Shot("08-tile-actions");
                CloseAllLayers();
                Dialogs.EditItem(Home.Focused.Item);
                await Shot("09-edit");
                CloseAllLayers();
            }
            Dialogs.SteamImport(SteamLibrary.InstalledGames(), false);
            await Shot("09b-steam-import");
            for (int i = 0; i < 6; i++) Dispatch(Nav.Down);
            await Shot("09c-steam-import-scrolled");
            CloseAllLayers();
            ShowLayer(new GamepadTestLayer());
            await Shot("10-gamepad-test");
            CloseAllLayers();
            var games = Library.Games.ToList();
            if (games.Count > 0)
            {
                ShowLayer(new LoadingLayer(games[0]));
                await Shot("11-loading", 2000);
                CloseAllLayers();
            }
            ShowLayer(new ScreensaverLayer(true));
            await Shot("12-screensaver", 2500);
            CloseAllLayers();
        }

        // ================= Steam =================

        private bool _steamChecked;

        private void CheckNewSteamGames()
        {
            if (_steamChecked) return;
            _steamChecked = true;
            Task.Run(SteamLibrary.NewGames).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                var games = t.Result;
                if (games == null || games.Count == 0) return;
                if (AppSettings.Current.Library.SteamScan == "auto")
                {
                    var added = new List<LibraryItem>();
                    foreach (var g in games)
                    {
                        Library.Data.SeenSteamApps.Add(g.AppId);
                        var item = SteamLibrary.ToItem(g);
                        Library.Add(item);
                        added.Add(item);
                    }
                    Library.Save();
                    Toast($"Добавлены новые игры Steam: {added.Count}");
                    if (AppSettings.Current.Library.AutoArt) Dialogs.FetchAll(added);
                }
                else Dialogs.SteamImport(games, true);
            })));
        }
    }
}
