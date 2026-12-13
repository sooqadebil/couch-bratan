using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CouchBratan.Core;
using CouchBratan.Native;
using CouchBratan.Services;

namespace CouchBratan.UI
{
    public class Opt
    {
        public object Value;
        public string Text;
        public Opt(object v, string t) { Value = v; Text = t; }
    }

    /// <summary>Вертикальный список строк (настройки, меню, диалоги) с управлением с геймпада и мыши.</summary>
    public class FormPanel : Grid
    {
        public readonly List<FormRow> Rows = new List<FormRow>();
        public int FocusIndex { get; private set; } = -1;
        public event Action<FormRow> FocusChanged;
        public event Action<FormRow> ValueChanged;
        public double RowHeight = 66;
        public double FontSize = 24;
        public bool ShowFocusWhenInactive = false;
        private bool _active = true;

        private readonly StackPanel _stack = new StackPanel();
        private readonly TranslateTransform _scroll = new TranslateTransform();
        private double _offset;

        public FormRow Capturing { get; internal set; }
        public FormRow Editing { get; internal set; }
        public FormRow Current => FocusIndex >= 0 && FocusIndex < Rows.Count ? Rows[FocusIndex] : null;

        public FormPanel()
        {
            ClipToBounds = true;
            _stack.RenderTransform = _scroll;
            _stack.VerticalAlignment = VerticalAlignment.Top;
            Children.Add(_stack);
            SizeChanged += (_, __) => EnsureVisible(false);
            // Колесо прокручивает список, выделение остаётся на месте
            PreviewMouseWheel += (_, e) =>
            {
                if (Editing == null && Capturing == null) ScrollBy(-e.Delta * 0.9);
                e.Handled = true;
            };
        }

        // Список строк всегда раскладывается во всю свою высоту, а окно показывает его часть.
        // Иначе WPF подрезает строки ниже видимой области, и при прокрутке остаётся пустота.
        protected override Size MeasureOverride(Size available)
        {
            _stack.Measure(new Size(available.Width, double.PositiveInfinity));
            var d = _stack.DesiredSize;
            return new Size(double.IsInfinity(available.Width) ? d.Width : Math.Min(d.Width, available.Width),
                            double.IsInfinity(available.Height) ? d.Height : Math.Min(d.Height, available.Height));
        }

        protected override Size ArrangeOverride(Size final)
        {
            _stack.Arrange(new Rect(0, 0, final.Width, Math.Max(final.Height, _stack.DesiredSize.Height)));
            return final;
        }

        public bool Active
        {
            get => _active;
            set { _active = value; foreach (var r in Rows) r.ApplyFocus(r == Current && (_active || ShowFocusWhenInactive)); }
        }

        public void SetRows(IEnumerable<FormRow> rows, int focus = -1)
        {
            foreach (var r in Rows) r.Detach();
            Rows.Clear();
            _stack.Children.Clear();
            foreach (var r in rows)
            {
                r.Panel = this;
                r.Build();
                Rows.Add(r);
                _stack.Children.Add(r.Root);
            }
            RefreshVisibility();
            FocusIndex = -1;
            _offset = 0;
            _scroll.BeginAnimation(TranslateTransform.YProperty, null);
            _scroll.Y = 0;
            int idx = focus >= 0 ? focus : FirstFocusable();
            SetFocus(Math.Max(-1, Math.Min(idx, Rows.Count - 1)), false);
        }

        public int FirstFocusable() => Rows.FindIndex(r => r.CanFocus);

        public void RefreshVisibility()
        {
            foreach (var r in Rows) r.Root.Visibility = r.IsVisible ? Visibility.Visible : Visibility.Collapsed;
            if (Current != null && !Current.CanFocus)
            {
                int i = NextFocusable(FocusIndex, 1);
                if (i < 0) i = NextFocusable(FocusIndex, -1);
                SetFocus(i, false);
            }
        }

        public void RefreshValues()
        {
            foreach (var r in Rows) r.Refresh();
            RefreshVisibility();
        }

        internal void NotifyChanged(FormRow row)
        {
            ValueChanged?.Invoke(row);
            RefreshValues();
        }

