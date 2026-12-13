using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CouchBratan.Core;

namespace CouchBratan.UI
{
    public static class Theme
    {
        public static bool Dark { get; private set; } = true;
        public static Color Accent { get; private set; } = Colors.White;
        public static Brush Bg, Text, SubText, Panel, PanelSolid, Row, FocusBg, FocusText, AccentBrush, Divider, Overlay;
        public static FontFamily Font = new FontFamily("Segoe UI Variable Display, Segoe UI");
        public static FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static Duration Anim = new Duration(TimeSpan.FromMilliseconds(220));
        public static bool AnimationsOn = true;

        public static void Apply()
        {
            var a = AppSettings.Current.Appearance;
            Dark = a.Theme switch
            {
                "light" => false,
                "auto" => DateTime.Now.Hour >= 19 || DateTime.Now.Hour < 7,
                _ => true,
            };
            Accent = ParseColor(a.Accent, Colors.White);
            if (Dark)
            {
                Bg = B("#0B0B10"); Text = B("#FFFFFF"); SubText = B("#99FFFFFF"); Panel = B("#E61A1A20"); PanelSolid = B("#1C1C22");
                Row = B("#14FFFFFF"); FocusBg = new SolidColorBrush(Accent); Divider = B("#22FFFFFF"); Overlay = B("#B3000000");
                FocusText = new SolidColorBrush(Luma(Accent) > 0.6 ? Color.FromRgb(0x11, 0x11, 0x14) : Colors.White);
            }
            else
            {
                Bg = B("#F2F2F7"); Text = B("#111114"); SubText = B("#8A000000"); Panel = B("#F2FFFFFF"); PanelSolid = B("#FFFFFF");
                Row = B("#0D000000"); Divider = B("#1A000000"); Overlay = B("#99F2F2F7");
                var focus = Luma(Accent) > 0.85 ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Accent;
                FocusBg = new SolidColorBrush(focus);
                FocusText = new SolidColorBrush(Luma(focus) > 0.6 ? Color.FromRgb(0x11, 0x11, 0x14) : Colors.White);
            }
            AccentBrush = new SolidColorBrush(Luma(Accent) > 0.85 && !Dark ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Accent);
            foreach (var br in new[] { Bg, Text, SubText, Panel, PanelSolid, Row, FocusBg, FocusText, AccentBrush, Divider, Overlay }) br.Freeze();
            try { Font = new FontFamily((string.IsNullOrWhiteSpace(a.FontFamily) ? "Segoe UI Variable Display" : a.FontFamily) + ", Segoe UI"); }
            catch { Font = new FontFamily("Segoe UI"); }
            int ms = a.AnimSpeed switch { "slow" => 380, "fast" => 120, "off" => 0, _ => 220 };
            AnimationsOn = ms > 0;
            Anim = new Duration(TimeSpan.FromMilliseconds(Math.Max(1, ms)));
        }

        public static SolidColorBrush B(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static Color ParseColor(string hex, Color fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fallback; }
        }

        public static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

        public static readonly (string hex, string name)[] Palette =
        {
            ("#FFFFFF", "Белый"), ("#0A84FF", "Синий"), ("#30D158", "Зелёный"), ("#FF9F0A", "Оранжевый"),
            ("#FF375F", "Розовый"), ("#BF5AF2", "Фиолетовый"), ("#FFD60A", "Жёлтый"), ("#64D2FF", "Голубой"),
            ("#FF453A", "Красный"), ("#AC8E68", "Бежевый"),
        };

        /// <summary>Стабильный цвет плитки по названию.</summary>
        public static Color TileColor(string seed)
        {
            var colors = new[] { "#3A3D5C", "#2E4A62", "#4B2E5C", "#5C3A2E", "#2E5C4B", "#5C2E3F", "#40485C", "#2F3E46", "#5B4636", "#3B5249" };
            int h = 17;
            foreach (var ch in seed ?? "") h = h * 31 + ch;
            return (Color)ColorConverter.ConvertFromString(colors[Math.Abs(h) % colors.Length]);
        }

        public static TextBlock Label(string text, double size, Brush brush = null, FontWeight? weight = null)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = brush ?? Text,
                FontFamily = Font,
                FontWeight = weight ?? FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
        }

        public static TextBlock Glyph(string glyph, double size, Brush brush = null)
        {
            return new TextBlock { Text = glyph, FontFamily = Icons, FontSize = size, Foreground = brush ?? Text, VerticalAlignment = VerticalAlignment.Center };
        }

        public static void AnimateTo(Animatable target, DependencyProperty prop, double to, double ms = -1, IEasingFunction ease = null)
        {
            if (!AnimationsOn)
            {
                target.BeginAnimation(prop, null);
                target.SetValue(prop, to);
                return;
            }
            var d = ms < 0 ? Anim : new Duration(TimeSpan.FromMilliseconds(ms));
            var a = new DoubleAnimation(to, d) { EasingFunction = ease ?? new CubicEase { EasingMode = EasingMode.EaseOut } };
            target.BeginAnimation(prop, a, HandoffBehavior.SnapshotAndReplace);
        }

        public static void AnimateTo(UIElement target, DependencyProperty prop, double to, double ms = -1, IEasingFunction ease = null)
        {
            if (!AnimationsOn)
            {
                target.BeginAnimation(prop, null);
                target.SetValue(prop, to);
                return;
            }
            var d = ms < 0 ? Anim : new Duration(TimeSpan.FromMilliseconds(ms));
            var a = new DoubleAnimation(to, d) { EasingFunction = ease ?? new CubicEase { EasingMode = EasingMode.EaseOut } };
            target.BeginAnimation(prop, a, HandoffBehavior.SnapshotAndReplace);
        }
    }
}
