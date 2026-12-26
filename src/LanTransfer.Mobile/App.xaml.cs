using LanTransfer.Utils;

namespace LanTransfer.Mobile;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();

        // Keep preferences inside the app's sandbox instead of the desktop %APPDATA% path.
        AppSettings.SetStorageDirectory(Path.Combine(FileSystem.AppDataDirectory, "LanTransferBuddy"));
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        return new Window(new MainPage())
        {
            Title = "LAN Transfer Buddy"
        };
    }
}
