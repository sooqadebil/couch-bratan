using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using CouchBratan.Core;
using CouchBratan.Services;

namespace CouchBratan.UI
{
    /// <summary>Плитка игры или сайта: увеличение, блик, параллакс, покачивание при перемещении.</summary>
    public class TileView : Grid
    {
        public LibraryItem Item { get; }
        /// <summary>Для плиток «Добавить»: game или site.</summary>
        public string AddKind { get; }
        public string Section { get; }
        public int Row, Col;

        private readonly double _w, _h;
        private readonly Grid _card;
        private readonly Border _face;
        private readonly Border _gloss;
        private readonly Grid _fallback;
        private readonly TextBlock _label;
        private readonly ScaleTransform _scale = new ScaleTransform(1, 1);
        private readonly RotateTransform _rotate = new RotateTransform(0);
        private readonly TranslateTransform _imgShift = new TranslateTransform();
        private readonly TranslateTransform _glossShift = new TranslateTransform();
        private readonly TranslateTransform _fallbackShift = new TranslateTransform();
        private readonly DropShadowEffect _shadow;
        private bool _focused;
        private bool _wiggling;

        public event Action<TileView> Clicked;
        public event Action<TileView> RightClicked;
        public event Action<TileView> Hovered;

        public TileView(LibraryItem item, string section, double w, double h, double labelHeight, string addKind = null)
        {
            Item = item; Section = section; AddKind = addKind; _w = w; _h = h;
            var a = AppSettings.Current.Appearance;
            double radius = a.CornerRadius;

            Width = w;
            Height = h + labelHeight;
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(h) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(labelHeight) });

