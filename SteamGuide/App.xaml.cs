using Microsoft.UI.Xaml;

namespace SteamGuide;

public partial class App : Application
{
    private const string InstanceName = @"Local\SteamGuide-5056727B";
    private Mutex? instance;
    private MainWindow? window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool startInBackground = Environment.GetCommandLineArgs()
            .Skip(1)
            .Any(argument => string.Equals(argument, StartupRegistration.BackgroundArgument, StringComparison.OrdinalIgnoreCase));
        instance = new Mutex(true, InstanceName, out bool first);
        if (!first)
        {
            if (!startInBackground) Native.ShowExistingInstance();
            instance.Dispose();
            Exit();
            return;
        }

        try
        {
            window = new MainWindow();
            if (!startInBackground) window.Activate();
        }
        catch (Exception e)
        {
            Native.ShowStartupError(e.Message);
            Exit();
        }
    }
}
