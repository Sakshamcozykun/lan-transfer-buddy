using Debug = System.Diagnostics.Debug;
using Stopwatch = System.Diagnostics.Stopwatch;
using Android.App;
using Android.Content;
using Android.Net;
using Android.Net.Wifi;
using Android.OS;
using Android.Views;
using AndroidX.Core.View;
using LanTransfer.Mobile.Services;

namespace LanTransfer.Mobile.Platforms.Android;

/// <summary>Android-specific lifecycle, storage, insets and intent glue used by the shared MAUI UI.</summary>
public static class AndroidPlatform
{
    private static ConnectivityManager? _connectivityManager;
    private static ConnectivityManager.NetworkCallback? _networkCallback;
    private static Action? _onNetworkChanged;
    private static Handler? _handler;
    private static long _registeredAtTicks;
    private static int _refreshScheduled;
    private static bool _transferActive;

    // === Foreground service ================================================

    public static void StartTransferService()
    {
        try
        {
            var context = global::Android.App.Application.Context;
            var intent = new Intent(context, typeof(TransferForegroundService));
            intent.SetAction(TransferForegroundService.ActionStart);
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
                context.StartForegroundService(intent);
            else
                context.StartService(intent);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AndroidPlatform] Start service failed: {ex.Message}");
        }
    }

    /// <summary>Tells the running service whether a transfer needs Wi-Fi + CPU wake locks.</summary>
    public static void SetTransferActive(bool active)
    {
        if (_transferActive == active) return;
        _transferActive = active;
        try
        {
            var context = global::Android.App.Application.Context;
            var intent = new Intent(context, typeof(TransferForegroundService));
            intent.SetAction(active ? TransferForegroundService.ActionBusy : TransferForegroundService.ActionIdle);
            context.StartService(intent);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AndroidPlatform] Service update failed: {ex.Message}");
        }
    }

    public static async Task<bool> EnsureNotificationPermissionAsync()
    {
        try
        {
            if (Build.VERSION.SdkInt < BuildVersionCodes.Tiramisu) return true;
            var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
            if (status != PermissionStatus.Granted)
                status = await Permissions.RequestAsync<Permissions.PostNotifications>();
            return status == PermissionStatus.Granted;
        }
        catch
        {
            return false;
        }
    }

    // === Storage ===========================================================

    public static long? GetAvailableBytes(string path)
    {
        try
        {
            var stat = new StatFs(path);
            return stat.AvailableBytes;
        }
        catch
        {
            return null;
        }
    }

    // === Layout ============================================================

    /// <summary>
    /// Android 15 enforces edge-to-edge for apps targeting API 35, so the page content
    /// starts behind the status bar. Return the system-bar insets in device-independent
    /// units there; older releases let the decor consume the insets and need no padding.
    /// </summary>
    public static (double Top, double Bottom) GetSafeAreaInsets()
    {
        try
        {
            if (Build.VERSION.SdkInt < (BuildVersionCodes)35) return (0, 0);

            var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
            var decor = activity?.Window?.DecorView;
            if (activity == null || decor == null) return (0, 0);

            // Before the decor view is attached the compat insets can be null or zero;
            // fall back to the platform insets (API 30+) and let the page retry shortly
            // after the first layout pass if both are still unavailable.
            int topPx = 0, bottomPx = 0;
            var compat = ViewCompat.GetRootWindowInsets(decor);
            if (compat != null)
            {
                var bars = compat.GetInsets(WindowInsetsCompat.Type.SystemBars());
                if (bars != null)
                {
                    topPx = bars.Top;
                    bottomPx = bars.Bottom;
                }
            }
            if (topPx == 0 && bottomPx == 0 && OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var platform = decor.RootWindowInsets;
                if (platform != null)
                {
                    var bars = platform.GetInsets(global::Android.Views.WindowInsets.Type.SystemBars());
                    topPx = bars.Top;
                    bottomPx = bars.Bottom;
                }
            }
            if (topPx == 0 && bottomPx == 0) return (0, 0);

            double density = activity.Resources?.DisplayMetrics?.Density ?? 1.0;
            if (density <= 0) density = 1.0;
            return (topPx / density, bottomPx / density);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AndroidPlatform] Insets failed: {ex.Message}");
            return (0, 0);
        }
    }

    /// <summary>Chooses dark or light status/navigation bar icons to match the page background.</summary>
    public static void SetSystemBarIcons(bool darkIcons)
    {
        try
        {
            var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
            var window = activity?.Window;
            if (window == null) return;
            var controller = WindowCompat.GetInsetsController(window, window.DecorView);
            controller.AppearanceLightStatusBars = darkIcons;
            controller.AppearanceLightNavigationBars = darkIcons;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AndroidPlatform] Bar icons failed: {ex.Message}");
        }
    }

    // === Network changes ===================================================

    public static void RegisterNetworkMonitor(Action onNetworkChanged)
    {
        UnregisterNetworkMonitor();
        _onNetworkChanged = onNetworkChanged;
        _handler = new Handler(Looper.MainLooper!);
        _registeredAtTicks = Stopwatch.GetTimestamp();
        try
        {
            var context = global::Android.App.Application.Context;
            _connectivityManager = (ConnectivityManager?)context.GetSystemService(Context.ConnectivityService);
            if (_connectivityManager == null) return;

            _networkCallback = new NetworkCallbackImpl(ScheduleNetworkRefresh);
            var request = new NetworkRequest.Builder()
                .AddTransportType(TransportType.Wifi)!
                .AddTransportType(TransportType.Ethernet)!
                .Build();
            if (request != null) _connectivityManager.RegisterNetworkCallback(request, _networkCallback);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AndroidPlatform] Network monitor failed: {ex.Message}");
        }
    }

    public static void UnregisterNetworkMonitor()
    {
        try
        {
            if (_networkCallback != null) _connectivityManager?.UnregisterNetworkCallback(_networkCallback);
        }
        catch { /* already gone */ }
        _networkCallback = null;
        _connectivityManager = null;
        _onNetworkChanged = null;
        _handler?.RemoveCallbacksAndMessages(null);
        _handler = null;
    }

    private static void ScheduleNetworkRefresh()
    {
        // Registration fires OnAvailable immediately for the current network; ignore
        // that first callback and coalesce rapid OnLost / OnAvailable pairs while the
        // phone switches between access points.
        double sinceRegister = (Stopwatch.GetTimestamp() - _registeredAtTicks) / (double)Stopwatch.Frequency;
        if (sinceRegister < 2.0) return;
        if (Interlocked.Exchange(ref _refreshScheduled, 1) == 1) return;

        _handler?.PostDelayed(() =>
        {
            Interlocked.Exchange(ref _refreshScheduled, 0);
            try { _onNetworkChanged?.Invoke(); } catch { /* ignore */ }
        }, 1200);
    }

    private sealed class NetworkCallbackImpl : ConnectivityManager.NetworkCallback
    {
        private readonly Action _changed;
        public NetworkCallbackImpl(Action changed) => _changed = changed;
        public override void OnAvailable(Network network) => _changed();
        public override void OnLost(Network network) => _changed();
    }

    // === Link status =======================================================

    private static string _lastLinkKey = string.Empty;

    /// <summary>
    /// Describes the active Wi-Fi link (band, Wi-Fi generation and negotiated link speed)
    /// or the wired / cellular transport. Wi-Fi link speed is the live rate the phone's
    /// radio negotiated with the hotspot or AP, so it exposes a 2.4 GHz bottleneck at a glance.
    /// </summary>
    public static LinkInfo? GetLinkInfo()
    {
        try
        {
            var context = global::Android.App.Application.Context;
            var wifi = (WifiManager?)context.GetSystemService(Context.WifiService);
            var cm = (ConnectivityManager?)context.GetSystemService(Context.ConnectivityService);
            if (wifi == null) return null;

            bool activeWifi = false, activeEthernet = false, activeCell = false;
            try
            {
                var network = cm?.ActiveNetwork;
                var caps = network != null ? cm!.GetNetworkCapabilities(network) : null;
                if (caps != null)
                {
                    activeWifi = caps.HasTransport(TransportType.Wifi);
                    activeEthernet = caps.HasTransport(TransportType.Ethernet);
                    activeCell = caps.HasTransport(TransportType.Cellular);
                }
            }
            catch { /* transport lookup is best-effort */ }

            WifiInfo? info = null;
            try { info = wifi.ConnectionInfo; }
            catch { /* fall through to transport-only status */ }

            int freq = info?.Frequency ?? -1;
            int speed = info?.LinkSpeed ?? -1;
            if (info != null && freq > 0 && speed > 0 && (activeWifi || (!activeEthernet && !activeCell)))
            {
                string band = freq switch
                {
                    >= 2400 and < 2500 => "2.4 GHz",
                    >= 4900 and < 5925 => "5 GHz",
                    >= 5925 and < 7125 => "6 GHz",
                    _ => "Wi-Fi",
                };

                string standard = string.Empty;
                try
                {
                    if (OperatingSystem.IsAndroidVersionAtLeast(30))
                    {
                        standard = info.WifiStandard switch
                        {
                            4 => "Wi-Fi 4",
                            5 => "Wi-Fi 5",
                            6 => "Wi-Fi 6",
                            8 => "Wi-Fi 7",
                            9 => "Wi-Fi 8",
                            _ => string.Empty,
                        };
                    }
                }
                catch { /* WifiStandard is optional */ }

                bool slow = band == "2.4 GHz";
                bool fast = band is "5 GHz" or "6 GHz";
                string summary = (standard.Length > 0 ? standard + " · " : string.Empty) + band + " · " + speed + " Mbps";
                string hint = slow
                    ? "2.4 GHz hotspot caps speed. Switch the hotspot band to 5 GHz for up to 8× faster transfers."
                    : fast
                        ? "Fast link. Ready for high-speed transfers."
                        : "Connected. Ready to transfer.";
                var wifiLink = new LinkInfo(summary, hint, slow, fast);
                LogLinkOnce(wifiLink);
                return wifiLink;
            }

            if (activeEthernet)
            {
                var wired = new LinkInfo("Ethernet", "Wired link. Fastest option.", false, true);
                LogLinkOnce(wired);
                return wired;
            }
            if (activeCell)
            {
                var cell = new LinkInfo("Mobile data", "Hosting a hotspot? Set its band to 5 GHz for up to 8× faster transfers.", false, false);
                LogLinkOnce(cell);
                return cell;
            }
            return null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AndroidPlatform] Link info failed: {ex.Message}");
            return null;
        }
    }

    private static void LogLinkOnce(LinkInfo link)
    {
        string key = link.Summary + "|" + (link.Slow ? "slow" : link.Fast ? "fast" : "ok");
        if (key == _lastLinkKey) return;
        _lastLinkKey = key;
        try { global::Android.Util.Log.Info("LTB-Link", key); } catch { /* logging is best-effort */ }
    }

    /// <summary>
    /// Opens the phone's hotspot / tethering settings screen where the 2.4 GHz band can be
    /// switched to 5 GHz. Tries the standard intent first, then known Settings activities,
    /// and finally the top-level Settings screen. Never throws.
    /// </summary>
    public static bool OpenHotspotSettings()
    {
        try
        {
            var context = global::Android.App.Application.Context;

            void TryStart(Intent intent)
            {
                intent.AddFlags(ActivityFlags.NewTask);
                context.StartActivity(intent);
            }

            try { TryStart(new Intent("android.settings.TETHER_SETTINGS")); return true; } catch { /* try explicit */ }

            foreach (string cls in new[]
            {
                "com.android.settings.Settings$SecTetherSettingsActivity",
                "com.android.settings.Settings$TetherSettingsActivity",
                "com.android.settings.Settings$WifiTetherSettingsActivity",
                "com.android.settings.TetherSettings",
            })
            {
                try
                {
                    var explicitIntent = new Intent();
                    explicitIntent.SetComponent(new ComponentName("com.android.settings", cls));
                    TryStart(explicitIntent);
                    return true;
                }
                catch { /* not present on this OEM */ }
            }

            try { TryStart(new Intent(global::Android.Provider.Settings.ActionWirelessSettings)); return true; } catch { /* fall through */ }
            try { TryStart(new Intent(global::Android.Provider.Settings.ActionSettings)); return true; } catch { /* give up */ }
            return false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AndroidPlatform] Hotspot settings failed: {ex.Message}");
            return false;
        }
    }

    // === Sharing & opening =================================================

    public static bool TryShareViaIntent(LanTransfer.App.SavedTransfer file)
    {
        if (string.IsNullOrWhiteSpace(file.PlatformUri)) return false;
        try
        {
            var context = global::Android.App.Application.Context;
            var uri = global::Android.Net.Uri.Parse(file.PlatformUri);
            if (uri == null) return false;

            var intent = new Intent(Intent.ActionSend);
            intent.SetType(LanTransfer.Mobile.Services.AndroidReceivedFileStore.GetMimeType(file.FileName));
            intent.PutExtra(Intent.ExtraStream, uri);
            intent.PutExtra(Intent.ExtraText, "Shared from LAN Transfer Buddy");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);

            var clip = ClipData.NewUri(context.ContentResolver, file.FileName, uri);
            if (clip != null) intent.ClipData = clip;

            var chooser = Intent.CreateChooser(intent, "Share file");
            if (chooser == null) return false;
            chooser.AddFlags(ActivityFlags.NewTask | ActivityFlags.GrantReadUriPermission);
            context.StartActivity(chooser);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AndroidPlatform] Share failed: {ex.Message}");
            return false;
        }
    }

    public static bool TryOpenViaIntent(LanTransfer.App.SavedTransfer file)
    {
        if (string.IsNullOrWhiteSpace(file.PlatformUri)) return false;
        try
        {
            var context = global::Android.App.Application.Context;
            var uri = global::Android.Net.Uri.Parse(file.PlatformUri);
            if (uri == null) return false;

            var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, LanTransfer.Mobile.Services.AndroidReceivedFileStore.GetMimeType(file.FileName));
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            context.StartActivity(intent);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AndroidPlatform] Open failed: {ex.Message}");
            return TryShareViaIntent(file);
        }
    }
}