            _card = new Grid
            {
                Width = w, Height = h,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup { Children = { _scale, _rotate } },
            };
            _shadow = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 14, Direction = 270, Opacity = 0, Color = Colors.Black, RenderingBias = RenderingBias.Performance };

            _face = new Border { CornerRadius = new CornerRadius(radius), ClipToBounds = true };
            _fallback = new Grid { RenderTransform = _fallbackShift };
            _face.Child = _fallback;
            _card.Children.Add(_face);

            _gloss = new Border
            {
                CornerRadius = new CornerRadius(radius),
                Opacity = 0,
                IsHitTestVisible = false,
                Background = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(90, 255, 255, 255), 0),
                        new GradientStop(Color.FromArgb(25, 255, 255, 255), 0.38),
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.55),
                    },
                    RelativeTransform = _glossShift,
                },
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(1),
            };
            if (!a.Gloss) _gloss.Visibility = Visibility.Collapsed;
            _card.Children.Add(_gloss);
            Children.Add(_card);

            _label = Theme.Label(item?.Name ?? (addKind == "site" ? "Добавить сайт" : "Добавить игру"), 22, Theme.Text, FontWeights.Medium);
            _label.HorizontalAlignment = HorizontalAlignment.Center;
            _label.VerticalAlignment = VerticalAlignment.Bottom;
            _label.MaxWidth = w;
            _label.Opacity = a.Labels == "always" ? 0.85 : 0;
            Grid.SetRow(_label, 1);
            if (labelHeight > 0) Children.Add(_label);

            BuildFace();

            Cursor = Cursors.Hand;
            MouseEnter += (_, __) => { if (LauncherWindow.Instance.MouseRecentlyMoved) Hovered?.Invoke(this); };
            MouseLeftButtonUp += (_, e) => { Clicked?.Invoke(this); e.Handled = true; };
            MouseRightButtonUp += (_, e) => { RightClicked?.Invoke(this); e.Handled = true; };
            MouseMove += (_, e) =>
            {
                if (!_focused || !AppSettings.Current.Appearance.Parallax) return;
                var p = e.GetPosition(_card);
                SetParallax((p.X / _w - 0.5) * 2, (p.Y / _h - 0.5) * 2);
            };
            MouseLeave += (_, __) => { if (_focused) SetParallax(0, 0); };
        }

        private void BuildFace()
        {
            _fallback.Children.Clear();
            if (Item == null)
            {
                _face.Background = Theme.Row;
                _face.BorderBrush = Theme.Divider;
                _face.BorderThickness = new Thickness(2);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                var plus = Theme.Glyph("", _h * 0.22, Theme.SubText);
                plus.HorizontalAlignment = HorizontalAlignment.Center;
                sp.Children.Add(plus);
                _fallback.Children.Add(sp);
                return;
            }
            var baseColor = string.IsNullOrEmpty(Item.Color) ? Theme.TileColor(Item.Name) : Theme.ParseColor(Item.Color, Theme.TileColor(Item.Name));
            _face.Background = new LinearGradientBrush(Lighten(baseColor, 0.18), Darken(baseColor, 0.25), 60);

            var lib = AppSettings.Current.Library;
            bool showIcon = !Item.IsSite && lib.Fallback == "icon" && ArtService.Exists(Item.Icon);
            if (showIcon)
            {
                var img = new Image { Width = _h * 0.42, Height = _h * 0.42, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, _h * 0.12) };
                ImageCache.LoadAsync(Item.Icon, 256).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => img.Source = t.Result)));
                _fallback.Children.Add(img);
                var name = Theme.Label(Item.Name, Math.Max(16, _h * 0.1), Brushes.White, FontWeights.SemiBold);
                name.VerticalAlignment = VerticalAlignment.Bottom;
                name.HorizontalAlignment = HorizontalAlignment.Center;
                name.Margin = new Thickness(12, 0, 12, _h * 0.08);
                _fallback.Children.Add(name);
            }
            else
            {
                var name = Theme.Label(Item.Name, Math.Max(20, _h * (Item.IsSite ? 0.2 : 0.14)), Brushes.White, FontWeights.Bold);
                name.HorizontalAlignment = HorizontalAlignment.Center;
                name.VerticalAlignment = VerticalAlignment.Center;
                name.TextWrapping = TextWrapping.Wrap;
                name.TextAlignment = TextAlignment.Center;
                name.Margin = new Thickness(16);
                _fallback.Children.Add(name);
            }

            if (ArtService.Exists(Item.Cover))
            {
                int decode = (int)Math.Min(1200, _w * 2);
                var cached = ImageCache.TryGet(Item.Cover, decode);
                if (cached != null) SetCover(cached, false);
                else ImageCache.LoadAsync(Item.Cover, decode).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => { if (t.Result != null) SetCover(t.Result, true); })));
            }
        }

        private void SetCover(ImageSource src, bool fade)
        {
            var brush = new ImageBrush(src)
            {
                Stretch = Stretch.UniformToFill,
                AlignmentY = AlignmentY.Center,
                RelativeTransform = new TransformGroup
                {
                    Children =
                    {
                        new ScaleTransform(1.08, 1.08, 0.5, 0.5),
                        _imgShift,
                    }
                },
            };
            _face.Background = brush;
            _fallback.Children.Clear();
            if (fade && Theme.AnimationsOn)
            {
                _face.Opacity = 0;
                Theme.AnimateTo(_face, OpacityProperty, 1, 250);
            }
        }

        private static Color Lighten(Color c, double f) => Color.FromRgb((byte)(c.R + (255 - c.R) * f), (byte)(c.G + (255 - c.G) * f), (byte)(c.B + (255 - c.B) * f));
        private static Color Darken(Color c, double f) => Color.FromRgb((byte)(c.R * (1 - f)), (byte)(c.G * (1 - f)), (byte)(c.B * (1 - f)));

        public bool IsTileFocused => _focused;

        public void SetFocused(bool focused, int dx = 0, int dy = 0)
        {
            if (_focused == focused) return;
            _focused = focused;
            var a = AppSettings.Current.Appearance;
            double s = focused ? a.FocusScale / 100.0 : 1.0;
            var ease = focused ? (IEasingFunction)new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseOut };
            Theme.AnimateTo(_scale, ScaleTransform.ScaleXProperty, s, -1, ease);
            Theme.AnimateTo(_scale, ScaleTransform.ScaleYProperty, s, -1, ease);
            Theme.AnimateTo(_gloss, OpacityProperty, focused ? 1 : 0);
            Panel.SetZIndex(this, focused ? 10 : 0);
            Panel.SetZIndex(Parent as UIElement ?? this, focused ? 10 : 0);
            if (a.Labels == "focused") Theme.AnimateTo(_label, OpacityProperty, focused ? 1 : 0);
            else if (a.Labels == "always") _label.Opacity = focused ? 1 : 0.75;
            if (focused)
            {
                _card.Effect = _shadow;
                Theme.AnimateTo(_shadow, DropShadowEffect.OpacityProperty, 0.6);
                // Короткий «наклон» в сторону движения, как у Apple TV
                if (a.Parallax && (dx != 0 || dy != 0) && Theme.AnimationsOn)
                {
                    SetParallax(-dx * 0.9, -dy * 0.9, false);
                    var el = new ElasticEase { Oscillations = 1, Springiness = 4, EasingMode = EasingMode.EaseOut };
                    Theme.AnimateTo(_imgShift, TranslateTransform.XProperty, 0, 600, el);
                    Theme.AnimateTo(_imgShift, TranslateTransform.YProperty, 0, 600, el);
                    Theme.AnimateTo(_glossShift, TranslateTransform.XProperty, 0, 600, el);
                    Theme.AnimateTo(_glossShift, TranslateTransform.YProperty, 0, 600, el);
                    Theme.AnimateTo(_fallbackShift, TranslateTransform.XProperty, 0, 600, el);
                    Theme.AnimateTo(_fallbackShift, TranslateTransform.YProperty, 0, 600, el);
                }
            }
            else
            {
                _shadow.BeginAnimation(DropShadowEffect.OpacityProperty, null);
                _shadow.Opacity = 0;
                _card.Effect = null;
                SetParallax(0, 0);
            }
        }

        /// <summary>x, y в диапазоне −1…1.</summary>
        public void SetParallax(double x, double y, bool animate = true)
        {
            if (!AppSettings.Current.Appearance.Parallax) return;
            x = Math.Clamp(x, -1, 1); y = Math.Clamp(y, -1, 1);
            double ms = animate ? 120 : 0;
            void Set(TranslateTransform t, DependencyProperty p, double v)
            {
                if (ms <= 0) { t.BeginAnimation(p, null); t.SetValue(p, v); }
                else Theme.AnimateTo(t, p, v, ms);
            }
            Set(_imgShift, TranslateTransform.XProperty, x * 0.03);
            Set(_imgShift, TranslateTransform.YProperty, y * 0.03);
            Set(_glossShift, TranslateTransform.XProperty, -x * 0.12);
            Set(_glossShift, TranslateTransform.YProperty, -y * 0.12);
            Set(_fallbackShift, TranslateTransform.XProperty, x * 6);
            Set(_fallbackShift, TranslateTransform.YProperty, y * 6);
        }

        public void SetWiggle(bool on)
        {
            if (on == _wiggling) return;
            _wiggling = on;
            if (on)
            {
                var anim = new DoubleAnimation(-1.4, 1.4, TimeSpan.FromMilliseconds(130)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                _rotate.BeginAnimation(RotateTransform.AngleProperty, anim);
            }
            else
            {
                _rotate.BeginAnimation(RotateTransform.AngleProperty, null);
                _rotate.Angle = 0;
            }
        }
    }
}
