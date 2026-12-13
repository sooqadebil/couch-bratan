using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using CouchBratan.Core;

namespace CouchBratan.UI
{
    /// <summary>
    /// Значки кнопок геймпада в стиле интерфейса Xbox Series: тёмный круг с цветной буквой,
    /// векторные View и Menu, «таблетки» бамперов и крестовина.
    /// Ключи: A, B, X, Y (по функции: A — выбрать, B — назад; при раскладке Nintendo буквы меняются местами),
    /// View, Menu, LB, RB, LT, RT, DPad.
    /// </summary>
    public static class ButtonGlyph
    {
        private static readonly Color Green = Color.FromRgb(0x6C, 0xC3, 0x4A);
        private static readonly Color Red = Color.FromRgb(0xF0, 0x4A, 0x4A);
        private static readonly Color Blue = Color.FromRgb(0x3F, 0x9B, 0xF2);
        private static readonly Color Yellow = Color.FromRgb(0xF5, 0xC0, 0x26);

        public static FrameworkElement Create(string key, double size = 34)
        {
            if (AppSettings.Current.Control.Layout == "nintendo")
                key = key switch { "A" => "B", "B" => "A", "X" => "Y", "Y" => "X", _ => key };

            switch (key)
            {
                case "A": return Face("A", Green, size);
                case "B": return Face("B", Red, size);
                case "X": return Face("X", Blue, size);
                case "Y": return Face("Y", Yellow, size);
                case "View": return Round(ViewIcon(size), size);
                case "Menu": return Round(MenuIcon(size), size);
                case "LB": case "RB": case "LT": case "RT": return Pill(key, size);
                case "DPad": return Round(DPadIcon(size), size);
                default: return Face(key, Colors.White, size);
            }
        }

        private static Border Circle(double size) => new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x16, 0x16, 0x18)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(System.Math.Max(1, size / 26)),
            SnapsToDevicePixels = true,
        };

        private static FrameworkElement Face(string letter, Color color, double size)
        {
            var c = Circle(size);
            var path = new Path { Data = LetterGeometry(letter, size * 0.56), Fill = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            c.Child = path;
            return c;
        }

        /// <summary>Буква как геометрия, обрезанная по своим границам: так она стоит точно по центру круга.</summary>
        private static Geometry LetterGeometry(string text, double em)
        {
            var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), em, Brushes.White, 1.0);
            var g = ft.BuildGeometry(new Point(0, 0));
            var b = g.Bounds;
            g.Transform = new TranslateTransform(-b.X, -b.Y);
            var frozen = g.Clone();
            frozen.Freeze();
            return frozen;
        }

        private static FrameworkElement Round(UIElement icon, double size)
        {
            var c = Circle(size);
            c.Child = icon;
            return c;
        }

        private static UIElement ViewIcon(double size)
        {
            // Две наложенные рамки, как на кнопке View
            double s = size * 0.5, stroke = System.Math.Max(1.5, size / 17);
            var canvas = new Canvas { Width = s, Height = s * 0.86, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var back = new Rectangle { Width = s * 0.68, Height = s * 0.55, RadiusX = s * 0.08, RadiusY = s * 0.08, Stroke = Brushes.White, StrokeThickness = stroke };
            var front = new Rectangle { Width = s * 0.68, Height = s * 0.55, RadiusX = s * 0.08, RadiusY = s * 0.08, Stroke = Brushes.White, StrokeThickness = stroke, Fill = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x18)) };
            Canvas.SetLeft(back, 0); Canvas.SetTop(back, 0);
            Canvas.SetLeft(front, s * 0.32); Canvas.SetTop(front, s * 0.31);
            canvas.Children.Add(back);
            canvas.Children.Add(front);
            return canvas;
        }

        private static UIElement MenuIcon(double size)
        {
            double w = size * 0.42, stroke = System.Math.Max(1.6, size / 16);
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < 3; i++)
                sp.Children.Add(new Rectangle { Width = w, Height = stroke, RadiusX = stroke / 2, RadiusY = stroke / 2, Fill = Brushes.White, Margin = new Thickness(0, i == 0 ? 0 : w * 0.2, 0, 0) });
            return sp;
        }

        private static UIElement DPadIcon(double size)
        {
            double s = size * 0.56, t = s * 0.34;
            var g = new GeometryGroup { FillRule = FillRule.Nonzero };
            g.Children.Add(new RectangleGeometry(new Rect((s - t) / 2, 0, t, s), t * 0.2, t * 0.2));
            g.Children.Add(new RectangleGeometry(new Rect(0, (s - t) / 2, s, t), t * 0.2, t * 0.2));
            g.Freeze();
            return new Path { Data = g, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        private static FrameworkElement Pill(string text, double size)
        {
            var b = Circle(size);
            b.Width = double.NaN;
            b.Padding = new Thickness(size * 0.3, 0, size * 0.3, 0);
            b.Child = new Path { Data = LetterGeometry(text, size * 0.44), Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            return b;
        }
    }
}
