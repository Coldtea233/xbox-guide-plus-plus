using System.Diagnostics;
using Microsoft.Win32;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace SteamGuide;

internal sealed class SteamOutput : IDisposable
{
    internal sealed record Result(string Message, bool Warning = false);

    private ViGEmClient? bus;
    private IXbox360Controller? virtualPad;
    private bool pulsing;
    public bool GuideReady => virtualPad != null;

    public bool StartGuide()
    {
        if (virtualPad != null) return true;
        try
        {
            bus = new ViGEmClient();
            virtualPad = bus.CreateXbox360Controller();
            virtualPad.Connect();
            return true;
        }
        catch (Exception)
        {
            Dispose();
            return false;
        }
    }

    public static bool OpenBigPicture()
    {
        try
        {
            var helperProcesses = Process.GetProcessesByName("steamwebhelper");
            var processIds = new HashSet<uint>();
            foreach (var helper in helperProcesses)
            {
                using (helper) processIds.Add((uint)helper.Id);
            }
            using var client = GetSteamProcess();
            if (client != null) processIds.Add((uint)client.Id);
            nint existingWindow = Native.FindVisibleWindow(processIds, "SDL_app");
            if (existingWindow != 0)
            {
                Native.ShowWindow(existingWindow, 9);
                if (Native.SetForegroundWindow(existingWindow)) return true;
            }
            Process.Start(new ProcessStartInfo("steam://open/bigpicture") { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    public async Task<Result> Send(Settings settings)
    {
        if (settings.UseGuide)
        {
            using var steam = GetSteamProcess();
            if (steam == null) return new("请先启动 Steam。", true);
            var pad = virtualPad;
            if (pad == null) return new("虚拟手柄未连接。请切换到 Steam 快捷键，或重新选择此模式。", true);
            if (pulsing) return new("已发送 Xbox Guide 键");
            pulsing = true;
            try
            {
                pad.SetButtonState(Xbox360Button.Guide, true);
                await Task.Delay(110);
                if (ReferenceEquals(pad, virtualPad)) pad.SetButtonState(Xbox360Button.Guide, false);
                return new("已发送 Xbox Guide 键");
            }
            catch (Exception)
            {
                if (ReferenceEquals(pad, virtualPad)) Dispose();
                return new("发送 Guide 键失败。请切换到 Steam 快捷键，或重新选择此模式。", true);
            }
            finally { pulsing = false; }
        }

        nint foreground = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(foreground, out uint pid);
        if (pid == 0) return new("找不到前台窗口。", true);

        string name;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return new("无法读取前台窗口。", true);
        }

        KeyChord chord;
        string action;
        if (name.Equals("steam", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("steamwebhelper", StringComparison.OrdinalIgnoreCase))
        {
            if (Native.WindowClass(foreground) != "SDL_app" &&
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "BigPictureInForeground", 0) is not 1)
                return new("请切换到 Steam 大屏幕，再按一次组合键。", true);
            chord = KeyChord.BigPictureMenu;
            action = "Steam 大屏幕菜单";
        }
        else if (Native.HasSteamOverlay(pid))
        {
            chord = settings.Overlay;
            action = "Steam 游戏内覆盖界面";
        }
        else
        {
            return new("请切换到 Steam 大屏幕，或进入已启用 Steam 覆盖界面的游戏。", true);
        }

        return foreground == Native.GetForegroundWindow() && Native.SendChord(chord)
            ? new($"已发送 {chord.Label} · {action}")
            : new("发送失败。请确认目标窗口在前台，且未以管理员身份运行。", true);
    }

    private static Process? GetSteamProcess()
    {
        var processes = Process.GetProcessesByName("steam");
        foreach (var extra in processes.Skip(1)) extra.Dispose();
        return processes.FirstOrDefault();
    }

    public void Dispose()
    {
        try { virtualPad?.Disconnect(); }
        catch (Exception) { /* The bus may already have disconnected. */ }
        virtualPad = null;
        bus?.Dispose();
        bus = null;
    }
}
