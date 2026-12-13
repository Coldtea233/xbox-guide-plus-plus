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
        instance = new Mutex(true, InstanceName, out bool first);
        if (!first)
        {
            Native.ShowExistingInstance();
            instance.Dispose();
            Exit();
            return;
        }

        try
        {
            window = new MainWindow();
            window.Activate();
        }
        catch (Exception e)
        {
            Native.ShowStartupError(e.Message);
            Exit();
        }
    }
}
