using System;
using System.Collections.Generic;
using System.Linq;
using CouchBratan.Core;
using CouchBratan.Services;

namespace CouchBratan.UI
{
    /// <summary>Центр управления: громкость, аудиовыход, питание, выход из режима.</summary>
    public class ControlCenterLayer : DialogLayer
    {
        private List<AudioDevice> _outputs = AudioManager.GetOutputs();
        private int _volumeCache = -1;

        public ControlCenterLayer() : base("Центр управления", DateTime.Now.ToString("dddd, d MMMM · HH:mm"), 640, Placement.Right)
        {
            var s = AppSettings.Current;
            var w = LauncherWindow.Instance;
            _volumeCache = AudioManager.GetVolume();
            var rows = new List<FormRow>
            {
                new SliderRow("Громкость", 0, 100, Math.Max(1, s.Audio.VolumeStep),
                    () => Math.Max(0, _volumeCache),
                    v => { _volumeCache = v; AudioManager.SetVolume(v); },
                    v => AudioManager.GetMute() ? "без звука" : v + "%"),
                new ToggleRow("Без звука", AudioManager.GetMute, AudioManager.SetMute),
                new ChoiceRow("Звук через", () => _outputs.Select(o => new Opt(o.Id, o.Name)).ToList(),
                    () => AudioManager.GetDefault()?.Id ?? "",
                    v => { AudioManager.SetDefault((string)v, s.Audio.SwitchCommunications); _volumeCache = AudioManager.GetVolume(); },
                    "Устройство вывода звука Windows"),
                new HeaderRow("Режим"),
                new ButtonRow(ConsoleMode.Active ? "Выйти из консольного режима" : "Включить консольный режим", () =>
                {
                    Close();
                    if (ConsoleMode.Active) w.PowerAction("exitmode", false);
                    else _ = ConsoleMode.EnterAsync();
                }, icon: "") { Visible = () => s.Power.MenuExitMode || !ConsoleMode.Active },
                new HeaderRow("Питание"),
                new ButtonRow("Сон", () => { Close(); w.PowerAction("sleep"); }, icon: "") { Visible = () => s.Power.MenuSleep },
                new ButtonRow("Гибернация", () => { Close(); w.PowerAction("hibernate"); }, icon: "") { Visible = () => s.Power.MenuHibernate },
                new ButtonRow("Перезагрузка", () => { Close(); w.PowerAction("restart"); }, icon: "") { Visible = () => s.Power.MenuRestart },
                new ButtonRow("Выключение", () => { Close(); w.PowerAction("shutdown"); }, icon: "") { Visible = () => s.Power.MenuShutdown },
                new HeaderRow(""),
                new ButtonRow("Настройки", () => { Close(); w.OpenSettings(); }, icon: ""),
            };
            Form.SetRows(rows);
        }

        public override bool Handle(Nav n)
        {
            if (n == Nav.View) { Close(); return true; }
            return base.Handle(n);
        }
    }
}