        private int NextFocusable(int from, int dir)
        {
            for (int i = from + dir; i >= 0 && i < Rows.Count; i += dir)
                if (Rows[i].CanFocus) return i;
            return -1;
        }

        public void SetFocus(int index, bool animate = true, bool scroll = true)
        {
            if (index == FocusIndex) return;
            var old = Current;
            FocusIndex = index;
            old?.ApplyFocus(false);
            Current?.ApplyFocus(_active || ShowFocusWhenInactive);
            if (scroll) EnsureVisible(animate);
            FocusChanged?.Invoke(Current);
        }

        /// <summary>Выделение мышью: без прокрутки списка.</summary>
        public void FocusRow(FormRow row)
        {
            int i = Rows.IndexOf(row);
            if (i >= 0 && row.CanFocus) SetFocus(i, scroll: false);
        }

        private void ScrollBy(double delta)
        {
            double max = Math.Max(0, _stack.ActualHeight - ActualHeight);
            double target = Math.Clamp(_offset + delta, 0, max);
            if (Math.Abs(target - _offset) < 0.5) return;
            _offset = target;
            Theme.AnimateTo(_scroll, TranslateTransform.YProperty, -target, 160);
        }

        public bool Move(int dir)
        {
            int i = NextFocusable(FocusIndex, dir);
            if (i < 0) return false;
            SetFocus(i);
            SoundService.Play(UiSound.Move);
            GamepadService.Pulse();
            return true;
        }

        private void EnsureVisible(bool animate)
        {
            var row = Current;
            double viewport = ActualHeight;
            if (row == null || viewport <= 0) return;
            UpdateLayout();
            double top = 0;
            foreach (UIElement c in _stack.Children)
            {
                if (c == row.Root) break;
                if (c.Visibility == Visibility.Visible) top += ((FrameworkElement)c).ActualHeight + ((FrameworkElement)c).Margin.Top + ((FrameworkElement)c).Margin.Bottom;
            }
            double h = row.Root.ActualHeight + row.Root.Margin.Top + row.Root.Margin.Bottom;
            double total = _stack.ActualHeight;
            double margin = Math.Min(140, viewport * 0.2);
            double target = _offset;
            if (top - margin < _offset) target = top - margin;
            else if (top + h + margin > _offset + viewport) target = top + h + margin - viewport;
            target = Math.Max(0, Math.Min(target, Math.Max(0, total - viewport)));
            if (Math.Abs(target - _offset) < 0.5) return;
            _offset = target;
            if (animate) Theme.AnimateTo(_scroll, TranslateTransform.YProperty, -target, 200);
            else { _scroll.BeginAnimation(TranslateTransform.YProperty, null); _scroll.Y = -target; }
        }

        public bool Handle(Nav n)
        {
            if (Editing != null)
            {
                // Во время ввода текст набирается с обычной клавиатуры; B или Start завершают ввод с сохранением.
                if (n == Nav.Back || n == Nav.Menu) { Editing.Handle(Nav.Accept); }
                return true;
            }
            if (Capturing != null) return true;
            var row = Current;
            if (row != null && row.Handle(n)) return true;
            switch (n)
            {
                case Nav.Up: return Move(-1);
                case Nav.Down: return Move(1);
                case Nav.PageUp: for (int k = 0; k < 6; k++) if (!MoveQuiet(-1)) break; SoundService.Play(UiSound.Move); return true;
                case Nav.PageDown: for (int k = 0; k < 6; k++) if (!MoveQuiet(1)) break; SoundService.Play(UiSound.Move); return true;
            }
            return false;
        }

        private bool MoveQuiet(int dir)
        {
            int i = NextFocusable(FocusIndex, dir);
            if (i < 0) return false;
            SetFocus(i);
            return true;
        }

        public bool PreviewKey(KeyEventArgs e) => Capturing != null && Capturing.PreviewKey(e);
    }

    // ======================================================================
    public abstract class FormRow
    {
        public string Label;
        public string Description;
        public Func<bool> Visible;
        public FormPanel Panel;
        public Border Root;
        protected TextBlock LabelBlock;
        protected Grid Content;
        protected bool Focused;

