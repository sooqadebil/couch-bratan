using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    public abstract class Layer : Grid
    {
        public virtual bool Handle(Nav n) => false;
        public virtual bool PreviewKey(KeyEventArgs e) => false;
        /// <summary>Слой сам читает геймпад (запись комбинации и т.п.) — навигацию не передавать.</summary>
        public virtual bool CapturingInput => false;
        public virtual void OnShown() { }
        public virtual void OnClosed() { }
        public event Action Closed;
        internal void RaiseClosed() { OnClosed(); Closed?.Invoke(); }
        public void Close() => LauncherWindow.Instance.CloseLayer(this);
    }

    public enum Placement { Center, Right }

    /// <summary>Панель с заголовком и списком строк: меню, диалоги, центр управления.</summary>
    public class DialogLayer : Layer
    {
        public readonly FormPanel Form = new FormPanel();
        protected readonly Border Card;
        protected readonly TextBlock TitleBlock;
        protected readonly TextBlock SubtitleBlock;
        protected readonly TextBlock DescBlock;
        private readonly Placement _placement;
        public Action OnBack;

        public DialogLayer(string title, string subtitle = null, double width = 760, Placement placement = Placement.Center)
        {
            _placement = placement;
            var shade = new Rectangle { Fill = Theme.Overlay };
            shade.MouseLeftButtonUp += (_, __) => Back();
            Children.Add(shade);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TitleBlock = Theme.Label(title, 38, Theme.Text, FontWeights.SemiBold);
            TitleBlock.Margin = new Thickness(26, 0, 26, 6);
            TitleBlock.TextWrapping = TextWrapping.Wrap;
            grid.Children.Add(TitleBlock);

            SubtitleBlock = Theme.Label(subtitle ?? "", 22, Theme.SubText);
            SubtitleBlock.Margin = new Thickness(26, 0, 26, 14);
            SubtitleBlock.TextWrapping = TextWrapping.Wrap;
            SubtitleBlock.TextTrimming = TextTrimming.None;
            SubtitleBlock.Visibility = string.IsNullOrEmpty(subtitle) ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetRow(SubtitleBlock, 1);
            grid.Children.Add(SubtitleBlock);

            Grid.SetRow(Form, 2);
            grid.Children.Add(Form);

            DescBlock = Theme.Label("", 19, Theme.SubText);
            DescBlock.TextWrapping = TextWrapping.Wrap;
            DescBlock.TextTrimming = TextTrimming.None;
            DescBlock.Margin = new Thickness(26, 14, 26, 0);
            DescBlock.MinHeight = 0;
            Grid.SetRow(DescBlock, 3);
            grid.Children.Add(DescBlock);
            Form.FocusChanged += r => UpdateDescription(r);

            Card = new Border
            {
                Background = Theme.Panel,
                CornerRadius = new CornerRadius(30),
                Padding = new Thickness(22, 34, 22, 26),
                Width = width,
                Child = grid,
                Effect = new DropShadowEffect { BlurRadius = 60, ShadowDepth = 10, Opacity = 0.45, Color = Colors.Black },
                RenderTransformOrigin = new Point(0.5, 0.5),
            };
            Card.MouseLeftButtonUp += (_, e) => e.Handled = true;
            if (placement == Placement.Right)
            {
                Card.HorizontalAlignment = HorizontalAlignment.Right;
                Card.VerticalAlignment = VerticalAlignment.Stretch;
                Card.Margin = new Thickness(0, 32, 32, 32);
                Card.RenderTransform = new TranslateTransform(60, 0);
            }
            else
            {
                Card.HorizontalAlignment = HorizontalAlignment.Center;
                Card.VerticalAlignment = VerticalAlignment.Center;
                Card.MaxHeight = 940;
                Card.RenderTransform = new ScaleTransform(0.94, 0.94);
            }
            Card.Opacity = 0;
            Children.Add(Card);
        }

        protected void UpdateDescription(FormRow r)
        {
            DescBlock.Text = r?.Description ?? "";
            DescBlock.Visibility = string.IsNullOrEmpty(DescBlock.Text) ? Visibility.Collapsed : Visibility.Visible;
        }

        public override void OnShown()
        {
            Theme.AnimateTo(Card, OpacityProperty, 1, 180);
            if (Card.RenderTransform is ScaleTransform st)
            {
                Theme.AnimateTo(st, ScaleTransform.ScaleXProperty, 1, 260, new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut });
                Theme.AnimateTo(st, ScaleTransform.ScaleYProperty, 1, 260, new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut });
            }
            else if (Card.RenderTransform is TranslateTransform tt) Theme.AnimateTo(tt, TranslateTransform.XProperty, 0, 240);
            UpdateDescription(Form.Current);
        }

        protected virtual void Back()
        {
            if (Form.Editing != null || Form.Capturing != null) return;
            SoundService.Play(UiSound.Back);
            if (OnBack != null) OnBack(); else Close();
        }

        public override bool Handle(Nav n)
        {
            if (Form.Editing == null && Form.Capturing == null && n == Nav.Back) { Back(); return true; }
            return Form.Handle(n);
        }

        public override bool PreviewKey(KeyEventArgs e) => Form.PreviewKey(e);
        public override bool CapturingInput => Form.Capturing is ComboRow;
    }

    public class PickerLayer : DialogLayer
    {
        public PickerLayer(string title, IList<Opt> options, int selected, Action<object> pick, Func<Opt, Brush> swatch = null)
            : base(title, null, 720)
        {
            var rows = new List<FormRow>();
            for (int i = 0; i < options.Count; i++)
            {
                var o = options[i];
                rows.Add(new ButtonRow(o.Text, () => { Close(); pick(o.Value); }, icon: i == selected ? "" : ""));
            }
            Form.RowHeight = 58;
            Form.MaxHeight = 760;
            Form.SetRows(rows, Math.Max(0, selected));
        }
    }

    public class ConfirmLayer : DialogLayer
    {
        public ConfirmLayer(string title, string message, string yes, Action onYes, string no = "Отмена", bool danger = false)
            : base(title, message, 700)
        {
            var yesRow = new ButtonRow(yes, () => { Close(); onYes(); }) { Danger = danger };
            Form.SetRows(new FormRow[] { yesRow, new ButtonRow(no, Close) }, danger ? 1 : 0);
        }
    }

    /// <summary>Экран загрузки игры.</summary>
    public class LoadingLayer : Layer
    {
        public LibraryItem Item;
        private readonly Ellipse _spin;

        public LoadingLayer(LibraryItem item)
        {
            Item = item;
            Background = Brushes.Black;
            var hero = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
            Children.Add(hero);
            var path = ArtService.Exists(item.Hero) ? item.Hero : item.Cover;
            ImageCache.LoadAsync(path, 1920).ContinueWith(t =>
            {
                if (t.Result == null) return;
                Dispatcher.BeginInvoke(new Action(() => { hero.Source = t.Result; Theme.AnimateTo(hero, OpacityProperty, 0.55, 600); }));
            });
            Children.Add(new Rectangle
            {
                Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(230, 0, 0, 0), 90)
            });
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(110, 0, 0, 110) };
            if (ArtService.Exists(item.Logo))
            {
                var logo = new Image { MaxHeight = 200, MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform };
                ImageCache.LoadAsync(item.Logo, 1000).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => logo.Source = t.Result)));
                sp.Children.Add(logo);
            }
            else sp.Children.Add(Theme.Label(item.Name, 72, Brushes.White, FontWeights.Bold));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 30, 0, 0) };
            _spin = new Ellipse
            {
                Width = 34, Height = 34, StrokeThickness = 4,
                Stroke = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0),
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(),
            };
            row.Children.Add(_spin);
            var t1 = Theme.Label("Запуск…", 30, Brushes.White);
            t1.Margin = new Thickness(18, 0, 0, 0);
            t1.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(t1);
            sp.Children.Add(row);
            var hint = Theme.Label("B — вернуться в лаунчер, игра продолжит запускаться", 20, Theme.B("#99FFFFFF"));
            hint.Margin = new Thickness(0, 16, 0, 0);
            sp.Children.Add(hint);
            Children.Add(sp);
        }

        public override void OnShown()
        {
            var rot = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever };
            ((RotateTransform)_spin.RenderTransform).BeginAnimation(RotateTransform.AngleProperty, rot);
        }

        public override bool Handle(Nav n)
        {
            if (n == Nav.Back)
            {
                SoundService.Play(UiSound.Back);
                LauncherWindow.Instance.CancelLoading();
            }
            return true;
        }
    }

    /// <summary>Заставка при простое.</summary>
    public class ScreensaverLayer : Layer
    {
        private readonly Image _a = new Image { Stretch = Stretch.UniformToFill };
        private readonly Image _b = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        private readonly List<string> _images;
        private readonly DispatcherTimer _timer;
        private readonly TextBlock _clock;
        private int _idx;
        private bool _front;

        public ScreensaverLayer(bool slideshow)
        {
            Background = Brushes.Black;
            _images = slideshow
                ? Library.Data.Items.Select(i => ArtService.Exists(i.Hero) ? i.Hero : i.Cover).Where(ArtService.Exists).Distinct().OrderBy(_ => Guid.NewGuid()).ToList()
                : new List<string>();
            foreach (var img in new[] { _a, _b })
            {
                img.RenderTransformOrigin = new Point(0.5, 0.5);
                img.RenderTransform = new ScaleTransform(1, 1);
                Children.Add(img);
            }
            Children.Add(new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(170, 0, 0, 0), 90) });
            _clock = Theme.Label("", 96, Brushes.White, FontWeights.Light);
            _clock.HorizontalAlignment = HorizontalAlignment.Right;
            _clock.VerticalAlignment = VerticalAlignment.Bottom;
            _clock.Margin = new Thickness(0, 0, 90, 70);
            _clock.Opacity = slideshow ? 0.9 : 0.35;
            Children.Add(_clock);
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            _timer.Tick += (_, __) => Next();
            Opacity = 0;
            Cursor = Cursors.None;
        }

        public override void OnShown()
        {
            Theme.AnimateTo(this, OpacityProperty, 1, 900);
            UpdateClock();
            Next();
            _timer.Start();
        }

        private void UpdateClock() => _clock.Text = DateTime.Now.ToString(AppSettings.Current.Home.Clock24 ? "HH:mm" : "h:mm tt");

        private void Next()
        {
            UpdateClock();
            if (_images.Count == 0) return;
            var path = _images[_idx++ % _images.Count];
            var target = _front ? _a : _b;
            var other = _front ? _b : _a;
            _front = !_front;
            ImageCache.LoadAsync(path, 1920).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (t.Result == null) return;
                target.Source = t.Result;
                var st = (ScaleTransform)target.RenderTransform;
                st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 1.08, TimeSpan.FromSeconds(10)));
                st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 1.08, TimeSpan.FromSeconds(10)));
                Theme.AnimateTo(target, OpacityProperty, 1, 1500);
                Theme.AnimateTo(other, OpacityProperty, 0, 1500);
            })));
        }

        public override void OnClosed() => _timer.Stop();
        public override bool Handle(Nav n) { Close(); return true; }
    }

    /// <summary>Проверка геймпада: показывает кнопки, стики и курки.</summary>
    public class GamepadTestLayer : Layer
    {
        private readonly Dictionary<uint, Border> _buttons = new Dictionary<uint, Border>();
        private readonly TextBlock _sticks;
        private readonly TextBlock _status;
        private DateTime? _bHeld;

        public GamepadTestLayer()
        {
            Children.Add(new Rectangle { Fill = Theme.Overlay });
            var card = new Border { Background = Theme.Panel, CornerRadius = new CornerRadius(30), Padding = new Thickness(48), Width = 1100, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var sp = new StackPanel();
            sp.Children.Add(Theme.Label("Проверка геймпада", 38, Theme.Text, FontWeights.SemiBold));
            _status = Theme.Label("", 22, Theme.SubText);
            _status.Margin = new Thickness(0, 6, 0, 24);
            sp.Children.Add(_status);
            var wrap = new WrapPanel();
            foreach (var (mask, name) in XInput.ButtonNames)
            {
                var b = new Border { Width = 110, Height = 70, CornerRadius = new CornerRadius(14), Margin = new Thickness(6), Background = Theme.Row, Child = new TextBlock { Text = name, FontSize = 24, FontFamily = Theme.Font, Foreground = Theme.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                _buttons[mask] = b;
                wrap.Children.Add(b);
            }
            sp.Children.Add(wrap);
            _sticks = Theme.Label("", 24, Theme.Text);
            _sticks.Margin = new Thickness(0, 24, 0, 0);
            _sticks.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(_sticks);
            var hint = Theme.Label("Удерживайте B две секунды или нажмите Esc, чтобы выйти", 20, Theme.SubText);
            hint.Margin = new Thickness(0, 24, 0, 0);
            sp.Children.Add(hint);
            card.Child = sp;
            Children.Add(card);
            MouseLeftButtonUp += (_, __) => Close();
        }

        public override bool CapturingInput => true;

        public override void OnShown() { GamepadService.Raw += OnRaw; GamepadService.SuppressCombo = true; Update(0, default); }
        public override void OnClosed() { GamepadService.Raw -= OnRaw; GamepadService.SuppressCombo = false; LauncherWindow.Instance.SuppressGamepadFor(500); }

        private void OnRaw(uint b, XInput.XINPUT_GAMEPAD g)
        {
            Update(b, g);
            if ((b & XInput.B) != 0)
            {
                _bHeld ??= DateTime.Now;
                if ((DateTime.Now - _bHeld.Value).TotalSeconds > 2) Close();
            }
            else _bHeld = null;
        }

        private void Update(uint b, XInput.XINPUT_GAMEPAD g)
        {
            foreach (var kv in _buttons)
                kv.Value.Background = (b & kv.Key) != 0 ? Theme.FocusBg : Theme.Row;
            foreach (var kv in _buttons)
                ((TextBlock)kv.Value.Child).Foreground = (b & kv.Key) != 0 ? Theme.FocusText : Theme.Text;
            var bat = GamepadService.Battery();
            string batText = bat == null ? "нет данных" : bat.Value.type switch
            {
                XInput.BATTERY_TYPE_WIRED => "проводное подключение",
                XInput.BATTERY_TYPE_DISCONNECTED => "отключён",
                _ => "заряд " + new[] { "пусто", "низкий", "средний", "полный" }[Math.Min(3, (int)bat.Value.level)],
            };
            _status.Text = GamepadService.Connected
                ? $"Подключён, слот {GamepadService.Slot + 1}, {batText}"
                : "Геймпад не найден. Проверьте подключение (режим XInput).";
            _sticks.Text = $"Левый стик: {g.sThumbLX / 327.68:0}, {g.sThumbLY / 327.68:0}     Правый стик: {g.sThumbRX / 327.68:0}, {g.sThumbRY / 327.68:0}\n" +
                           $"Левый курок: {g.bLeftTrigger * 100 / 255}%     Правый курок: {g.bRightTrigger * 100 / 255}%";
        }

        public override bool PreviewKey(KeyEventArgs e)
        {
            if (e.Key == Key.Escape) Close();
            return true;
        }

        public override bool Handle(Nav n) => true;
    }

    /// <summary>Обратный отсчёт до автовыключения.</summary>
    public class IdleShutdownLayer : DialogLayer
    {
        private readonly DispatcherTimer _timer;
        private int _left = 30;

        public IdleShutdownLayer() : base("Выключить компьютер?", "Никто не пользуется лаунчером. Компьютер выключится через 30 с.", 760)
        {
            Form.SetRows(new FormRow[]
            {
                new ButtonRow("Выключить сейчас", () => { Close(); LauncherWindow.Instance.PowerAction("shutdown", false); }),
                new ButtonRow("Отмена", Close),
            }, 1);
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, __) =>
            {
                _left--;
                SubtitleBlock.Text = $"Никто не пользуется лаунчером. Компьютер выключится через {_left} с.";
                if (_left <= 0) { _timer.Stop(); Close(); LauncherWindow.Instance.PowerAction("shutdown", false); }
            };
        }

        public override void OnShown() { base.OnShown(); _timer.Start(); }
        public override void OnClosed() => _timer.Stop();
    }
}
