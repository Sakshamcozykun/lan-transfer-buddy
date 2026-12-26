using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using AndroidX.Core.View;

namespace LanTransfer.Mobile;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Keep the system chrome in the app's dark brand colour on releases before
        // Android 15, where edge-to-edge became mandatory and bars follow the page.
        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            var dark = Android.Graphics.Color.ParseColor("#0B0D0E");
            Window?.SetStatusBarColor(dark);
            Window?.SetNavigationBarColor(dark);
        }
        if (Window != null)
        {
            var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
            controller.AppearanceLightStatusBars = false;
            controller.AppearanceLightNavigationBars = false;
        }
    }
}
