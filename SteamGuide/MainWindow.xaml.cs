using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace SteamGuide;

public sealed partial class MainWindow : Window
{
    private const int HoldDurationMs = 1_000;
    private readonly nint hwnd;
    private readonly Native.Subclass subclass;
    private readonly DispatcherQueueTimer timer;
    private readonly ControllerInput controller = new();
    private readonly SteamOutput steam = new();
    private readonly Dictionary<string, ChordTrigger> padTriggers = [];
    private ChordTrigger keyboardTrigger;
    private readonly HashSet<string> captureReady = [];
    private Settings settings;
    private bool startWithWindows;
    private bool initialized, exiting, hotkeyRegistered, trayAdded, dialogOpen, capturingPad;
    private bool captureStarted, sentThisChord, compactLayout;
    private nint smallIcon;
    private long lastTrigger = -1_000;
    private long nextDeviceDisplay;
    private IReadOnlyList<ControllerInput.Reading> currentPads = [];
    private PadChord? recordedPad;
    private string? captureDevice;
    private TextBlock? padPreview;
    private TextBlock? padPreviewDevice;
    private ContentDialog? padDialog;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) &&
            Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported())
        {
            Root.Background = null;
            SystemBackdrop = new MicaBackdrop();
        }

        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        subclass = WindowMessage;
        if (!Native.SetWindowSubclass(hwnd, subclass, 1, 0))
            throw new InvalidOperationException("无法初始化窗口消息。");

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Guide.ico");
        AppWindow.SetIcon(iconPath);
        smallIcon = Native.LoadImage(0, iconPath, 1, 32, 32, 0x10);
        InstallTray();
        ResizeWindow();
        AppWindow.Closing += (_, args) =>
        {
            if (!exiting && trayAdded)
            {
                args.Cancel = true;
                HideWindow();
            }
        };
        Closed += (_, _) => Cleanup();

        settings = Settings.Load(out bool recovered);
        startWithWindows = StartupRegistration.IsEnabled();
        if (settings.UseGuide && settings.Enabled && !steam.StartGuide())
        {
            settings = settings with { UseGuide = false };
            Notify("未找到可用的 ViGEmBus，已切换到 Steam 快捷键。", InfoBarSeverity.Warning);
        }
        else if (recovered)
        {
            Notify("设置无法读取，已加载默认值。", InfoBarSeverity.Warning);
        }

        RefreshSettings();
        initialized = true;
        RefreshTriggerMonitoring();
        timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (_, _) =>
        {
            PollKeyboard();
            PollControllers();
        };
        timer.Start();
    }

    private void ResizeWindow()
    {
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        RectInt32 usable = display.WorkArea;
        double scale = Math.Max(96, Native.GetDpiForWindow(hwnd)) / 96.0;
        int width = Math.Min(usable.Width, (int)(720 * scale));
        int height = Math.Min(usable.Height, (int)(502 * scale));
        AppWindow.MoveAndResize(new RectInt32(usable.X + (usable.Width - width) / 2,
            usable.Y + (usable.Height - height) / 2, width, height));
    }

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width < 540;
        if (compact == compactLayout) return;
        compactLayout = compact;

        var star = new GridLength(1, GridUnitType.Star);
        PageContent.Padding = compact ? new Thickness(20, 16, 20, 20) : new Thickness(28, 18, 28, 20);
        BrandColumn.Width = compact ? star : new GridLength(172);
        ShortcutColumn.Width = compact ? new GridLength(0) : star;
        ShortcutLayout.RowSpacing = compact ? 12 : 0;
        BrandLayout.ColumnSpacing = compact ? 14 : 0;
        LogoColumn.Width = compact ? new GridLength(84) : star;
        GuideLogo.Width = GuideLogo.Height = compact ? 62 : 98;
        Grid.SetColumnSpan(GuideLogo, compact ? 1 : 2);
        Grid.SetRow(ListeningButton, compact ? 0 : 1);
        Grid.SetColumn(ListeningButton, compact ? 1 : 0);
        Grid.SetColumnSpan(ListeningButton, compact ? 1 : 2);
        Grid.SetRow(RecordingLayout, compact ? 1 : 0);
        Grid.SetColumn(RecordingLayout, compact ? 0 : 1);
    }

    private void RefreshSettings()
    {
        bool prior = initialized;
        initialized = false;
        ListeningButton.IsChecked = settings.Enabled;
        RequireHoldOption.IsChecked = settings.RequireHold;
        StartupOption.IsChecked = startWithWindows;
        StatusLabel.Text = settings.Enabled ? "正在监听" : "监听已暂停";
        ListeningActionLabel.Text = settings.Enabled ? "暂停监听" : "恢复监听";
        PauseActionIcon.Visibility = settings.Enabled ? Visibility.Visible : Visibility.Collapsed;
        ResumeActionIcon.Visibility = settings.Enabled ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(ListeningButton, settings.Enabled ? "暂停监听" : "恢复监听");
        KeyboardLabel.Text = settings.Keyboard?.Label ?? "未设置";
        ControllerLabel.Text = settings.Controller?.Label ?? "未设置";
        AutomationProperties.SetHelpText(KeyboardAction, $"当前组合键：{KeyboardLabel.Text}");
        AutomationProperties.SetHelpText(ControllerAction, $"当前组合键：{ControllerLabel.Text}");
        UpdateTrayHint();
        OutputMode.SelectedIndex = settings.UseGuide ? 1 : 0;
        OverlayRow.Visibility = settings.UseGuide ? Visibility.Collapsed : Visibility.Visible;
        OverlayLabel.Text = settings.Overlay.Label;
        ModeSummary.Text = settings.UseGuide ? "Xbox Guide 键" : "Steam 快捷键";
        ModeDescription.Text = settings.UseGuide ? "通过已安装的 ViGEmBus 模拟 Xbox 键。" :
            "在大屏幕打开 Steam 菜单，在游戏中打开覆盖界面。";
        initialized = prior;
    }

    private void SaveSettings()
    {
        try { settings.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notify("保存设置失败。本次更改仍可使用，下次启动可能恢复原设置。", InfoBarSeverity.Warning);
        }
    }

    private void RefreshTriggerMonitoring()
    {
        UnregisterHotkey();
        keyboardTrigger = default;
        padTriggers.Clear();
        if (!settings.Enabled || dialogOpen || settings.RequireHold || settings.Keyboard is not { } shortcut) return;
        hotkeyRegistered = Register(shortcut);
        if (!hotkeyRegistered)
            Notify($"{shortcut.Label} 无法注册，可能已被 Windows 或其他程序占用。请更改键盘组合键。", InfoBarSeverity.Warning);
    }

    private bool Register(KeyChord shortcut) =>
        Native.RegisterHotKey(hwnd, Native.HotkeyId, (uint)shortcut.Modifiers | 0x4000, shortcut.Key);

    private void UnregisterHotkey()
    {
        if (hotkeyRegistered)
        {
            Native.UnregisterHotKey(hwnd, Native.HotkeyId);
            hotkeyRegistered = false;
        }
    }

    private void PollKeyboard()
    {
        if (!settings.Enabled || dialogOpen || !settings.RequireHold || settings.Keyboard is not { } shortcut) return;
        bool down = Native.IsDown(shortcut.Key) && Native.PressedModifiers() == shortcut.Modifiers;
        if (keyboardTrigger.Update(down, !down, Environment.TickCount64, HoldDurationMs)) _ = Trigger();
    }

    private void PollControllers()
    {
        try { currentPads = controller.Poll(capturingPad || (settings.Enabled && !dialogOpen && settings.Controller != null)); }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            currentPads = [];
        }
        if (Environment.TickCount64 >= nextDeviceDisplay)
        {
            nextDeviceDisplay = Environment.TickCount64 + 450;
            string label = currentPads.Count switch
            {
                0 => "未检测到手柄",
                1 => $"已连接 · {currentPads[0].Name}",
                _ => $"已连接 {currentPads.Count} 个手柄"
            };
            if (DevicesLabel.Text != label) DevicesLabel.Text = label;
        }
        if (capturingPad)
        {
            UpdatePadCapture();
            return;
        }
        if (!settings.Enabled || dialogOpen || settings.Controller is not { } shortcut) return;
        foreach (string id in padTriggers.Keys)
            if (!currentPads.Any(pad => pad.Id == id)) padTriggers.Remove(id);

        long now = Environment.TickCount64;
        int delay = settings.RequireHold ? HoldDurationMs : 0;
        foreach (var pad in currentPads)
        {
            if (pad.Profile != shortcut.Profile) continue;
            bool down = shortcut.Buttons.All(pad.Buttons.Contains);
            bool released = settings.RequireHold ? !down : !shortcut.Buttons.Any(pad.Buttons.Contains);
            padTriggers.TryGetValue(pad.Id, out var trigger);
            bool fire = trigger.Update(down, released, now, delay);
            padTriggers[pad.Id] = trigger;
            if (fire) _ = Trigger();
        }
    }

    private async Task Trigger()
    {
        if (!settings.Enabled || dialogOpen || exiting) return;
        long now = Environment.TickCount64;
        if (now - lastTrigger < 300) return;
        lastTrigger = now;
        SteamOutput.Result result = await steam.Send(settings);
        if (exiting) return;
        Notify(result.Message, result.Warning ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
    }

    private void Notify(string message, InfoBarSeverity severity)
    {
        Feedback.Message = message;
        Feedback.Severity = severity;
        Feedback.Visibility = Visibility.Visible;
        Feedback.IsOpen = true;
    }

    private void Feedback_Closed(InfoBar sender, InfoBarClosedEventArgs args) => sender.Visibility = Visibility.Collapsed;

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (!SteamOutput.OpenBigPicture()) Notify("无法打开 Steam。请确认已安装 Steam 客户端。", InfoBarSeverity.Warning);
    }

    private void Listening_Changed(object sender, RoutedEventArgs e)
    {
        if (initialized) SetListening(ListeningButton.IsChecked == true);
    }

    private void SetListening(bool enabled)
    {
        settings = settings with { Enabled = enabled };
        if (!enabled) steam.Dispose();
        else if (settings.UseGuide && !steam.StartGuide())
        {
            settings = settings with { UseGuide = false };
            Notify("未找到可用的 ViGEmBus，已切换到 Steam 快捷键。", InfoBarSeverity.Warning);
        }
        RefreshSettings();
        RefreshTriggerMonitoring();
        SaveSettings();
    }

    private void RequireHold_Changed(object sender, RoutedEventArgs e)
    {
        if (!initialized) return;
        settings = settings with { RequireHold = RequireHoldOption.IsChecked == true };
        Feedback.IsOpen = false;
        RefreshTriggerMonitoring();
        SaveSettings();
    }

    private void Startup_Changed(object sender, RoutedEventArgs e)
    {
        if (!initialized) return;
        bool enabled = StartupOption.IsChecked == true;
        try
        {
            StartupRegistration.SetEnabled(enabled);
            startWithWindows = enabled;
            Feedback.IsOpen = false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException)
        {
            bool prior = initialized;
            initialized = false;
            StartupOption.IsChecked = startWithWindows;
            initialized = prior;
            Notify("无法更改开机自启动设置。", InfoBarSeverity.Warning);
        }
    }

    private void Output_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized) return;
        bool wantGuide = OutputMode.SelectedIndex == 1;
        if (wantGuide && !steam.StartGuide())
        {
            RefreshSettings();
            Notify("Xbox Guide 键需要已安装的 ViGEmBus。Steam 快捷键可以直接使用。", InfoBarSeverity.Warning);
            return;
        }
        if (!wantGuide || !settings.Enabled) steam.Dispose();
        settings = settings with { UseGuide = wantGuide };
        Feedback.IsOpen = false;
        RefreshSettings();
        SaveSettings();
    }

    private async void Keyboard_Click(object sender, RoutedEventArgs e) => await ChangeKey(false);
    private async void Overlay_Click(object sender, RoutedEventArgs e) => await ChangeKey(true);

    private async Task ChangeKey(bool overlay)
    {
        if (dialogOpen) return;
        var input = new TextBox
        {
            PlaceholderText = overlay ? "例如 Shift + Tab" : "例如 Ctrl + Alt + F11",
            IsReadOnly = true,
            IsTabStop = true,
            Text = (overlay ? settings.Overlay : settings.Keyboard)?.Label ?? ""
        };
        AutomationProperties.SetName(input, "录入按键");
        var hint = new TextBlock
        {
            Text = overlay ? "按下与 Steam 设置一致的快捷键。" : "按住 Ctrl、Alt、Shift 或 Win，再按另一个键。",
            TextWrapping = TextWrapping.Wrap
        };
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(hint);
        content.Children.Add(input);
        var dialog = CreateDialog(overlay ? "游戏内覆盖界面快捷键" : "键盘组合键", content,
            overlay ? "恢复默认" : "清除");
        KeyChord? candidate = null;
        input.PreviewKeyDown += (_, e) =>
        {
            var chord = new KeyChord(Native.PressedModifiers(), (ushort)e.OriginalKey);
            if (chord.Key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5) return;
            if (chord.Key == 0x1B && chord.Modifiers == Mods.None) return;
            if (chord.Key == 0x09 && chord.Modifiers == Mods.None) return;
            e.Handled = true;
            if (!chord.IsValid(!overlay) || chord == (overlay ? settings.Keyboard : settings.Overlay))
            {
                candidate = null;
                dialog.IsPrimaryButtonEnabled = false;
                hint.Text = "请选择另一个组合键，避免与 Steam 输出快捷键冲突。";
                return;
            }
            candidate = chord;
            input.Text = chord.Label;
            hint.Text = "按「保存」以使用此组合键。";
            dialog.IsPrimaryButtonEnabled = true;
        };
        dialog.PrimaryButtonClick += (_, eventArgs) =>
        {
            if (overlay || candidate == null || settings.RequireHold) return;
            if (Register(candidate))
            {
                Native.UnregisterHotKey(hwnd, Native.HotkeyId);
                return;
            }
            eventArgs.Cancel = true;
            hint.Text = "此组合键已被占用，请选择另一个。";
        };
        dialog.SecondaryButtonClick += (_, eventArgs) =>
        {
            if (!overlay || settings.Keyboard != KeyChord.DefaultOverlay) return;
            eventArgs.Cancel = true;
            hint.Text = "Shift + Tab 当前用于触发。请先更改键盘组合键。";
        };
        dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);

        var result = await ShowDialog(dialog);
        if (result == ContentDialogResult.Primary && candidate != null)
            settings = overlay ? settings with { Overlay = candidate } : settings with { Keyboard = candidate };
        else if (result == ContentDialogResult.Secondary)
            settings = overlay ? settings with { Overlay = KeyChord.DefaultOverlay } : settings with { Keyboard = null };
        if (result != ContentDialogResult.None)
        {
            Feedback.IsOpen = false;
            RefreshSettings();
            SaveSettings();
        }
        RefreshTriggerMonitoring();
    }

    private async void Controller_Click(object sender, RoutedEventArgs e)
    {
        if (dialogOpen) return;
        var text = new TextBlock
        {
            Text = "先松开手柄上的所有按键，再同时按下至少两个键。看到组合键后即可松手。",
            TextWrapping = TextWrapping.Wrap
        };
        padPreview = new TextBlock
        {
            Text = "等待输入…",
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        padPreviewDevice = new TextBlock { Style = (Style)Root.Resources["SecondaryText"], Visibility = Visibility.Collapsed };
        var readout = new StackPanel { Spacing = 4 };
        readout.Children.Add(padPreview);
        readout.Children.Add(padPreviewDevice);
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(text);
        content.Children.Add(new Border { Style = (Style)Root.Resources["CaptureReadoutStyle"], Child = readout });
        padDialog = CreateDialog("录制手柄组合键", content, "清除");
        captureReady.Clear();
        recordedPad = null;
        captureDevice = null;
        captureStarted = false;
        sentThisChord = false;
        capturingPad = true;
        var result = await ShowDialog(padDialog);
        capturingPad = false;
        padDialog = null;
        padPreview = null;
        padPreviewDevice = null;
        if (result == ContentDialogResult.Primary && recordedPad != null)
            settings = settings with { Controller = recordedPad };
        else if (result == ContentDialogResult.Secondary)
            settings = settings with { Controller = null };
        if (result != ContentDialogResult.None)
        {
            Feedback.IsOpen = false;
            RefreshSettings();
            SaveSettings();
        }
        RefreshTriggerMonitoring();
    }

    private void UpdatePadCapture()
    {
        if (padPreview == null || padPreviewDevice == null || padDialog == null) return;
        if (captureDevice != null && !currentPads.Any(p => p.Id == captureDevice && p.Buttons.Length > 0))
        {
            captureDevice = null;
            sentThisChord = false;
        }
        foreach (var pad in currentPads)
        {
            if (pad.Buttons.Length == 0)
            {
                captureReady.Add(pad.Id);
                continue;
            }
            if (!captureReady.Contains(pad.Id) || pad.Buttons.Length is < 2 or > 16) continue;
            if (captureDevice != null && captureDevice != pad.Id) continue;
            if (sentThisChord && recordedPad != null && pad.Buttons.Length <= recordedPad.Buttons.Length) continue;
            captureDevice = pad.Id;
            sentThisChord = true;
            recordedPad = new PadChord(pad.Profile, pad.Buttons);
            padPreview.Text = recordedPad.Label;
            padPreviewDevice.Text = pad.Name;
            padPreviewDevice.Visibility = Visibility.Visible;
            padDialog.IsPrimaryButtonEnabled = true;
            captureStarted = true;
        }
        if (!captureStarted)
        {
            string status = currentPads.Count == 0 ? "未检测到手柄" : "等待输入…";
            if (padPreview.Text != status) padPreview.Text = status;
        }
    }

    private ContentDialog CreateDialog(string title, UIElement content, string secondary) => new()
    {
        XamlRoot = Root.XamlRoot,
        Title = title,
        Content = content,
        PrimaryButtonText = "保存",
        SecondaryButtonText = secondary,
        CloseButtonText = "取消",
        IsPrimaryButtonEnabled = false
    };

    private async Task<ContentDialogResult> ShowDialog(ContentDialog dialog)
    {
        dialogOpen = true;
        RefreshTriggerMonitoring();
        try { return await dialog.ShowAsync(); }
        finally { dialogOpen = false; }
    }

    private Native.TrayData TrayData() => new()
    {
        Size = (uint)Marshal.SizeOf<Native.TrayData>(),
        Window = hwnd, Id = 1, Flags = 7, Callback = Native.TrayMessage,
        Icon = smallIcon, Tip = Native.Caption, Info = "", InfoTitle = ""
    };

    private void InstallTray()
    {
        var data = TrayData();
        trayAdded = Native.Shell_NotifyIcon(0, ref data);
        HideButton.IsEnabled = trayAdded;
        if (initialized) UpdateTrayHint();
    }

    private void UpdateTrayHint()
    {
        TrayHint.Text = !trayAdded ? "关闭窗口将退出" :
            settings.Enabled ? "隐藏后继续监听" : "监听已暂停，可从托盘恢复";
    }

    private void Hide_Click(object sender, RoutedEventArgs e) => HideWindow();
    private void HideWindow()
    {
        if (trayAdded) Native.ShowWindow(hwnd, 0);
    }
    private void ShowWindow()
    {
        Native.ShowWindow(hwnd, 9);
        Activate();
        Native.SetForegroundWindow(hwnd);
    }

    private nint WindowMessage(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == Native.HotkeyMessage && wParam == Native.HotkeyId)
        {
            if (hotkeyRegistered) DispatcherQueue.TryEnqueue(() =>
            {
                if (hotkeyRegistered) _ = Trigger();
            });
            return 0;
        }
        if (message == Native.ShowMessage)
        {
            DispatcherQueue.TryEnqueue(ShowWindow);
            return 0;
        }
        if (message == Native.ExplorerReady)
        {
            DispatcherQueue.TryEnqueue(InstallTray);
            return 0;
        }
        if (message == Native.TrayMessage)
        {
            if (lParam == 0x202) DispatcherQueue.TryEnqueue(ShowWindow);
            if (lParam == 0x205) DispatcherQueue.TryEnqueue(OpenTrayMenu);
            return 0;
        }
        return Native.DefSubclassProc(window, message, wParam, lParam);
    }

    private void OpenTrayMenu()
    {
        nint menu = Native.CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            Native.AppendMenu(menu, 0, 1, "打开 Xbox Guide++");
            Native.AppendMenu(menu, 0, 2, settings.Enabled ? "暂停监听" : "恢复监听");
            Native.AppendMenu(menu, 0x800, 0, null);
            Native.AppendMenu(menu, 0, 3, "退出");
            Native.GetCursorPos(out var cursor);
            Native.SetForegroundWindow(hwnd);
            uint command = Native.TrackPopupMenuEx(menu, 0x0102, cursor.X, cursor.Y, hwnd, 0);
            Native.PostMessage(hwnd, 0, 0, 0);
            switch (command)
            {
                case 1: ShowWindow(); break;
                case 2: SetListening(!settings.Enabled); break;
                case 3: exiting = true; Close(); break;
            }
        }
        finally { Native.DestroyMenu(menu); }
    }

    private void Cleanup()
    {
        exiting = true;
        timer.Stop();
        UnregisterHotkey();
        steam.Dispose();
        if (trayAdded)
        {
            var data = TrayData();
            Native.Shell_NotifyIcon(2, ref data);
        }
        Native.RemoveWindowSubclass(hwnd, subclass, 1);
        if (smallIcon != 0) Native.DestroyIcon(smallIcon);
    }
}
