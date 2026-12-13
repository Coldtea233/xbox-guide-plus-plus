using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SteamGuide;

internal sealed class NativeControllers
{
    private readonly bool[] xinputConnected = new bool[4];
    private readonly bool[,] triggerDown = new bool[4, 2];
    private readonly Dictionary<uint, (string Profile, string Name)> joysticks = [];
    private long nextRefresh;

    private static readonly (ushort Mask, string Name)[] XInputButtons =
    [
        (0x0020, "View"), (0x0010, "Menu"), (0x0100, "LB"), (0x0200, "RB"),
        (0x0040, "LS"), (0x0080, "RS"), (0x1000, "A"), (0x2000, "B"), (0x4000, "X"), (0x8000, "Y"),
        (0x0001, "方向键 ↑"), (0x0002, "方向键 ↓"), (0x0004, "方向键 ←"), (0x0008, "方向键 →"),
    ];

    public List<ControllerInput.Reading> Poll(bool readButtons)
    {
        bool refresh = Environment.TickCount64 >= nextRefresh;
        if (refresh)
        {
            nextRefresh = Environment.TickCount64 + 700;
            RefreshJoysticks();
        }

        var readings = new List<ControllerInput.Reading>();
        for (uint i = 0; i < xinputConnected.Length; i++)
        {
            if (!refresh && !xinputConnected[i]) continue;
            xinputConnected[i] = XInputGetState(i, out var state) == 0;
            if (!xinputConnected[i])
            {
                triggerDown[i, 0] = triggerDown[i, 1] = false;
                continue;
            }

            var buttons = new List<string>();
            if (readButtons)
            {
                foreach (var button in XInputButtons)
                    if ((state.Buttons & button.Mask) != 0) buttons.Add(button.Name);
                triggerDown[i, 0] = state.LeftTrigger >= (triggerDown[i, 0] ? 115 : 153);
                triggerDown[i, 1] = state.RightTrigger >= (triggerDown[i, 1] ? 115 : 153);
                if (triggerDown[i, 0]) buttons.Add("LT");
                if (triggerDown[i, 1]) buttons.Add("RT");
            }
            readings.Add(new($"xinput:{i}", "gamepad", "XInput 手柄", buttons.ToArray()));
        }

        foreach (var (index, device) in joysticks)
        {
            if (!TryReadJoystick(index, out var state)) continue;
            var buttons = new List<string>();
            if (readButtons)
            {
                for (int i = 0; i < 32; i++)
                    if ((state.Buttons & (1u << i)) != 0) buttons.Add($"按钮 {i + 1}");
                if (state.Pov < 36000)
                {
                    int direction = ((int)(state.Pov + 2250) / 4500) % 8;
                    if (direction is 0 or 1 or 7) buttons.Add("方向键 ↑");
                    if (direction is 3 or 4 or 5) buttons.Add("方向键 ↓");
                    if (direction is 5 or 6 or 7) buttons.Add("方向键 ←");
                    if (direction is 1 or 2 or 3) buttons.Add("方向键 →");
                }
            }
            readings.Add(new($"joy:{index}", device.Profile, device.Name, buttons.ToArray()));
        }

        return readings;
    }

    private void RefreshJoysticks()
    {
        const string joystickKey = @"HKEY_CURRENT_USER\System\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick";
        const string oemKey = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM";
        uint count = Math.Min(joyGetNumDevs(), 16u);
        joysticks.Clear();
        for (uint index = 0; index < count; index++)
        {
            if (!TryReadJoystick(index, out _)) continue;
            string? oem = Registry.GetValue($@"{joystickKey}\CurrentJoystickSettings",
                $"Joystick{index + 1}OEMName", null) as string;
            string fallbackName = $"通用手柄 {index + 1}";
            string name = oem != null ? Registry.GetValue($@"{oemKey}\{oem}", "OEMName", fallbackName) as string ?? fallbackName : fallbackName;
            if (name.Contains("XBOX", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(oem, "VID_045E&PID_028E", StringComparison.OrdinalIgnoreCase)) continue;
            string identity = oem ?? $"slot:{index}";
            joysticks.Add(index, ($"joystick:{identity}", name));
        }
    }

    private static bool TryReadJoystick(uint index, out JoyPosition state)
    {
        state = new JoyPosition { Size = (uint)Marshal.SizeOf<JoyPosition>(), Flags = 0xC0 };
        return joyGetPosEx(index, ref state) == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint Packet;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JoyPosition
    {
        public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
    }

    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out XInputState state);
    [DllImport("winmm.dll")] private static extern uint joyGetNumDevs();
    [DllImport("winmm.dll")] private static extern uint joyGetPosEx(uint index, ref JoyPosition state);
}