        public virtual bool Focusable => true;
        public bool IsVisible => Visible == null || Visible();
        public bool CanFocus => Focusable && IsVisible;

        public virtual void Build()
        {
            Content = new Grid();
            Content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            LabelBlock = Theme.Label(Label, Panel.FontSize);
            LabelBlock.VerticalAlignment = VerticalAlignment.Center;
            Content.Children.Add(LabelBlock);
            Root = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(26, 0, 26, 0),
                MinHeight = Panel.RowHeight,
                Margin = new Thickness(0, 3, 0, 3),
                Background = Brushes.Transparent,
                Child = Content,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1, 1),
                Cursor = Cursors.Hand,
            };
            var value = BuildValue();
            if (value != null)
            {
                Grid.SetColumn(value, 1);
                value.VerticalAlignment = VerticalAlignment.Center;
                value.Margin = new Thickness(24, 0, 0, 0);
                Content.Children.Add(value);
            }
            Root.MouseEnter += (_, __) =>
            {
                if (CanFocus && LauncherWindow.Instance?.MouseRecentlyMoved == true && Panel.Editing == null && Panel.Capturing == null)
                    Panel.FocusRow(this);
            };
            Root.MouseLeftButtonUp += (_, e) =>
            {
                if (!CanFocus) return;
                Panel.FocusRow(this);
                OnClick(e);
                e.Handled = true;
            };
            Refresh();
            ApplyFocus(false);
        }

        protected virtual FrameworkElement BuildValue() => null;
        protected virtual void OnClick(MouseButtonEventArgs e) => Handle(Nav.Accept);

        public virtual void Refresh() { }
        public virtual void Detach() { }

        public virtual void ApplyFocus(bool focused)
        {
            Focused = focused;
            if (Root == null) return;
            Root.Background = focused ? Theme.FocusBg : (Focusable ? Theme.Row : Brushes.Transparent);
            var fg = focused ? Theme.FocusText : Theme.Text;
            ApplyForeground(fg);
            var st = (ScaleTransform)Root.RenderTransform;
            Theme.AnimateTo(st, ScaleTransform.ScaleXProperty, focused ? 1.012 : 1, 160);
            Theme.AnimateTo(st, ScaleTransform.ScaleYProperty, focused ? 1.012 : 1, 160);
        }

        protected virtual void ApplyForeground(Brush fg)
        {
            if (LabelBlock != null) LabelBlock.Foreground = fg;
        }

        public virtual bool Handle(Nav n) => false;
        public virtual bool PreviewKey(KeyEventArgs e) => false;

        protected void Changed()
        {
            SoundService.Play(UiSound.Toggle);
            Panel?.NotifyChanged(this);
        }
    }

    public class HeaderRow : FormRow
    {
        public HeaderRow(string text) { Label = text; }
        public override bool Focusable => false;
        public override void Build()
        {
            base.Build();
            Root.Cursor = null;
            Root.MinHeight = 0;
            Root.Padding = new Thickness(26, 22, 26, 6);
            LabelBlock.FontSize = Panel.FontSize * 0.85;
            LabelBlock.FontWeight = FontWeights.SemiBold;
        }
        protected override void ApplyForeground(Brush fg) => LabelBlock.Foreground = Theme.SubText;
    }

    public class InfoRow : FormRow
    {
        private readonly Func<string> _text;
        public InfoRow(Func<string> text) { _text = text; }
        public InfoRow(string text) { _text = () => text; }
        public override bool Focusable => false;
        public override void Build()
        {
            base.Build();
            Root.Cursor = null;
            Root.MinHeight = 0;
            Root.Padding = new Thickness(26, 8, 26, 8);
            LabelBlock.TextWrapping = TextWrapping.Wrap;
            LabelBlock.TextTrimming = TextTrimming.None;
            LabelBlock.FontSize = Panel.FontSize * 0.82;
        }
        public override void Refresh() { if (LabelBlock != null) LabelBlock.Text = _text(); }
        protected override void ApplyForeground(Brush fg) => LabelBlock.Foreground = Theme.SubText;
    }

    public class ToggleRow : FormRow
    {
        private readonly Func<bool> _get;
        private readonly Action<bool> _set;
        private Border _track;
        private Border _knob;
        public ToggleRow(string label, Func<bool> get, Action<bool> set, string desc = null) { Label = label; _get = get; _set = set; Description = desc; }

        protected override FrameworkElement BuildValue()
        {
            _knob = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(3) };
            _knob.RenderTransform = new TranslateTransform();
            _track = new Border { Width = 58, Height = 32, CornerRadius = new CornerRadius(16), Child = _knob };
            return _track;
        }

        public override void Refresh()
        {
            if (_track == null) return;
            bool v = _get();
            _track.Background = v ? new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)) : (Focused ? Theme.B("#33000000") : Theme.B("#44888888"));
            Theme.AnimateTo((TranslateTransform)_knob.RenderTransform, TranslateTransform.XProperty, v ? 26 : 0, 140);
        }

        public override void ApplyFocus(bool focused) { base.ApplyFocus(focused); Refresh(); }

        public override bool Handle(Nav n)
        {
            if (n == Nav.Accept || n == Nav.Left || n == Nav.Right)
            {
                bool v = _get();
                if (n == Nav.Left && !v || n == Nav.Right && v) return true;
                _set(!v);
                Changed();
                return true;
            }
            return false;
        }
    }

    public class ChoiceRow : FormRow
    {
        private readonly Func<IList<Opt>> _options;
        private readonly Func<object> _get;
        private readonly Action<object> _set;
        private TextBlock _value, _left, _right;
        public bool Wrap = true;
        public Func<Opt, Brush> Swatch;
        private Border _swatch;

        public ChoiceRow(string label, Func<IList<Opt>> options, Func<object> get, Action<object> set, string desc = null)
        { Label = label; _options = options; _get = get; _set = set; Description = desc; }

        public ChoiceRow(string label, IList<Opt> options, Func<object> get, Action<object> set, string desc = null)
            : this(label, () => options, get, set, desc) { }

        protected override FrameworkElement BuildValue()
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            _left = Theme.Glyph("", Panel.FontSize * 0.7);
            _right = Theme.Glyph("", Panel.FontSize * 0.7);
            _value = Theme.Label("", Panel.FontSize);
            _value.Margin = new Thickness(14, 0, 14, 0);
            _value.VerticalAlignment = VerticalAlignment.Center;
            _swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(12, 0, 0, 0), Visibility = Visibility.Collapsed, BorderBrush = Theme.Divider, BorderThickness = new Thickness(1) };
            _left.MouseLeftButtonUp += (_, e) => { Panel.FocusRow(this); Handle(Nav.Left); e.Handled = true; };
            _right.MouseLeftButtonUp += (_, e) => { Panel.FocusRow(this); Handle(Nav.Right); e.Handled = true; };
            sp.Children.Add(_left);
            sp.Children.Add(_swatch);
            sp.Children.Add(_value);
            sp.Children.Add(_right);
            return sp;
        }

        private int CurrentIndex(IList<Opt> opts)
        {
            var v = _get();
            for (int i = 0; i < opts.Count; i++) if (Equals(opts[i].Value, v)) return i;
            return -1;
        }

        public override void Refresh()
        {
            if (_value == null) return;
            var opts = _options();
            int i = CurrentIndex(opts);
            var raw = _get()?.ToString();
            _value.Text = i >= 0 ? opts[i].Text : (string.IsNullOrEmpty(raw) ? "не выбрано" : raw);
            if (Swatch != null && i >= 0) { _swatch.Visibility = Visibility.Visible; _swatch.Background = Swatch(opts[i]); }
            _left.Opacity = _right.Opacity = opts.Count > 1 ? 0.8 : 0.2;
        }

        protected override void ApplyForeground(Brush fg)
        {
            base.ApplyForeground(fg);
            if (_value != null) { _value.Foreground = fg; _left.Foreground = fg; _right.Foreground = fg; }
        }

        public override bool Handle(Nav n)
        {
            var opts = _options();
            if (opts.Count == 0) return false;
            int i = CurrentIndex(opts);
            switch (n)
            {
                case Nav.Left:
                case Nav.Right:
                    int d = n == Nav.Right ? 1 : -1;
                    int j = i < 0 ? 0 : i + d;
                    if (j < 0 || j >= opts.Count)
                    {
                        if (!Wrap) return true;
                        j = (j + opts.Count) % opts.Count;
                    }
                    _set(opts[j].Value);
                    Changed();
                    return true;
                case Nav.Accept:
                    if (opts.Count > 4)
                    {
                        SoundService.Play(UiSound.Select);
                        LauncherWindow.Instance.ShowPicker(Label, opts, i, v => { _set(v); Changed(); }, Swatch);
                    }
                    else
                    {
                        _set(opts[(Math.Max(i, -1) + 1) % opts.Count].Value);
                        Changed();
                    }
                    return true;
            }
            return false;
        }
    }

    public class SliderRow : FormRow
    {
        private readonly int _min, _max, _step;
        private readonly Func<int> _get;
        private readonly Action<int> _set;
        private readonly Func<int, string> _format;
        private TextBlock _value;
        private Border _fill;
        private Border _track;

        public SliderRow(string label, int min, int max, int step, Func<int> get, Action<int> set, Func<int, string> format = null, string desc = null)
        { Label = label; _min = min; _max = max; _step = step; _get = get; _set = set; _format = format ?? (v => v.ToString()); Description = desc; }

        protected override FrameworkElement BuildValue()
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            _fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left };
            _track = new Border { Width = 220, Height = 8, CornerRadius = new CornerRadius(4), Child = _fill, VerticalAlignment = VerticalAlignment.Center };
            _track.MouseLeftButtonDown += (_, e) =>
            {
                double x = e.GetPosition(_track).X / _track.Width;
                int v = _min + (int)Math.Round((_max - _min) * x / _step) * _step;
                _set(Math.Clamp(v, _min, _max));
                Changed();
                e.Handled = true;
            };
            _value = Theme.Label("", Panel.FontSize);
            _value.MinWidth = 110;
            _value.TextAlignment = TextAlignment.Right;
            _value.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(_track);
            sp.Children.Add(_value);
            return sp;
        }

        public override void Refresh()
        {
            if (_value == null) return;
            int v = _get();
            _value.Text = _format(v);
            double f = _max == _min ? 0 : (double)(Math.Clamp(v, _min, _max) - _min) / (_max - _min);
            _fill.Width = Math.Max(8, 220 * f);
        }

        protected override void ApplyForeground(Brush fg)
        {
            base.ApplyForeground(fg);
            if (_value == null) return;
            _value.Foreground = fg;
            _fill.Background = fg;
            _track.Background = Focused ? Theme.B("#33000000") : Theme.B("#33888888");
            if (Focused && fg is SolidColorBrush sb && Theme.Luma(sb.Color) > 0.5) _track.Background = Theme.B("#33FFFFFF");
        }

        public override bool Handle(Nav n)
        {
            if (n != Nav.Left && n != Nav.Right) return false;
            int v = Math.Clamp(_get() + (n == Nav.Right ? _step : -_step), _min, _max);
            if (v == _get()) return true;
            _set(v);
            Changed();
            return true;
        }
    }

    public class ButtonRow : FormRow
    {
        private readonly Action _action;
        private readonly Func<string> _value;
        private TextBlock _valueBlock;
        public string Icon;
        public bool Danger;

        public ButtonRow(string label, Action action, Func<string> value = null, string desc = null, string icon = null)
        { Label = label; _action = action; _value = value; Description = desc; Icon = icon; }

        public override void Build()
        {
            base.Build();
            if (Icon != null)
            {
                var g = Theme.Glyph(Icon, Panel.FontSize * 0.95);
                g.Margin = new Thickness(0, 0, 18, 0);
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                Content.Children.Remove(LabelBlock);
                sp.Children.Add(g);
                sp.Children.Add(LabelBlock);
                sp.VerticalAlignment = VerticalAlignment.Center;
                Content.Children.Insert(0, sp);
                _icon = g;
            }
        }
        private TextBlock _icon;

        protected override FrameworkElement BuildValue()
        {
            if (_value == null) return null;
            _valueBlock = Theme.Label("", Panel.FontSize * 0.9);
            _valueBlock.MaxWidth = 520;
            return _valueBlock;
        }

        public override void Refresh() { if (_valueBlock != null) _valueBlock.Text = _value() ?? ""; }

        protected override void ApplyForeground(Brush fg)
        {
            if (LabelBlock == null) return;
            var main = Danger && !Focused ? Theme.B("#FF453A") : fg;
            LabelBlock.Foreground = main;
            if (_icon != null) _icon.Foreground = main;
            if (_valueBlock != null) _valueBlock.Foreground = Focused ? fg : Theme.SubText;
        }

        public override bool Handle(Nav n)
        {
            if (n != Nav.Accept) return false;
            SoundService.Play(UiSound.Select);
            _action?.Invoke();
            return true;
        }
    }

    public class TextRow : FormRow
    {
        private readonly Func<string> _get;
        private readonly Action<string> _set;
        private TextBlock _value;
        private TextBox _box;
        private Grid _host;
        public string Placeholder = "не задано";
        public bool Secret;

        public TextRow(string label, Func<string> get, Action<string> set, string desc = null) { Label = label; _get = get; _set = set; Description = desc; }

        protected override FrameworkElement BuildValue()
        {
            _host = new Grid { MinWidth = 120 };
            _value = Theme.Label("", Panel.FontSize * 0.9);
            _value.MaxWidth = 640;
            _value.HorizontalAlignment = HorizontalAlignment.Right;
            _host.Children.Add(_value);
            return _host;
        }

        public override void Refresh()
        {
            if (_value == null) return;
            var v = _get() ?? "";
            _value.Text = string.IsNullOrEmpty(v) ? Placeholder : Secret ? new string('•', Math.Min(v.Length, 24)) : v;
            _value.Opacity = string.IsNullOrEmpty(v) ? 0.6 : 1;
        }

        protected override void ApplyForeground(Brush fg)
        {
            base.ApplyForeground(fg);
            if (_value != null) _value.Foreground = Focused ? fg : Theme.SubText;
        }

        public override bool Handle(Nav n)
        {
            if (_box != null)
            {
                if (n == Nav.Accept) Commit(true);
                else if (n == Nav.Back) Commit(false);
                return true;
            }
            if (n != Nav.Accept) return false;
            BeginEdit();
            return true;
        }

        private void BeginEdit()
        {
            SoundService.Play(UiSound.Select);
            _box = new TextBox
            {
                Text = _get() ?? "",
                FontSize = Panel.FontSize * 0.9,
                FontFamily = Theme.Font,
                MinWidth = 420,
                MaxWidth = 760,
                Padding = new Thickness(8, 4, 8, 4),
                Background = Brushes.White,
                Foreground = Brushes.Black,
                BorderThickness = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            _value.Visibility = Visibility.Collapsed;
            _host.Children.Add(_box);
            Panel.Editing = this;
            _box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { Commit(true); e.Handled = true; }
                else if (e.Key == Key.Escape) { Commit(false); e.Handled = true; }
                else if (e.Key == Key.Up || e.Key == Key.Down) { var k = e.Key; Commit(true); Panel.Move(k == Key.Down ? 1 : -1); e.Handled = true; }
            };
            _box.LostKeyboardFocus += (_, __) => { if (_box != null) Commit(true); };
            _box.Dispatcher.BeginInvoke(new Action(() => { _box?.Focus(); Keyboard.Focus(_box); _box?.SelectAll(); }), DispatcherPriority.Input);
        }

        private void Commit(bool save)
        {
            if (_box == null) return;
            var box = _box;
            _box = null;
            if (save && box.Text != (_get() ?? "")) { _set(box.Text.Trim()); }
            _host.Children.Remove(box);
            _value.Visibility = Visibility.Visible;
            Panel.Editing = null;
            LauncherWindow.Instance.FocusWindow();
            if (save) Changed(); else Refresh();
        }

        public override void Detach() { if (_box != null) Commit(false); }
    }

    public class HotkeyRow : FormRow
    {
        private readonly Func<string> _get;
        private readonly Action<string> _set;
        private TextBlock _value;
        public HotkeyRow(string label, Func<string> get, Action<string> set, string desc = null) { Label = label; _get = get; _set = set; Description = desc; }

        protected override FrameworkElement BuildValue() { _value = Theme.Label("", Panel.FontSize * 0.9); return _value; }

        public override void Refresh()
        {
            if (_value == null) return;
            _value.Text = Panel?.Capturing == this ? "Нажмите сочетание… (Esc — отмена, Backspace — убрать)" : (string.IsNullOrEmpty(_get()) ? "не задано" : _get());
        }

        protected override void ApplyForeground(Brush fg) { base.ApplyForeground(fg); if (_value != null) _value.Foreground = Focused ? fg : Theme.SubText; }

        public override bool Handle(Nav n)
        {
            if (n != Nav.Accept) return false;
            SoundService.Play(UiSound.Select);
            Panel.Capturing = this;
            HotkeyService.UnregisterAll();
            Refresh();
            return true;
        }

        public override bool PreviewKey(KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { End(); return true; }
            if (key == Key.Back) { _set(""); End(); Changed(); return true; }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return true;
            var mods = Keyboard.Modifiers;
            if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) mods |= ModifierKeys.Windows;
            _set(HotkeyService.Format(mods, key));
            End();
            Changed();
            return true;
        }

        private void End()
        {
            Panel.Capturing = null;
            App.RegisterHotkeys();
            Refresh();
        }
    }

    public class ComboRow : FormRow
    {
        private readonly Func<uint> _get;
        private readonly Action<uint> _set;
        private TextBlock _value;
        private uint _union;
        private DateTime _firstDown;
        private DispatcherTimer _timeout;

        public ComboRow(string label, Func<uint> get, Action<uint> set, string desc = null) { Label = label; _get = get; _set = set; Description = desc; }

        protected override FrameworkElement BuildValue() { _value = Theme.Label("", Panel.FontSize * 0.9); return _value; }

        public override void Refresh()
        {
            if (_value == null) return;
            _value.Text = Panel?.Capturing == this
                ? (_union == 0 ? "Зажмите кнопки на геймпаде и отпустите…" : XInput.Describe(_union))
                : XInput.Describe(_get());
        }

        protected override void ApplyForeground(Brush fg) { base.ApplyForeground(fg); if (_value != null) _value.Foreground = Focused ? fg : Theme.SubText; }

        public override bool Handle(Nav n)
        {
            if (n != Nav.Accept) return false;
            SoundService.Play(UiSound.Select);
            _union = 0;
            Panel.Capturing = this;
            GamepadService.SuppressCombo = true;
            GamepadService.Raw += OnRaw;
            _timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            _timeout.Tick += (_, __) => End(false);
            _timeout.Start();
            Refresh();
            return true;
        }

        private void OnRaw(uint buttons, XInput.XINPUT_GAMEPAD g)
        {
            if (buttons != 0)
            {
                if (_union == 0) _firstDown = DateTime.Now;
                if ((buttons | _union) != _union) { _union |= buttons; Refresh(); }
            }
            else if (_union != 0)
            {
                bool ok = (DateTime.Now - _firstDown).TotalSeconds >= 0.3;
                if (ok) { _set(_union); End(true); }
                else { _union = 0; Refresh(); }
            }
        }

        public override bool PreviewKey(KeyEventArgs e)
        {
            if (e.Key == Key.Escape) End(false);
            return true;
        }

        private void End(bool changed)
        {
            GamepadService.Raw -= OnRaw;
            GamepadService.SuppressCombo = false;
            _timeout?.Stop();
            Panel.Capturing = null;
            // Пусть отпущенные кнопки не сработают как навигация.
            LauncherWindow.Instance.SuppressGamepadFor(400);
            if (changed) Changed(); else Refresh();
        }

        public override void Detach() { if (Panel?.Capturing == this) End(false); }
    }
}
