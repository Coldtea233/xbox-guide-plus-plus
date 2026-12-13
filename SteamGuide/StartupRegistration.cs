using Microsoft.Win32;

namespace SteamGuide;

internal static class StartupRegistration
{
    public const string BackgroundArgument = "--background";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Xbox Guide++";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string command && !string.IsNullOrWhiteSpace(command);
    }

    public static void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            string executable = Environment.ProcessPath
                ?? throw new InvalidOperationException("无法确定程序路径。");
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
                ?? throw new IOException("无法打开当前用户的开机启动设置。");
            key.SetValue(ValueName, $"\"{executable}\" {BackgroundArgument}", RegistryValueKind.String);
            return;
        }

        using var existingKey = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        existingKey?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
