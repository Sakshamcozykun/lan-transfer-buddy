using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net.Wifi;
using Android.OS;
using AndroidX.Core.App;

namespace LanTransfer.Mobile.Platforms.Android;

/// <summary>
/// Keeps LAN discovery and active transfers alive while the app is backgrounded or
/// the screen is off. The service is started while the app is in the foreground and
/// holds the Wi-Fi multicast lock for discovery; the high-performance Wi-Fi lock and
/// partial CPU wake lock are only held while a transfer is actually running.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
public sealed class TransferForegroundService : Service
{
    private const string Package = "com.sakshamcozykun.lantransferbuddy";
    public const string ActionStart = Package + ".action.START";
    public const string ActionBusy = Package + ".action.BUSY";
    public const string ActionIdle = Package + ".action.IDLE";
    public const string ActionStop = Package + ".action.STOP";

    private const string ChannelId = "ltb_transfers";
    private const int NotificationId = 4107;

    private bool _foreground;
    private bool _busy;
    private WifiManager.MulticastLock? _multicastLock;
    private WifiManager.WifiLock? _wifiLock;
    private PowerManager.WakeLock? _wakeLock;

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        CreateNotificationChannel();
        AcquireMulticastLock();
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        string action = intent?.Action ?? ActionStart;
        if (action == ActionStop)
        {
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        if (action == ActionBusy) _busy = true;
        else if (action == ActionIdle) _busy = false;

        var notification = BuildNotification(_busy);
        if (!_foreground)
        {
            // Manifest declares foregroundServiceType="dataSync".
            StartForeground(NotificationId, notification);
            _foreground = true;
        }
        else
        {
            var manager = (NotificationManager?)GetSystemService(NotificationService);
            manager?.Notify(NotificationId, notification);
        }

        if (_busy) AcquireTransferLocks();
        else ReleaseTransferLocks();

        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        _foreground = false;
        ReleaseTransferLocks();
        try
        {
            if (_multicastLock?.IsHeld == true) _multicastLock.Release();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[TransferService] Multicast unlock failed: {ex.Message}");
        }
        _multicastLock = null;
        try { StopForeground(StopForegroundFlags.Remove); } catch { /* ignore */ }
        base.OnDestroy();
    }

    // === Notification ======================================================

    private void CreateNotificationChannel()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O) return;
        var manager = (NotificationManager?)GetSystemService(NotificationService);
        if (manager == null) return;

        var channel = new NotificationChannel(ChannelId, "Transfers", NotificationImportance.Low)
        {
            Description = "Shown while LAN Transfer Buddy is ready or moving a file.",
        };
        channel.SetShowBadge(false);
        manager.CreateNotificationChannel(channel);
    }

    private Notification BuildNotification(bool busy)
    {
        var launch = new Intent(this, typeof(MainActivity));
        launch.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var pending = PendingIntent.GetActivity(this, 0, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        string title = busy ? "Transfer in progress" : "LAN Transfer Buddy is ready";
        string text = busy
            ? "Keep both devices on the same Wi-Fi while the file is verified."
            : "Listening for nearby devices on your Wi-Fi.";

        return new NotificationCompat.Builder(this, ChannelId)
            .SetContentTitle(title)
            .SetContentText(text)
            .SetSmallIcon(Resource.Drawable.ic_stat_transfer)
            .SetOngoing(true)
            .SetOnlyAlertOnce(true)
            .SetCategory(NotificationCompat.CategoryService)
            .SetPriority(NotificationCompat.PriorityLow)
            .SetContentIntent(pending)
            .Build()!;
    }

    // === Locks =============================================================

    private void AcquireMulticastLock()
    {
        try
        {
            var wifi = (WifiManager?)GetSystemService(WifiService);
            _multicastLock = wifi?.CreateMulticastLock("ltb:discovery");
            if (_multicastLock == null) return;
            _multicastLock.SetReferenceCounted(false);
            if (!_multicastLock.IsHeld) _multicastLock.Acquire();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[TransferService] Multicast lock failed: {ex.Message}");
        }
    }

    private void AcquireTransferLocks()
    {
        try
        {
            if (_wifiLock == null)
            {
                var wifi = (WifiManager?)GetSystemService(WifiService);
                _wifiLock = wifi?.CreateWifiLock(global::Android.Net.WifiMode.FullHighPerf, "ltb:transfer-wifi");
                _wifiLock?.SetReferenceCounted(false);
            }
            if (_wifiLock != null && !_wifiLock.IsHeld) _wifiLock.Acquire();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[TransferService] Wi-Fi lock failed: {ex.Message}");
        }

        try
        {
            if (_wakeLock == null)
            {
                var power = (PowerManager?)GetSystemService(PowerService);
                _wakeLock = power?.NewWakeLock(WakeLockFlags.Partial, "ltb:transfer-cpu");
                _wakeLock?.SetReferenceCounted(false);
            }
            if (_wakeLock != null && !_wakeLock.IsHeld) _wakeLock.Acquire();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[TransferService] Wake lock failed: {ex.Message}");
        }
    }

    private void ReleaseTransferLocks()
    {
        try { if (_wifiLock?.IsHeld == true) _wifiLock.Release(); } catch { /* ignore */ }
        try { if (_wakeLock?.IsHeld == true) _wakeLock.Release(); } catch { /* ignore */ }
    }
}
