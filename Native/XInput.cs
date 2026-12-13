using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CouchBratan.Native
{
    public static class XInput
    {
        public const uint DPAD_UP = 0x0001;
        public const uint DPAD_DOWN = 0x0002;
        public const uint DPAD_LEFT = 0x0004;
        public const uint DPAD_RIGHT = 0x0008;
        public const uint START = 0x0010;
        public const uint BACK = 0x0020;
        public const uint LTHUMB = 0x0040;
        public const uint RTHUMB = 0x0080;
        public const uint LB = 0x0100;
        public const uint RB = 0x0200;
        public const uint GUIDE = 0x0400;
        public const uint A = 0x1000;
        public const uint B = 0x2000;
        public const uint X = 0x4000;
        public const uint Y = 0x8000;
        // Виртуальные кнопки для курков (для комбинаций)
        public const uint LT = 0x10000;
        public const uint RT = 0x20000;

        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_GAMEPAD
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_STATE
        {
            public uint dwPacketNumber;
            public XINPUT_GAMEPAD Gamepad;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_VIBRATION
        {
            public ushort wLeftMotorSpeed;
            public ushort wRightMotorSpeed;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_BATTERY_INFORMATION
        {
            public byte BatteryType;
            public byte BatteryLevel;
        }

        public const byte BATTERY_TYPE_DISCONNECTED = 0;
        public const byte BATTERY_TYPE_WIRED = 1;
        public const byte BATTERY_TYPE_ALKALINE = 2;
        public const byte BATTERY_TYPE_NIMH = 3;
        public const byte BATTERY_TYPE_UNKNOWN = 0xFF;

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        public static extern int GetState(int userIndex, out XINPUT_STATE state);

        // Скрытая функция, возвращающая и кнопку Guide (Home).
        [DllImport("xinput1_4.dll", EntryPoint = "#100")]
        public static extern int GetStateEx(int userIndex, out XINPUT_STATE state);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
        public static extern int SetState(int userIndex, ref XINPUT_VIBRATION vibration);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")]
        public static extern int GetBatteryInformation(int userIndex, byte devType, out XINPUT_BATTERY_INFORMATION info);

        public static readonly (uint mask, string name)[] ButtonNames =
        {
            (A, "A"), (B, "B"), (X, "X"), (Y, "Y"),
            (LB, "LB"), (RB, "RB"), (LT, "LT"), (RT, "RT"),
            (BACK, "Back"), (START, "Start"), (GUIDE, "Home"),
            (LTHUMB, "L3"), (RTHUMB, "R3"),
            (DPAD_UP, "↑"), (DPAD_DOWN, "↓"), (DPAD_LEFT, "←"), (DPAD_RIGHT, "→"),
        };

        public static string Describe(uint mask)
        {
            if (mask == 0) return "не задано";
            var parts = new List<string>();
            foreach (var (m, n) in ButtonNames) if ((mask & m) != 0) parts.Add(n);
            return string.Join(" + ", parts);
        }
    }
}
