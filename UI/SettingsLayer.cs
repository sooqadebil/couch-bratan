using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using CouchBratan.Core;
using CouchBratan.Native;
using CouchBratan.Services;
using Microsoft.Win32;

namespace CouchBratan.UI
{
    public class SettingsLayer : Layer
    {
        private static readonly (string key, string title, string glyph)[] Sections =
        {
            ("display", "Экраны", ""),
            ("audio", "Звук", ""),
            ("control", "Управление", ""),
            ("appearance", "Внешний вид", ""),
            ("home", "Главный экран", ""),
            ("library", "Библиотека и обложки", ""),
            ("launch", "Запуск игр", ""),
            ("browser", "Сайты и браузер", ""),
            ("power", "Питание и система", ""),
            ("about", "О программе", ""),
        };

        private static AppSettings S => AppSettings.Current;
        private static LauncherWindow W => LauncherWindow.Instance;

        private readonly FormPanel _form = new FormPanel { RowHeight = 64, FontSize = 23 };
        private readonly StackPanel _sectionList = new StackPanel();
        private readonly List<Border> _sectionItems = new List<Border>();
        private readonly TextBlock _sectionTitle;
        private readonly TextBlock _desc;
        private readonly Border _card;
        private int _section;
        private bool _inSections = true;
        private readonly DispatcherTimer _saveDelay;
        private string _pendingKind;

        // Состояние настроек на момент входа в раздел: с ним сравниваем, есть ли несохранённые изменения
        private string _baseline;
        private bool _rebuilding;
        private bool _asking;

        private List<DisplayTarget> _targets = new List<DisplayTarget>();
        private List<AudioDevice> _outputs = new List<AudioDevice>();
        private List<DisplayModeInfo> _tvModes = new List<DisplayModeInfo>();

