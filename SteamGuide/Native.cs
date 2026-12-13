using System.Runtime.InteropServices;
using System.Text;

namespace SteamGuide;

internal static class Native
{
    public const string Caption = "Xbox Guide++";
    public const uint HotkeyMessage = 0x0312;
    public static readonly uint ShowMessage = RegisterWindowMessage("SteamGuide.Show.5056727B");
    public static readonly uint ExplorerReady = RegisterWindowMessage("TaskbarCreated");
    public const uint TrayMessage = 0x8001;
    public const int HotkeyId = 1;

    private static readonly (Mods Mod, ushort Left, ushort Right)[] ModifierKeys =
        [(Mods.Ctrl, 0xA2, 0xA3), (Mods.Alt, 0xA4, 0xA5), (Mods.Shift, 0xA0, 0xA1), (Mods.Win, 0x5B, 0x5C)];

    public static Mods PressedModifiers()
    {
        Mods pressed = Mods.None;
        foreach (var item in ModifierKeys)
            if (IsDown(item.Left) || IsDown(item.Right)) pressed |= item.Mod;
        return pressed;
    }

    internal static bool IsDown(ushort key) => GetAsyncKeyState(key) < 0;

    public static bool SendChord(KeyChord chord)
    {
        var inputs = new List<Input>();
        var released = new List<ushort>();
        var pressed = new List<ushort>();
        foreach (var item in ModifierKeys)
        {
            bool left = IsDown(item.Left), right = IsDown(item.Right);
            if (chord.Modifiers.HasFlag(item.Mod))
            {
                if (!left && !right) pressed.Add(item.Left);
            }
            else
            {
                if (left) released.Add(item.Left);
                if (right) released.Add(item.Right);
            }
        }

        foreach (ushort key in released) inputs.Add(Input.ForKey(key, true));
        foreach (ushort key in pressed) inputs.Add(Input.ForKey(key, false));
        bool alreadyDown = IsDown(chord.Key);
        if (alreadyDown) inputs.Add(Input.ForKey(chord.Key, true));
        inputs.Add(Input.ForKey(chord.Key, false));
        inputs.Add(Input.ForKey(chord.Key, true));
        if (alreadyDown) inputs.Add(Input.ForKey(chord.Key, false));
        foreach (ushort key in pressed.AsEnumerable().Reverse()) inputs.Add(Input.ForKey(key, true));
        foreach (ushort key in released) inputs.Add(Input.ForKey(key, false));

        return SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Input>()) == inputs.Count;
    }

    public static string KeyName(ushort key)
    {
        if (key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A) return ((char)key).ToString();
        if (key is >= 0x70 and <= 0x87) return $"F{key - 0x6F}";
        if (key == 0x09) return "Tab";
        if (key == 0x20) return "Space";
        uint scan = MapVirtualKey(key, 4);
        int param = (int)(((scan & 0xFF) << 16) | (scan > 0xFF ? 1u << 24 : 0));
        var label = new StringBuilder(64);
        return GetKeyNameText(param, label, label.Capacity) == 0 ? $"键 {key:X2}" : label.ToString();
    }

    public static void ShowExistingInstance()
    {
        nint handle = FindWindow(null, Caption);
        if (handle != 0) PostMessage(handle, ShowMessage, 0, 0);
    }

    public static void ShowStartupError(string error) =>
        MessageBox(0, $"无法打开 Xbox Guide++。\n{error}", Caption, 0x10);

    public static string WindowClass(nint hwnd)
    {
        var name = new StringBuilder(128);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    public static nint FindVisibleWindow(IReadOnlySet<uint> processIds, string windowClass)
    {
        nint result = 0;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint processId);
            if (!processIds.Contains(processId) || !IsWindowVisible(window) || WindowClass(window) != windowClass)
                return true;
            result = window;
            return false;
        }, 0);
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;

        public static Input ForKey(ushort key, bool release)
        {
            uint scan = MapVirtualKey(key, 4);
            return new Input
            {
                Type = 1,
                Data = new InputData { Keyboard = new KeyboardInput
                {
                    Key = scan == 0 ? key : (ushort)0,
                    Scan = (ushort)(scan & 0xFF),
                    Flags = (release ? 2u : 0u) | (scan == 0 ? 0u : 8u) | (scan >> 8 == 0xE0 ? 1u : 0u)
                }}
            };
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public nuint Extra;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct TrayData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ModuleEntry
    {
        public uint Size, ModuleId, ProcessId, GlobalUsage, ProcessUsage;
        public nint BaseAddress;
        public uint BaseSize;
        public nint Module;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
    }

    public static bool HasSteamOverlay(uint pid)
    {
        nint snapshot = CreateToolhelp32Snapshot(0x18, pid);
        if (snapshot == -1) return false;
        try
        {
            var entry = new ModuleEntry { Size = (uint)Marshal.SizeOf<ModuleEntry>() };
            for (bool next = Module32First(snapshot, ref entry); next; next = Module32Next(snapshot, ref entry))
                if (entry.Name.Equals("gameoverlayrenderer64.dll", StringComparison.OrdinalIgnoreCase) ||
                    entry.Name.Equals("gameoverlayrenderer.dll", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        finally { CloseHandle(snapshot); }
    }

    internal delegate nint Subclass(nint hWnd, uint msg, nuint wParam, nint lParam, nuint id, nuint data);
    private delegate bool WindowEnumerator(nint hwnd, nint state);

    [DllImport("comctl32.dll", SetLastError = true)] internal static extern bool SetWindowSubclass(nint hwnd, Subclass proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] internal static extern bool RemoveWindowSubclass(nint hwnd, Subclass proc, nuint id);
    [DllImport("comctl32.dll")] internal static extern nint DefSubclassProc(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowEnumerator callback, nint state);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string? cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBox(nint hwnd, string text, string caption, uint style);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder name, int size);
    [DllImport("user32.dll")] internal static extern bool PostMessage(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint key, uint kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetKeyNameText(int data, StringBuilder buffer, int length);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Module32First(nint snapshot, ref ModuleEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Module32Next(nint snapshot, ref ModuleEntry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] internal static extern bool Shell_NotifyIcon(uint message, ref TrayData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern nint LoadImage(nint inst, string path, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll")] internal static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] internal static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern bool AppendMenu(nint menu, uint flags, nuint id, string? label);
    [DllImport("user32.dll")] internal static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint reserved);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] internal static extern bool DestroyMenu(nint menu);
}
