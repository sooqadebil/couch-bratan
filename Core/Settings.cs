using System;
using System.Collections.Generic;

namespace CouchBratan.Core
{
    public class DisplaySettings
    {
        public string TvKey { get; set; } = "";
        public string TvName { get; set; } = "";
        public string MonitorKey { get; set; } = "";
        public string MonitorName { get; set; } = "";
        /// <summary>off | extend | clone</summary>
        public string MonitorBehavior { get; set; } = "off";
        /// <summary>После выхода из консольного режима: monitor — только монитор (ТВ отключается), restore — как было до входа.</summary>
        public string ExitDisplays { get; set; } = "monitor";
        public int TvWidth { get; set; } = 3840;
        public int TvHeight { get; set; } = 2160;
        public int TvHz { get; set; } = 60;
        public int TvScale { get; set; } = 200;
        /// <summary>keep | on | off</summary>
        public string Hdr { get; set; } = "keep";
        public int SwitchDelaySec { get; set; } = 2;
        public bool CheckTvBeforeSwitch { get; set; } = true;
    }

    public class AudioSettings
    {
        public string ConsoleDeviceId { get; set; } = "";
        public string ConsoleDeviceName { get; set; } = "";
        /// <summary>restore | device</summary>
        public string ExitMode { get; set; } = "restore";
        public string ExitDeviceId { get; set; } = "";
        public string ExitDeviceName { get; set; } = "";
        /// <summary>-1 = не менять</summary>
        public int VolumeOnEnter { get; set; } = -1;
        public bool SwitchCommunications { get; set; } = true;
        public bool UiSounds { get; set; } = true;
        public int UiSoundVolume { get; set; } = 50;
        /// <summary>soft | clicks | confirm</summary>
        public string SoundSet { get; set; } = "soft";
        public int VolumeStep { get; set; } = 5;
    }

    public class ControlSettings
    {
        public uint ToggleCombo { get; set; } = Native.XInput.BACK | Native.XInput.START;
        public double ComboHoldSec { get; set; } = 1.0;
        /// <summary>Кнопки геймпада, по удержанию которых в активное окно отправляется Alt+F4. 0 — выключено.</summary>
        public uint CloseCombo { get; set; } = 0;
        public double CloseComboHoldSec { get; set; } = 1.0;
        public string ToggleHotkey { get; set; } = "Ctrl+Alt+F12";
        public string EmergencyHotkey { get; set; } = "Ctrl+Alt+Shift+F12";
        /// <summary>xbox | nintendo</summary>
        public string Layout { get; set; } = "xbox";
        public int StickDeadzone { get; set; } = 25;
        /// <summary>slow | medium | fast</summary>
        public string RepeatSpeed { get; set; } = "medium";
        public int RepeatDelayMs { get; set; } = 400;
        public bool StickNavigation { get; set; } = true;
        /// <summary>off | light | medium</summary>
        public string Vibration { get; set; } = "off";
        public double LongPressSec { get; set; } = 0.8;
        /// <summary>-1 = первый подключённый</summary>
        public int GamepadSlot { get; set; } = -1;
    }

    public class AppearanceSettings
    {
        /// <summary>dark | light | auto</summary>
        public string Theme { get; set; } = "dark";
        public string Accent { get; set; } = "#FFFFFF";
        /// <summary>small | medium | large</summary>
        public string TileSize { get; set; } = "medium";
        public int TilesPerRow { get; set; } = 5;
        /// <summary>wide | portrait | square</summary>
        public string TileShape { get; set; } = "wide";
        public int CornerRadius { get; set; } = 16;
        /// <summary>always | focused | never</summary>
        public string Labels { get; set; } = "focused";
        public bool Banner { get; set; } = true;
        public int BannerHeightPct { get; set; } = 45;
        /// <summary>blur | cover | solid | image</summary>
        public string Background { get; set; } = "blur";
        public string BackgroundImagePath { get; set; } = "";
        public int Blur { get; set; } = 60;
        public int Dim { get; set; } = 55;
        public bool Parallax { get; set; } = true;
        public bool Gloss { get; set; } = true;
        public int FocusScale { get; set; } = 110;
        /// <summary>slow | normal | fast | off</summary>
        public string AnimSpeed { get; set; } = "normal";
        public int UiScale { get; set; } = 100;
        public string FontFamily { get; set; } = "Segoe UI Variable Display";
        /// <summary>0 = никогда</summary>
        public int CursorHideSec { get; set; } = 3;
    }

    public class HomeSettings
    {
        public bool ShowRecent { get; set; } = true;
        public int RecentCount { get; set; } = 8;
        public List<string> SectionOrder { get; set; } = new List<string> { "recent", "games", "sites", "favorites" };
        public bool ShowFavorites { get; set; } = false;
        /// <summary>manual | alpha | lastplayed | added</summary>
        public string Sort { get; set; } = "manual";
        public bool ShowClock { get; set; } = true;
        public bool Clock24 { get; set; } = true;
        public bool ClockSeconds { get; set; } = false;
        public bool ShowDate { get; set; } = false;
        public bool ShowBattery { get; set; } = true;
        public bool ShowNetwork { get; set; } = true;
        public string Greeting { get; set; } = "";
    }

    public class LibrarySettings
    {
        public string SgdbKey { get; set; } = "";
        public bool AutoArt { get; set; } = true;
        /// <summary>official | alternate | minimal | any</summary>
        public string SgdbStyle { get; set; } = "official";
        public bool Animated { get; set; } = false;
        public bool HideNsfw { get; set; } = true;
        /// <summary>icon | text</summary>
        public string Fallback { get; set; } = "icon";
        public string SteamPath { get; set; } = "";
        /// <summary>off | ask | auto</summary>
        public string SteamScan { get; set; } = "ask";
    }