        public SettingsLayer(string section = null)
        {
            _section = Math.Max(0, Array.FindIndex(Sections, s => s.key == section));
            Children.Add(new Rectangle { Fill = Theme.Overlay });

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(430) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var left = new DockPanel { Margin = new Thickness(0, 0, 30, 0) };
            var head = Theme.Label("Настройки", 44, Theme.Text, FontWeights.Bold);
            head.Margin = new Thickness(22, 0, 0, 26);
            DockPanel.SetDock(head, Dock.Top);
            left.Children.Add(head);
            var hint = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 16, 0, 0) };
            void HintItem(string text, params string[] keys)
            {
                foreach (var k in keys)
                {
                    var g = ButtonGlyph.Create(k, 30);
                    g.Margin = new Thickness(0, 0, 6, 0);
                    hint.Children.Add(g);
                }
                var t = Theme.Label(text, 18, Theme.SubText);
                t.VerticalAlignment = VerticalAlignment.Center;
                t.Margin = new Thickness(4, 0, 26, 0);
                hint.Children.Add(t);
            }
            HintItem("Разделы", "LB", "RB");
            HintItem("Назад", "B");
            DockPanel.SetDock(hint, Dock.Bottom);
            left.Children.Add(hint);
            for (int i = 0; i < Sections.Length; i++)
            {
                int idx = i;
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(Theme.Glyph(Sections[i].glyph, 22));
                var t = Theme.Label(Sections[i].title, 24);
                t.Margin = new Thickness(18, 0, 0, 0);
                t.VerticalAlignment = VerticalAlignment.Center;
                sp.Children.Add(t);
                var b = new Border { Child = sp, CornerRadius = new CornerRadius(14), Padding = new Thickness(22, 14, 22, 14), Margin = new Thickness(0, 2, 0, 2), Cursor = Cursors.Hand };
                b.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    if (idx == _section) { _inSections = false; UpdatePane(); return; }
                    LeaveSection(() => { SelectSection(idx); _inSections = false; UpdatePane(); });
                };
                _sectionItems.Add(b);
                _sectionList.Children.Add(b);
            }
            left.Children.Add(_sectionList);
            grid.Children.Add(left);

            var right = new Grid();
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _sectionTitle = Theme.Label("", 34, Theme.Text, FontWeights.SemiBold);
            _sectionTitle.Margin = new Thickness(26, 6, 0, 18);
            right.Children.Add(_sectionTitle);
            Grid.SetRow(_form, 1);
            right.Children.Add(_form);
            _desc = Theme.Label("", 20, Theme.SubText);
            _desc.TextWrapping = TextWrapping.Wrap;
            _desc.TextTrimming = TextTrimming.None;
            _desc.Margin = new Thickness(26, 16, 26, 0);
            _desc.MinHeight = 56;
            Grid.SetRow(_desc, 2);
            right.Children.Add(_desc);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);

            _card = new Border
            {
                Background = Theme.Panel,
                CornerRadius = new CornerRadius(34),
                Padding = new Thickness(40, 44, 40, 36),
                Margin = new Thickness(70, 50, 70, 50),
                Child = grid,
                Effect = new DropShadowEffect { BlurRadius = 70, ShadowDepth = 12, Opacity = 0.5 },
                Opacity = 0,
            };
            _card.MouseLeftButtonUp += (_, e) => e.Handled = true;
            Children.Add(_card);

            _form.FocusChanged += r => _desc.Text = r?.Description ?? "";
            _form.ValueChanged += OnValueChanged;
            _form.MouseEnter += (_, __) => { if (W.MouseRecentlyMoved && _inSections) { _inSections = false; UpdatePane(); } };
            _sectionList.MouseEnter += (_, __) => { if (W.MouseRecentlyMoved && !_inSections) { _inSections = true; UpdatePane(); } };

            _saveDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _saveDelay.Tick += (_, __) => { _saveDelay.Stop(); ApplyPending(); };

            _baseline = Snapshot();
            SelectSection(_section);
            UpdatePane();
        }

        public override void OnShown() => Theme.AnimateTo(_card, OpacityProperty, 1, 200);

        public override void OnClosed()
        {
            if (_saveDelay.IsEnabled) { _saveDelay.Stop(); ApplyPending(false); }
            // Закрыли не через нас (например, включился консольный режим) — неподтверждённое не оставляем
            if (!_rebuilding && Dirty) Revert();
        }

        // ================= сохранение по подтверждению =================

        private static string Snapshot() => System.Text.Json.JsonSerializer.Serialize(S, JsonStore.Options);
        private bool Dirty => Snapshot() != _baseline;

        /// <summary>Уйти из раздела: если что-то поменяли — спросить, сохранить ли.</summary>
        private void LeaveSection(Action then)
        {
            if (_saveDelay.IsEnabled) { _saveDelay.Stop(); ApplyPending(false); }
            if (!Dirty) { then(); return; }
            if (_asking) return;
            _asking = true;
            string title = Sections[_section].title;
            bool appearance = Sections[_section].key == "appearance";
            var d = new DialogLayer("Сохранить изменения?", $"Вы изменили настройки в разделе «{title}».", 700);
            d.Form.SetRows(new FormRow[]
            {
                new ButtonRow("Сохранить", () => { d.Close(); Commit(); then(); }, icon: ""),
                new ButtonRow("Не сохранять", () =>
                {
                    d.Close();
                    Revert();
                    // Тема могла поменяться вживую — перерисуем настройки в прежнем виде
                    if (appearance && W.TopLayer == this) { then(); if (W.TopLayer == this) Rebuild(); }
                    else then();
                }, icon: "") { Danger = true },
                new ButtonRow("Отмена", d.Close, icon: ""),
            }, 0);
            d.Closed += () => _asking = false;
            W.ShowLayer(d);
        }

        private void Commit()
        {
            AppSettings.Save();
            _baseline = Snapshot();
            W.Toast("Настройки сохранены");
        }

        private void Revert()
        {
            var old = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(_baseline, JsonStore.Options);
            AppSettings.Replace(old);
            _baseline = Snapshot();
            App.ApplySettings();
            W.ApplyAppearance();
        }

        /// <summary>Изменения, которые применяются сразу отдельной командой (сброс, импорт), — сразу и сохраняем.</summary>
        private void MarkSaved()
        {
            AppSettings.Save();
            _baseline = Snapshot();
        }

        // ================= навигация =================

        private void UpdatePane()
        {
            _form.Active = !_inSections;
            for (int i = 0; i < _sectionItems.Count; i++)
            {
                bool sel = i == _section;
                var b = _sectionItems[i];
                b.Background = sel ? (_inSections ? Theme.FocusBg : Theme.Row) : Brushes.Transparent;
                var fg = sel && _inSections ? Theme.FocusText : Theme.Text;
                foreach (var tb in ((StackPanel)b.Child).Children.OfType<TextBlock>()) tb.Foreground = fg;
            }
            _desc.Text = _inSections ? "" : (_form.Current?.Description ?? "");
        }

        private void SelectSection(int i, int focusRow = -1)
        {
            _section = Math.Clamp(i, 0, Sections.Length - 1);
            _sectionTitle.Text = Sections[_section].title;
            _form.SetRows(BuildRows(Sections[_section].key), focusRow);
            UpdatePane();
        }

        public override bool Handle(Nav n)
        {
            if (_form.Editing != null || _form.Capturing != null) return _form.Handle(n);
            if (n == Nav.PrevTab || n == Nav.NextTab)
            {
                int next = (_section + (n == Nav.NextTab ? 1 : -1) + Sections.Length) % Sections.Length;
                LeaveSection(() => { SelectSection(next); SoundService.Play(UiSound.Move); });
                return true;
            }
            if (n == Nav.Menu) { SoundService.Play(UiSound.Back); LeaveSection(Close); return true; }
            if (_inSections)
            {
                switch (n)
                {
                    case Nav.Up:
                        if (_section > 0) LeaveSection(() => { SelectSection(_section - 1); SoundService.Play(UiSound.Move); GamepadService.Pulse(); });
                        return true;
                    case Nav.Down:
                        if (_section < Sections.Length - 1) LeaveSection(() => { SelectSection(_section + 1); SoundService.Play(UiSound.Move); GamepadService.Pulse(); });
                        return true;
                    case Nav.Right:
                    case Nav.Accept:
                        if (_form.Current != null) { _inSections = false; UpdatePane(); SoundService.Play(UiSound.Move); }
                        return true;
                    case Nav.Back: SoundService.Play(UiSound.Back); LeaveSection(Close); return true;
                }
                return true;
            }
            if (n == Nav.Back) { _inSections = true; UpdatePane(); SoundService.Play(UiSound.Back); return true; }
            if (_form.Handle(n)) return true;
            if (n == Nav.Left) { _inSections = true; UpdatePane(); SoundService.Play(UiSound.Move); return true; }
            return true;
        }

        public override bool PreviewKey(KeyEventArgs e) => _form.PreviewKey(e);
        public override bool CapturingInput => _form.Capturing is ComboRow;

        // ================= сохранение =================

        private void OnValueChanged(FormRow row)
        {
            // На диск не пишем: сохранение — только после подтверждения при выходе из раздела.
            // Применяем вживую, чтобы сразу было видно результат.
            _pendingKind = Sections[_section].key;
            _saveDelay.Stop();
            _saveDelay.Start();
        }

        private void ApplyPending(bool rebuild = true)
        {
            var kind = _pendingKind;
            _pendingKind = null;
            App.ApplySettings();
            if (kind == "appearance" || kind == "home")
            {
                W.ApplyAppearance();
                if (kind == "appearance" && rebuild) Rebuild();
            }
        }

        /// <summary>Перерисовать настройки после смены темы.</summary>
        private void Rebuild()
        {
            int section = _section;
            int row = _form.FocusIndex;
            bool inSections = _inSections;
            var w = W;
            _rebuilding = true;
            w.CloseLayer(this);
            var fresh = new SettingsLayer(Sections[section].key);
            fresh._baseline = _baseline;
            fresh._form.SetFocus(row, false);
            fresh._inSections = inSections;
            fresh.UpdatePane();
            w.ShowLayer(fresh);
            fresh._card.Opacity = 1;
        }

        private void Reset(string key, string title)
        {
            W.Confirm($"Сбросить «{title}»?", "Все параметры раздела вернутся к значениям по умолчанию.", "Сбросить", () =>
            {
                S.ResetSection(key);
                MarkSaved();
                App.ApplySettings();
                W.ApplyAppearance();
                SelectSection(_section);
                W.Toast("Раздел сброшен");
            }, true);
        }

        // ================= строки разделов =================

        private IEnumerable<FormRow> BuildRows(string key)
        {
            var rows = key switch
            {
                "display" => DisplayRows(),
                "audio" => AudioRows(),
                "control" => ControlRows(),
                "appearance" => AppearanceRows(),
                "home" => HomeRows(),
                "library" => LibraryRows(),
                "launch" => LaunchRows(),
                "browser" => BrowserRows(),
                "power" => PowerRows(),
                _ => AboutRows(),
            };
            if (key != "about")
            {
                var title = Sections.First(s => s.key == key).title;
                rows.Add(new HeaderRow(""));
                rows.Add(new ButtonRow("Сбросить раздел по умолчанию", () => Reset(key, title), icon: "") { Danger = true });
            }
            return rows;
        }

        private static Opt[] O(params (object v, string t)[] items) => items.Select(i => new Opt(i.v, i.t)).ToArray();

        private DisplayTarget Tv() => _targets.FirstOrDefault(t => t.Key == S.Display.TvKey) ?? _targets.FirstOrDefault(t => t.Name == S.Display.TvName);

        // ---------- Экраны ----------
        private List<FormRow> DisplayRows()
        {
            _targets = DisplayManager.GetTargets();
            var tv = Tv();
            _tvModes = tv != null && tv.Active ? DisplayManager.GetModes(tv.GdiName) : new List<DisplayModeInfo>();
            var d = S.Display;
            IList<Opt> TargetOpts() => _targets.Select(t => new Opt(t.Key, t.ToString())).ToList();
            IList<Opt> ResOpts()
            {
                var r = _tvModes.Select(m => (m.Width, m.Height)).Distinct().ToList();
                if (r.Count == 0) r = new List<(int, int)> { (3840, 2160), (2560, 1440), (1920, 1080), (1280, 720) };
                return r.Select(x => new Opt($"{x.Item1}x{x.Item2}", $"{x.Item1} × {x.Item2}" + (x.Item1 >= 3840 ? " (4K)" : ""))).ToList();
            }
            IList<Opt> HzOpts()
            {
                var hz = _tvModes.Where(m => m.Width == S.Display.TvWidth && m.Height == S.Display.TvHeight).Select(m => m.Hz).Distinct().OrderBy(x => x).ToList();
                if (hz.Count == 0) hz = new List<int> { 24, 30, 50, 60, 100, 120, 144 };
                if (!hz.Contains(S.Display.TvHz)) hz.Add(S.Display.TvHz);
                return hz.OrderBy(x => x).Select(x => new Opt(x, x + " Гц")).ToList();
            }
            string Status()
            {
                var t = Tv();
                if (t == null) return "Телевизор не выбран или не подключён.";
                var parts = new List<string> { $"ТВ: {t.DisplayName}" };
                if (t.Active)
                {
                    var m = DisplayManager.GetCurrentMode(t.GdiName);
                    if (m.HasValue) parts.Add(m.Value.ToString());
                    var sc = DisplayManager.GetScale(t);
                    if (sc.HasValue) parts.Add($"масштаб {sc.Value.current}%");
                    var hdr = DisplayManager.GetHdr(t);
                    if (hdr.HasValue) parts.Add(hdr.Value.supported ? (hdr.Value.enabled ? "HDR вкл" : "HDR выкл") : "HDR не поддерживается");
                    if (hdr.HasValue && hdr.Value.bits > 0) parts.Add($"{hdr.Value.bits} бит на канал");
                }
                else parts.Add(t.Available ? "подключён, сейчас не используется" : "нет сигнала");
                return string.Join(" · ", parts);
            }

            return new List<FormRow>
            {
                new InfoRow(Status),
                new ChoiceRow("Дисплей ТВ", TargetOpts, () => d.TvKey, v =>
                {
                    var t = _targets.First(x => x.Key == (string)v);
                    d.TvKey = t.Key; d.TvName = t.DisplayName;
                    _tvModes = t.Active ? DisplayManager.GetModes(t.GdiName) : new List<DisplayModeInfo>();
                }, "Экран, на который переключается консольный режим"),
                new ChoiceRow("Дисплей обычного режима", TargetOpts, () => d.MonitorKey, v =>
                {
                    var t = _targets.First(x => x.Key == (string)v);
                    d.MonitorKey = t.Key; d.MonitorName = t.DisplayName;
                }, "Монитор, который возвращается после выхода из консольного режима (если не удалось восстановить прежнюю схему)"),
                new ChoiceRow("Монитор в консольном режиме", O(("off", "Отключать"), ("extend", "Оставить вторым экраном"), ("clone", "Дублировать")),
                    () => d.MonitorBehavior, v => d.MonitorBehavior = (string)v,
                    "«Отключать» — работает только телевизор, как у консоли. При дублировании разрешение ТВ не меняется."),
                new ChoiceRow("Экраны после выхода", O(("monitor", "Только монитор (ТВ отключается)"), ("restore", "Как было до входа")), () => d.ExitDisplays, v => d.ExitDisplays = (string)v,
                    "«Только монитор» — после выхода из консольного режима ТВ отключается от компьютера и не расширяет на себя рабочий стол. «Как было до входа» — вернуть ту схему экранов, что была перед входом."),
                new ChoiceRow("Разрешение ТВ", ResOpts, () => $"{d.TvWidth}x{d.TvHeight}", v =>
                {
                    var p = ((string)v).Split('x');
                    d.TvWidth = int.Parse(p[0]); d.TvHeight = int.Parse(p[1]);
                    var hz = _tvModes.Where(m => m.Width == d.TvWidth && m.Height == d.TvHeight).Select(m => m.Hz).ToList();
                    if (hz.Count > 0 && !hz.Contains(d.TvHz)) d.TvHz = hz.Contains(60) ? 60 : hz.Max();
                }, _tvModes.Count == 0 ? "Список режимов появится, когда ТВ включён и используется Windows. Пока показаны стандартные варианты." : "Разрешение, которое ставится при входе в консольный режим"),
                new ChoiceRow("Частота ТВ", HzOpts, () => d.TvHz, v => d.TvHz = (int)v, "Частота обновления. По умолчанию 60 Гц; 120 Гц нужен HDMI 2.1 у ТВ и кабеля."),
                new ChoiceRow("Масштаб интерфейса Windows на ТВ", DisplayManager.DpiValues.Where(x => x <= 350).Select(x => new Opt(x, x + "%")).ToList(),
                    () => d.TvScale, v => d.TvScale = (int)v, "Чтобы текст Windows и игр было видно с дивана. Для 4K обычно 200–250%."),
                new ChoiceRow("HDR на ТВ", O(("keep", "Не трогать"), ("on", "Включать"), ("off", "Выключать")), () => d.Hdr, v => d.Hdr = (string)v,
                    "Включать или выключать HDR Windows при входе. При выходе вернётся как было."),
                new InfoRow("Глубина цвета (8/10/12 бит) Windows менять не даёт — она настраивается в панели управления NVIDIA: «Изменение разрешения» → «Глубина цвета выхода». Текущее значение видно в строке состояния выше."),
                new SliderRow("Пауза после переключения экранов", 0, 10, 1, () => d.SwitchDelaySec, v => d.SwitchDelaySec = v, v => v + " с",
                    "Сколько ждать, пока ТВ «проснётся», прежде чем менять разрешение и звук"),
                new ToggleRow("Проверять ТВ перед переключением", () => d.CheckTvBeforeSwitch, v => d.CheckTvBeforeSwitch = v,
                    "Если ТВ выключен или не отдаёт сигнал — ничего не менять и показать сообщение"),
                new ButtonRow("Применить к ТВ сейчас", () => { _ = ConsoleMode.ReapplyTvSettingsAsync(); W.Toast("Применяю настройки экрана…"); }, icon: "",
                    desc: "Поставить выбранное разрешение, частоту, масштаб и HDR, не выходя из консольного режима") { Visible = () => ConsoleMode.Active },
                new ButtonRow("Тест переключения (10 секунд)", () =>
                {
                    if (ConsoleMode.Active) { W.Toast("Тест доступен вне консольного режима", true); return; }
                    W.Toast("Переключаю на ТВ на 10 секунд…");
                    _ = ConsoleMode.TestSwitchAsync(10, s => W.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (s == 0) { W.Toast("Тест завершён, экраны возвращены"); SelectSection(_section, _form.FocusIndex); }
                    })));
                }, icon: "", desc: "Включить только ТВ с выбранным режимом и через 10 секунд вернуть всё обратно"),
                new ButtonRow("Обновить список дисплеев", () => SelectSection(_section, _form.FocusIndex), icon: ""),
            };
        }

        // ---------- Звук ----------
        private List<FormRow> AudioRows()
        {
            _outputs = AudioManager.GetOutputs();
            var a = S.Audio;
            IList<Opt> Outs(bool auto)
            {
                var l = new List<Opt>();
                if (auto) l.Add(new Opt("", "Автоматически (HDMI телевизора)"));
                l.AddRange(_outputs.Select(o => new Opt(o.Id, o.Name)));
                return l;
            }
            return new List<FormRow>
            {
                new ChoiceRow("Звук в консольном режиме", () => Outs(true), () => a.ConsoleDeviceId ?? "", v =>
                {
                    a.ConsoleDeviceId = (string)v;
                    a.ConsoleDeviceName = _outputs.FirstOrDefault(o => o.Id == (string)v)?.Name ?? "";
                }, "Куда выводить звук на время консольного режима"),
                new ChoiceRow("Звук после выхода", O(("restore", "Вернуть как было"), ("device", "Конкретное устройство")), () => a.ExitMode, v => a.ExitMode = (string)v),
                new ChoiceRow("Устройство после выхода", () => Outs(false), () => a.ExitDeviceId ?? "", v =>
                {
                    a.ExitDeviceId = (string)v;
                    a.ExitDeviceName = _outputs.FirstOrDefault(o => o.Id == (string)v)?.Name ?? "";
                }) { Visible = () => a.ExitMode == "device" },
                new SliderRow("Громкость при входе", -5, 100, 5, () => a.VolumeOnEnter < 0 ? -5 : a.VolumeOnEnter, v => a.VolumeOnEnter = v < 0 ? -1 : v,
                    v => v < 0 ? "не менять" : v + "%", "Сразу выставить громкость при входе в режим. При выходе она вернётся."),
                new ToggleRow("Переключать и устройство связи", () => a.SwitchCommunications, v => a.SwitchCommunications = v,
                    "Голосовые чаты (Discord и т.п.) тоже будут звучать через ТВ"),
                new HeaderRow("Звуки интерфейса"),
                new ToggleRow("Звуки интерфейса", () => a.UiSounds, v => a.UiSounds = v, "Мягкие щелчки при навигации, как на Apple TV"),
                new SliderRow("Громкость звуков интерфейса", 0, 100, 5, () => a.UiSoundVolume, v => a.UiSoundVolume = v, v => v + "%") { Visible = () => a.UiSounds },
                new ChoiceRow("Набор звуков", O(("soft", "Мягкий"), ("clicks", "Щелчки"), ("confirm", "Только подтверждения")), () => a.SoundSet, v => a.SoundSet = (string)v) { Visible = () => a.UiSounds },
                new ButtonRow("Проверить звук", () => { SoundService.Play(UiSound.Move); W.Dispatcher.BeginInvoke(new Action(() => SoundService.Play(UiSound.Select)), DispatcherPriority.Background); }, icon: "") { Visible = () => a.UiSounds },
                new HeaderRow("Центр управления"),
                new ChoiceRow("Шаг громкости", O((1, "1%"), (2, "2%"), (5, "5%"), (10, "10%")), () => a.VolumeStep, v => a.VolumeStep = (int)v),
            };
        }

        // ---------- Управление ----------
        private List<FormRow> ControlRows()
        {
            var c = S.Control;
            IList<Opt> Slots()
            {
                var l = new List<Opt> { new Opt(-1, "Первый подключённый") };
                for (int i = 0; i < 4; i++)
                {
                    bool on = false;
                    try { on = XInput.GetState(i, out _) == 0; } catch { }
                    l.Add(new Opt(i, $"Слот {i + 1}" + (on ? " (подключён)" : "")));
                }
                return l;
            }
            return new List<FormRow>
            {
                new ComboRow("Комбинация входа и выхода", () => c.ToggleCombo, v => c.ToggleCombo = v,
                    "Зажмите кнопки на геймпаде, удерживайте и отпустите. Работает всегда, даже когда лаунчер скрыт. Например, Back + Start или кнопка на задней панели."),
                new SliderRow("Удержание комбинации", 3, 30, 1, () => (int)Math.Round(c.ComboHoldSec * 10), v => c.ComboHoldSec = v / 10.0, v => (v / 10.0).ToString("0.0") + " с",
                    "Сколько держать комбинацию, чтобы она сработала (защита от случайных нажатий в играх)"),
                new HotkeyRow("Горячая клавиша входа и выхода", () => c.ToggleHotkey, v => c.ToggleHotkey = v,
                    "Её же можно назначить на дополнительную кнопку Vader 4 Pro в Flydigi Space Station"),
                new HotkeyRow("Аварийная клавиша", () => c.EmergencyHotkey, v => c.EmergencyHotkey = v,
                    "Немедленно вернуть всё на монитор — если что-то пошло не так и экрана не видно"),
                new HeaderRow("Закрыть игру"),
                new ComboRow("Закрыть игру (Alt+F4)", () => c.CloseCombo, v =>
                {
                    if (v == c.ToggleCombo) { W.Toast("Эта комбинация уже занята входом в консольный режим", true); return; }
                    c.CloseCombo = v;
                }, "Зажмите кнопки на геймпаде и отпустите. При удержании этой комбинации активному окну (игре) отправляется Alt+F4. Работает всегда, кроме окна лаунчера, рабочего стола и панели задач."),
                new SliderRow("Удержание для закрытия", 3, 30, 1, () => (int)Math.Round(c.CloseComboHoldSec * 10), v => c.CloseComboHoldSec = v / 10.0, v => (v / 10.0).ToString("0.0") + " с",
                    "Сколько держать комбинацию, чтобы игра закрылась. Защита от случайного нажатия посреди игры.") { Visible = () => c.CloseCombo != 0 },
                new ButtonRow("Отключить закрытие игры", () => { c.CloseCombo = 0; _form.NotifyChanged(_form.Current); _form.RefreshVisibility(); _form.RefreshValues(); }, icon: "") { Visible = () => c.CloseCombo != 0 },
                new HeaderRow("Кнопки и стики"),
                new ChoiceRow("Раскладка кнопок", O(("xbox", "Xbox: A — выбрать, B — назад"), ("nintendo", "Nintendo: B — выбрать, A — назад")), () => c.Layout, v => c.Layout = (string)v),
                new ToggleRow("Навигация левым стиком", () => c.StickNavigation, v => c.StickNavigation = v, "Помимо крестовины. Правый стик даёт эффект параллакса на плитке."),
                new SliderRow("Мёртвая зона стика", 5, 50, 5, () => c.StickDeadzone, v => c.StickDeadzone = v, v => v + "%", "Насколько отклонить стик, чтобы сдвинуть выбор") { Visible = () => c.StickNavigation },
                new ChoiceRow("Скорость повтора", O(("slow", "Медленно"), ("medium", "Средне"), ("fast", "Быстро")), () => c.RepeatSpeed, v => c.RepeatSpeed = (string)v,
                    "Как быстро бежит выбор, если держать направление"),
                new SliderRow("Задержка перед повтором", 200, 800, 50, () => c.RepeatDelayMs, v => c.RepeatDelayMs = v, v => v + " мс"),
                new SliderRow("Долгое нажатие A", 5, 20, 1, () => (int)Math.Round(c.LongPressSec * 10), v => c.LongPressSec = v / 10.0, v => (v / 10.0).ToString("0.0") + " с",
                    "Долгое нажатие на плитке открывает меню действий (как на iOS)"),
                new ChoiceRow("Вибрация при навигации", O(("off", "Выключена"), ("light", "Слабая"), ("medium", "Средняя")), () => c.Vibration, v => { c.Vibration = (string)v; GamepadService.Pulse(); }),
                new ChoiceRow("Активный геймпад", Slots, () => c.GamepadSlot, v => c.GamepadSlot = (int)v),
                new ButtonRow("Проверка геймпада", () => W.ShowLayer(new GamepadTestLayer()), icon: "", desc: "Показывает нажатия кнопок, положение стиков и курков, заряд"),
                new InfoRow("Клавиатура: стрелки — навигация, Enter — выбрать, Esc — назад, E — действия с плиткой, N — добавить, S или F2 — настройки, Tab или F3 — центр управления, Q/W — разделы, Delete — удалить плитку."),
            };
        }

        // ---------- Внешний вид ----------
        private List<FormRow> AppearanceRows()
        {
            var a = S.Appearance;
            IList<Opt> Fonts()
            {
                var names = Fonts_All();
                return names.Select(n => new Opt(n, n)).ToList();
            }
            return new List<FormRow>
            {
                new ChoiceRow("Тема", O(("dark", "Тёмная"), ("light", "Светлая"), ("auto", "Авто: тёмная с 19:00 до 7:00")), () => a.Theme, v => a.Theme = (string)v),
                new ChoiceRow("Акцентный цвет", Theme.Palette.Select(p => new Opt(p.hex, p.name)).ToList(), () => a.Accent?.ToUpperInvariant(), v => a.Accent = (string)v,
                    "Цвет выделения в меню и настройках") { Swatch = Dialogs.SwatchBrush },
                new TextRow("Свой цвет (HEX)", () => a.Accent, v => { if (v.StartsWith("#") && (v.Length == 7 || v.Length == 9)) a.Accent = v.ToUpperInvariant(); else W.Toast("Нужен формат #RRGGBB", true); },
                    "Например #FF9F0A"),
                new HeaderRow("Плитки"),
                new ChoiceRow("Размер плиток", O(("small", "Маленькие"), ("medium", "Средние"), ("large", "Крупные")), () => a.TileSize, v => a.TileSize = (string)v, "Чем меньше, тем больше воздуха между плитками"),
                new SliderRow("Плиток в ряду", 3, 8, 1, () => a.TilesPerRow, v => a.TilesPerRow = v),
                new ChoiceRow("Форма плиток", O(("wide", "Широкая 16:9"), ("portrait", "Вертикальная 2:3"), ("square", "Квадрат")), () => a.TileShape, v => a.TileShape = (string)v,
                    "После смены формы обновите обложки (Библиотека → Обновить все обложки), чтобы подобрались картинки нужных пропорций"),
                new SliderRow("Скругление углов", 0, 40, 2, () => a.CornerRadius, v => a.CornerRadius = v, v => v + " px"),
                new ChoiceRow("Подписи под плитками", O(("focused", "Только у выбранной"), ("always", "Всегда"), ("never", "Никогда")), () => a.Labels, v => a.Labels = (string)v),
                new SliderRow("Увеличение выбранной плитки", 100, 125, 1, () => a.FocusScale, v => a.FocusScale = v, v => v + "%"),
                new ToggleRow("Эффект параллакса", () => a.Parallax, v => a.Parallax = v, "Плитка слегка «наклоняется» при движении стика или мыши"),
                new ToggleRow("Блик на выбранной плитке", () => a.Gloss, v => a.Gloss = v),
                new HeaderRow("Баннер и фон"),
                new ToggleRow("Баннер сверху", () => a.Banner, v => a.Banner = v, "Крупная картинка и логотип выбранной игры"),
                new SliderRow("Высота баннера", 30, 60, 5, () => a.BannerHeightPct, v => a.BannerHeightPct = v, v => v + "% экрана") { Visible = () => a.Banner },
                new ChoiceRow("Фон", O(("blur", "Размытая обложка"), ("cover", "Обложка выбранной игры"), ("solid", "Однотонный"), ("image", "Своя картинка")), () => a.Background, v => a.Background = (string)v),
                new TextRow("Картинка фона", () => a.BackgroundImagePath, v => a.BackgroundImagePath = v) { Visible = () => a.Background == "image" },
                new ButtonRow("Выбрать картинку фона…", () =>
                {
                    var dlg = new OpenFileDialog { Filter = "Картинки|*.png;*.jpg;*.jpeg;*.bmp|Все файлы|*.*" };
                    W.ShowMouseCursor();
                    if (dlg.ShowDialog(W) == true) { a.BackgroundImagePath = dlg.FileName; _form.NotifyChanged(_form.Current); }
                }, icon: "") { Visible = () => a.Background == "image" },
                new SliderRow("Сила размытия", 0, 100, 5, () => a.Blur, v => a.Blur = v) { Visible = () => a.Background == "blur" },
                new SliderRow("Затемнение фона", 0, 90, 5, () => a.Dim, v => a.Dim = v, v => v + "%"),
                new HeaderRow("Прочее"),
                new ChoiceRow("Скорость анимаций", O(("slow", "Медленно"), ("normal", "Нормально"), ("fast", "Быстро"), ("off", "Без анимаций")), () => a.AnimSpeed, v => a.AnimSpeed = (string)v),
                new SliderRow("Масштаб интерфейса лаунчера", 75, 150, 5, () => a.UiScale, v => a.UiScale = v, v => v + "%", "Дополнительно к масштабу Windows"),
                new ChoiceRow("Шрифт", Fonts, () => a.FontFamily, v => a.FontFamily = (string)v),
                new ChoiceRow("Скрывать курсор без движения", O((0, "Никогда"), (1, "Через 1 с"), (3, "Через 3 с"), (5, "Через 5 с"), (10, "Через 10 с")), () => a.CursorHideSec, v => a.CursorHideSec = (int)v),
            };
        }

        private static List<string> _fonts;
        private static List<string> Fonts_All()
        {
            if (_fonts != null) return _fonts;
            var preferred = new[] { "Segoe UI Variable Display", "Segoe UI", "Bahnschrift", "Arial", "Calibri", "Verdana", "Tahoma", "Trebuchet MS", "Georgia", "Consolas" };
            var installed = System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(n => n).ToList();
            _fonts = preferred.Where(p => installed.Contains(p) || p == "Segoe UI Variable Display").Concat(installed.Where(i => !preferred.Contains(i))).ToList();
            return _fonts;
        }

        // ---------- Главный экран ----------
        private List<FormRow> HomeRows()
        {
            var h = S.Home;
            var names = new Dictionary<string, string> { ["recent"] = "Недавние", ["games"] = "Игры", ["sites"] = "Приложения и сайты", ["favorites"] = "Избранное" };
            var sectionOpts = names.Select(kv => new Opt(kv.Key, kv.Value)).ToList();
            FormRow Position(int i) => new ChoiceRow($"Раздел №{i + 1}", sectionOpts, () => h.SectionOrder[i], v =>
            {
                var key = (string)v;
                int j = h.SectionOrder.IndexOf(key);
                if (j >= 0) (h.SectionOrder[i], h.SectionOrder[j]) = (h.SectionOrder[j], h.SectionOrder[i]);
            }, "Порядок разделов сверху вниз. Выбор раздела меняет его местами с тем, что стоял здесь.");

            var rows = new List<FormRow>
            {
                new HeaderRow("Разделы"),
                new ToggleRow("Раздел «Недавние»", () => h.ShowRecent, v => h.ShowRecent = v),
                new SliderRow("Игр в «Недавних»", 3, 15, 1, () => h.RecentCount, v => h.RecentCount = v) { Visible = () => h.ShowRecent },
                new ToggleRow("Раздел «Избранное»", () => h.ShowFavorites, v => h.ShowFavorites = v, "Отметить игру: меню плитки → В избранное"),
            };
            for (int i = 0; i < 4; i++) rows.Add(Position(i));
            rows.AddRange(new FormRow[]
            {
                new ChoiceRow("Сортировка", O(("manual", "Вручную"), ("alpha", "По алфавиту"), ("lastplayed", "По последнему запуску"), ("added", "По дате добавления")), () => h.Sort, v => h.Sort = (string)v,
                    "При сортировке «Вручную» плитки можно перемещать: меню плитки → Переместить"),
                new ButtonRow("Скрытые плитки", Dialogs.HiddenTiles, () => Library.Data.Items.Count(i => i.Hidden).ToString(), icon: ""),
                new HeaderRow("Верхняя панель"),
                new ToggleRow("Часы", () => h.ShowClock, v => h.ShowClock = v),
                new ChoiceRow("Формат времени", O((true, "24 часа"), (false, "12 часов")), () => h.Clock24, v => h.Clock24 = (bool)v) { Visible = () => h.ShowClock },
                new ToggleRow("Секунды", () => h.ClockSeconds, v => h.ClockSeconds = v) { Visible = () => h.ShowClock },
                new ToggleRow("Дата", () => h.ShowDate, v => h.ShowDate = v),
                new ToggleRow("Геймпад и заряд", () => h.ShowBattery, v => h.ShowBattery = v),
                new ToggleRow("Статус сети", () => h.ShowNetwork, v => h.ShowNetwork = v),
                new TextRow("Приветствие", () => h.Greeting, v => h.Greeting = v, "Текст в левом верхнем углу, например «Диван братана»") { Placeholder = "нет" },
            });
            return rows;
        }

        // ---------- Библиотека ----------
        private List<FormRow> LibraryRows()
        {
            var l = S.Library;
            return new List<FormRow>
            {
                new HeaderRow("SteamGridDB"),
                new TextRow("API-ключ SteamGridDB", () => l.SgdbKey, v => l.SgdbKey = v,
                    "Бесплатный ключ: steamgriddb.com → войти через Steam → Preferences → API. Без ключа для игр Steam берутся официальные картинки Steam.") { Secret = true },
                new ButtonRow("Проверить ключ", async () =>
                {
                    W.Toast("Проверяю…");
                    var (ok, msg) = await ArtService.CheckKeyAsync(l.SgdbKey);
                    W.Toast(msg, !ok);
                }, icon: ""),
                new ToggleRow("Загружать оформление автоматически", () => l.AutoArt, v => l.AutoArt = v, "Обложка, фон и логотип при добавлении игры"),
                new ChoiceRow("Стиль обложек", O(("official", "Официальные (Steam)"), ("alternate", "Альтернативные"), ("minimal", "Минимализм"), ("any", "Любые")), () => l.SgdbStyle, v => l.SgdbStyle = (string)v,
                    "«Официальные» — картинки из Steam, для остальных игр — SteamGridDB. Другие стили берутся из SteamGridDB (нужен ключ)."),
                new ToggleRow("Скрывать NSFW и юмористические", () => l.HideNsfw, v => l.HideNsfw = v),
                new ChoiceRow("Если обложка не найдена", O(("icon", "Значок игры на цветном фоне"), ("text", "Название текстом")), () => l.Fallback, v => l.Fallback = (string)v),
                new ButtonRow("Обновить все обложки", () =>
                {
                    W.Confirm("Обновить все обложки?", "Оформление всех игр загрузится заново. Свои картинки тоже будут заменены.", "Обновить", () =>
                    {
                        var games = Library.Games.ToList();
                        foreach (var g in games) { g.Cover = ""; g.Hero = ""; g.Logo = ""; }
                        ImageCache.Clear();
                        Dialogs.FetchAll(games);
                        W.Toast($"Загружаю оформление для {games.Count} игр…");
                    });
                }, icon: ""),
                new ButtonRow("Очистить кэш изображений", () =>
                {
                    W.Confirm("Очистить кэш?", "Удалятся неиспользуемые картинки. Обложки текущих игр останутся.", "Очистить", () =>
                    {
                        ArtService.ClearCache(false);
                        _form.RefreshValues();
                        W.Toast("Кэш очищен");
                    });
                }, () => $"{ArtService.CacheSize() / 1024.0 / 1024.0:0.0} МБ", icon: ""),
                new HeaderRow("Steam"),
                new TextRow("Папка Steam", () => string.IsNullOrEmpty(l.SteamPath) ? SteamLibrary.DetectPath() : l.SteamPath, v => l.SteamPath = v,
                    "Определяется автоматически. Укажите вручную, если Steam стоит в нестандартном месте."),
                new ButtonRow("Определить автоматически", () => { l.SteamPath = ""; _form.NotifyChanged(_form.Current); W.Toast("Steam: " + SteamLibrary.DetectPath()); }, icon: ""),
                new ChoiceRow("Новые игры Steam", O(("ask", "Спрашивать"), ("auto", "Добавлять автоматически"), ("off", "Не искать")), () => l.SteamScan, v => l.SteamScan = (string)v,
                    "Проверка установленных игр при открытии лаунчера"),
                new ButtonRow("Импорт из Steam", () => Dialogs.SteamImport(SteamLibrary.InstalledGames(), false), icon: ""),
                new HeaderRow("Резервная копия"),
                new ButtonRow("Экспорт библиотеки", () =>
                {
                    var dlg = new SaveFileDialog { FileName = "couch-bratan-library.json", Filter = "JSON|*.json" };
                    W.ShowMouseCursor();
                    if (dlg.ShowDialog(W) == true) { JsonStore.Save(dlg.FileName, Library.Data); W.Toast("Библиотека сохранена"); }
                }, icon: ""),
                new ButtonRow("Импорт библиотеки", () =>
                {
                    var dlg = new OpenFileDialog { Filter = "JSON|*.json" };
                    W.ShowMouseCursor();
                    if (dlg.ShowDialog(W) != true) return;
                    W.Confirm("Заменить библиотеку?", "Текущий список игр и сайтов будет заменён содержимым файла.", "Заменить", () =>
                    {
                        var data = JsonStore.Load<LibraryData>(dlg.FileName);
                        Library.Data.Items = data.Items ?? new List<LibraryItem>();
                        Library.Data.SeenSteamApps = data.SeenSteamApps ?? new List<int>();
                        Library.Save();
                        W.Toast($"Загружено: {Library.Data.Items.Count}");
                    }, true);
                }, icon: ""),
            };
        }

        // ---------- Запуск игр ----------
        private List<FormRow> LaunchRows()
        {
            var l = S.Launch;
            return new List<FormRow>
            {
                new ChoiceRow("Лаунчер во время игры", O(("hide", "Скрывать"), ("minimize", "Сворачивать"), ("keep", "Оставлять в фоне")), () => l.LauncherOnGame, v => l.LauncherOnGame = (string)v),
                new ToggleRow("Возвращаться в лаунчер после игры", () => l.ReturnAfterGame, v => l.ReturnAfterGame = v),
                new ChoiceRow("Как понять, что игра закрылась", O(("folder", "Любой процесс из папки игры"), ("exe", "Только процесс exe"), ("manual", "Только указанный процесс")), () => l.DetectMode, v => l.DetectMode = (string)v,
                    "«Папка игры» надёжнее всего: ловит и лаунчеры, и саму игру. Процесс для конкретной игры задаётся в её настройках."),
                new ChoiceRow("Запуск игр Steam", O(("uri", "Через steam:// (рекомендуется)"), ("exe", "Через steam.exe -applaunch")), () => l.SteamLaunch, v => l.SteamLaunch = (string)v),
                new ToggleRow("Запускать Steam заранее", () => l.PreStartSteam, v => l.PreStartSteam = v, "При входе в консольный режим тихо запустить Steam, чтобы игры стартовали быстрее"),
                new ToggleRow("Экран загрузки", () => l.LoadingScreen, v => l.LoadingScreen = v, "Фон и логотип игры, пока она запускается"),
                new SliderRow("Ждать запуска игры", 10, 180, 5, () => l.LaunchTimeoutSec, v => l.LaunchTimeoutSec = v, v => v + " с",
                    "Если за это время процесс игры не появится, лаунчер вернётся на экран"),
                new ToggleRow("Не давать ПК уснуть во время игры", () => l.KeepAwake, v => l.KeepAwake = v, "Полезно для игр, в которые играют только геймпадом"),
                new InfoRow("Настройки конкретной игры (аргументы, права администратора, процесс, свой режим экрана) — в меню плитки → «Изменить»."),
            };
        }

        // ---------- Браузер ----------
        private List<FormRow> BrowserRows()
        {
            var b = S.Browser;
            return new List<FormRow>
            {
                new ChoiceRow("Браузер", O(("chrome", "Google Chrome"), ("edge", "Microsoft Edge"), ("default", "Браузер по умолчанию"), ("custom", "Другой (указать путь)")), () => b.Browser, v => b.Browser = (string)v,
                    "Браузер по умолчанию не поддерживает полноэкранный режим и отдельный профиль"),
                new TextRow("Путь к браузеру", () => b.CustomPath, v => b.CustomPath = v) { Visible = () => b.Browser == "custom" },
                new ButtonRow("Выбрать браузер…", () =>
                {
                    var dlg = new OpenFileDialog { Filter = "Программы|*.exe" };
                    W.ShowMouseCursor();
                    if (dlg.ShowDialog(W) == true) { b.CustomPath = dlg.FileName; _form.NotifyChanged(_form.Current); }
                }, icon: "") { Visible = () => b.Browser == "custom" },
                new ChoiceRow("Режим окна", O(("fullscreen", "Во весь экран (F11)"), ("kiosk", "Киоск (без интерфейса, выход Alt+F4)"), ("window", "Обычное окно")), () => b.Mode, v => b.Mode = (string)v,
                    "Если Chrome уже открыт с тем же профилем, режим может не примениться — включите отдельный профиль"),
                new ToggleRow("Отдельный профиль браузера", () => b.SeparateProfile, v => b.SeparateProfile = v,
                    "Свой профиль Chrome для лаунчера: войти в YouTube нужно будет один раз заново. Режимы окна применяются надёжнее."),
                new ToggleRow("Закрывать браузер при возврате", () => b.CloseOnReturn, v => b.CloseOnReturn = v,
                    "Когда вы вернулись в лаунчер, закрыть окно браузера, открытое им. Работает только с отдельным профилем.") { Visible = () => b.SeparateProfile },
                new ButtonRow("Добавить сайт", Dialogs.AddSite, icon: ""),
                new InfoRow(() => "Сайты в лаунчере: " + string.Join(", ", Library.Sites.Select(s => s.Name))),
            };
        }

        // ---------- Питание ----------
        private List<FormRow> PowerRows()
        {
            var p = S.Power;
            return new List<FormRow>
            {
                new HeaderRow("Меню питания"),
                new ToggleRow("Сон", () => p.MenuSleep, v => p.MenuSleep = v),
                new ToggleRow("Перезагрузка", () => p.MenuRestart, v => p.MenuRestart = v),
                new ToggleRow("Выключение", () => p.MenuShutdown, v => p.MenuShutdown = v),
                new ToggleRow("Гибернация", () => p.MenuHibernate, v => p.MenuHibernate = v),
                new ToggleRow("Выход из консольного режима", () => p.MenuExitMode, v => p.MenuExitMode = v),
                new ToggleRow("Спрашивать подтверждение", () => p.ConfirmPower, v => p.ConfirmPower = v),
                new HeaderRow("Простой"),
                new ChoiceRow("Заставка", O(("slideshow", "Слайд-шоу обложек"), ("dim", "Затемнение с часами"), ("off", "Выключена")), () => p.Screensaver, v => p.Screensaver = (string)v,
                    "Включается в лаунчере, если ничего не нажимать (во время игры не появляется)"),
                new SliderRow("Время до заставки", 1, 30, 1, () => p.ScreensaverMin, v => p.ScreensaverMin = v, v => v + " мин") { Visible = () => p.Screensaver != "off" },
                new ChoiceRow("Выключать ПК при простое", O((0, "Никогда"), (15, "Через 15 мин"), (30, "Через 30 мин"), (60, "Через 1 час"), (120, "Через 2 часа")), () => p.IdleShutdownMin, v => p.IdleShutdownMin = (int)v,
                    "Только в консольном режиме и не во время игры. Перед выключением будет 30-секундный отсчёт."),
                new HeaderRow("Система"),
                new ToggleRow("Скрывать панель задач", () => p.HideTaskbar, v => p.HideTaskbar = v, "В консольном режиме, чтобы она не выскакивала поверх игр"),
                new ToggleRow("Не беспокоить", () => p.SuppressNotifications, v => p.SuppressNotifications = v, "Отключать всплывающие уведомления Windows в консольном режиме"),
                new ChoiceRow("Автозапуск с Windows", O(("tray", "В трее"), ("console", "Сразу в консольный режим"), ("off", "Выключен")), () => p.Autostart, v => p.Autostart = (string)v),
                new ToggleRow("Возвращать экраны при закрытии или сбое", () => p.RestoreOnExitOrCrash, v => p.RestoreOnExitOrCrash = v,
                    "Если Couch Bratan закроется или упадёт в консольном режиме, при следующем запуске всё вернётся на монитор"),
            };
        }

        // ---------- О программе ----------
        private List<FormRow> AboutRows()
        {
            return new List<FormRow>
            {
                new InfoRow($"Couch Bratan {typeof(App).Assembly.GetName().Version?.ToString(3)} — консольный режим для ПК."),
                new InfoRow(() => $"Геймпад: {(GamepadService.Connected ? $"подключён (слот {GamepadService.Slot + 1})" : "не найден")} · Консольный режим: {(ConsoleMode.Active ? "включён" : "выключен")}"),
                new ButtonRow("Открыть папку настроек", () => Process.Start(new ProcessStartInfo(AppPaths.Root) { UseShellExecute = true }), () => AppPaths.Root, icon: ""),
                new ButtonRow("Открыть журнал", () => { if (File.Exists(Log.FilePath)) Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true }); }, icon: ""),
                new ToggleRow("Подробный журнал", () => S.Debug.VerboseLog, v => S.Debug.VerboseLog = v, "Записывать больше деталей — пригодится при поиске проблем"),
                new HeaderRow("Последние события"),
                new InfoRow(() => string.Join("\n", Log.RecentLines.Reverse().Take(8).Select(l => l.Length > 19 ? l.Substring(11) : l))),
                new HeaderRow("Настройки"),
                new ButtonRow("Экспорт настроек", () =>
                {
                    var dlg = new SaveFileDialog { FileName = "couch-bratan-settings.json", Filter = "JSON|*.json" };
                    W.ShowMouseCursor();
                    if (dlg.ShowDialog(W) == true) { JsonStore.Save(dlg.FileName, S); W.Toast("Настройки сохранены"); }
                }, icon: ""),
                new ButtonRow("Импорт настроек", () =>
                {
                    var dlg = new OpenFileDialog { Filter = "JSON|*.json" };
                    W.ShowMouseCursor();
                    if (dlg.ShowDialog(W) != true) return;
                    AppSettings.Replace(JsonStore.Load<AppSettings>(dlg.FileName)); _baseline = Snapshot();
                    App.ApplySettings();
                    W.ApplyAppearance();
                    Rebuild();
                    W.Toast("Настройки загружены");
                }, icon: ""),
                new ButtonRow("Сбросить все настройки", () => W.Confirm("Сбросить все настройки?", "Библиотека игр останется. Выбор ТВ и звука определится заново.", "Сбросить", () =>
                {
                    var fresh = new AppSettings { FirstRunDone = true };
                    DisplayManager.AutoDetect(fresh.Display);
                    AppSettings.Replace(fresh); _baseline = Snapshot();
                    App.ApplySettings();
                    W.ApplyAppearance();
                    Rebuild();
                    W.Toast("Настройки сброшены");
                }, true), icon: "") { Danger = true },
                new HeaderRow(""),
                new ButtonRow("Закрыть Couch Bratan", () => W.Confirm("Закрыть Couch Bratan?", "Экраны вернутся в обычный режим, лаунчер пропадёт из трея.", "Закрыть", App.Quit, true), icon: "") { Danger = true },
            };
        }
    }
}