    public class LaunchSettings
    {
        /// <summary>hide | minimize | keep</summary>
        public string LauncherOnGame { get; set; } = "hide";
        public bool ReturnAfterGame { get; set; } = true;
        /// <summary>folder | exe | manual</summary>
        public string DetectMode { get; set; } = "folder";
        /// <summary>uri | exe</summary>
        public string SteamLaunch { get; set; } = "uri";
        public bool PreStartSteam { get; set; } = false;
        public bool LoadingScreen { get; set; } = true;
        public int LaunchTimeoutSec { get; set; } = 60;
        public bool KeepAwake { get; set; } = true;
    }

    public class BrowserSettings
    {
        /// <summary>chrome | edge | default | custom</summary>
        public string Browser { get; set; } = "chrome";
        public string CustomPath { get; set; } = "";
        /// <summary>fullscreen | kiosk | window</summary>
        public string Mode { get; set; } = "fullscreen";
        public bool SeparateProfile { get; set; } = false;
        public bool CloseOnReturn { get; set; } = false;
    }

    public class PowerSettings
    {
        public bool MenuSleep { get; set; } = true;
        public bool MenuRestart { get; set; } = true;
        public bool MenuShutdown { get; set; } = true;
        public bool MenuExitMode { get; set; } = true;
        public bool MenuHibernate { get; set; } = false;
        public bool ConfirmPower { get; set; } = true;
        /// <summary>0 = никогда</summary>
        public int IdleShutdownMin { get; set; } = 0;
        /// <summary>slideshow | dim | off</summary>
        public string Screensaver { get; set; } = "slideshow";
        public int ScreensaverMin { get; set; } = 5;
        public bool HideTaskbar { get; set; } = true;
        public bool SuppressNotifications { get; set; } = true;
        /// <summary>off | tray | console</summary>
        public string Autostart { get; set; } = "tray";
        public bool RestoreOnExitOrCrash { get; set; } = true;
    }

    public class DebugSettings
    {
        public bool VerboseLog { get; set; } = false;
    }

    public class AppSettings
    {
        public int Version { get; set; } = 1;
        public bool FirstRunDone { get; set; } = false;
        public DisplaySettings Display { get; set; } = new DisplaySettings();
        public AudioSettings Audio { get; set; } = new AudioSettings();
        public ControlSettings Control { get; set; } = new ControlSettings();
        public AppearanceSettings Appearance { get; set; } = new AppearanceSettings();
        public HomeSettings Home { get; set; } = new HomeSettings();
        public LibrarySettings Library { get; set; } = new LibrarySettings();
        public LaunchSettings Launch { get; set; } = new LaunchSettings();
        public BrowserSettings Browser { get; set; } = new BrowserSettings();
        public PowerSettings Power { get; set; } = new PowerSettings();
        public DebugSettings Debug { get; set; } = new DebugSettings();

        public static AppSettings Current { get; private set; }
        public static event Action Changed;

        public static void Load()
        {
            Current = JsonStore.Load<AppSettings>(AppPaths.SettingsFile);
            Normalize(Current);
        }

        public static void Save()
        {
            JsonStore.Save(AppPaths.SettingsFile, Current);
            Changed?.Invoke();
        }

        public static void Replace(AppSettings s)
        {
            Normalize(s);
            Current = s;
            Save();
        }

        private static void Normalize(AppSettings s)
        {
            s.Display ??= new DisplaySettings();
            s.Audio ??= new AudioSettings();
            s.Control ??= new ControlSettings();
            s.Appearance ??= new AppearanceSettings();
            s.Home ??= new HomeSettings();
            s.Library ??= new LibrarySettings();
            s.Launch ??= new LaunchSettings();
            s.Browser ??= new BrowserSettings();
            s.Power ??= new PowerSettings();
            s.Debug ??= new DebugSettings();
            var order = s.Home.SectionOrder ?? new List<string>();
            foreach (var k in new[] { "recent", "games", "sites", "favorites" })
                if (!order.Contains(k)) order.Add(k);
            order.RemoveAll(k => k != "recent" && k != "games" && k != "sites" && k != "favorites");
            s.Home.SectionOrder = order;
            if (s.Appearance.TilesPerRow < 3) s.Appearance.TilesPerRow = 3;
            if (s.Appearance.TilesPerRow > 8) s.Appearance.TilesPerRow = 8;
        }

        /// <summary>Сбрасывает раздел настроек к значениям по умолчанию.</summary>
        public void ResetSection(string section)
        {
            switch (section)
            {
                case "display":
                    var keep = Display;
                    Display = new DisplaySettings { TvKey = keep.TvKey, TvName = keep.TvName, MonitorKey = keep.MonitorKey, MonitorName = keep.MonitorName };
                    break;
                case "audio":
                    var a = Audio;
                    Audio = new AudioSettings { ConsoleDeviceId = a.ConsoleDeviceId, ConsoleDeviceName = a.ConsoleDeviceName };
                    break;
                case "control": Control = new ControlSettings(); break;
                case "appearance": Appearance = new AppearanceSettings(); break;
                case "home": Home = new HomeSettings(); break;
                case "library":
                    var key = Library.SgdbKey; var sp = Library.SteamPath;
                    Library = new LibrarySettings { SgdbKey = key, SteamPath = sp };
                    break;
                case "launch": Launch = new LaunchSettings(); break;
                case "browser": Browser = new BrowserSettings(); break;
                case "power": Power = new PowerSettings(); break;
                case "debug": Debug = new DebugSettings(); break;
            }
        }
    }
}
