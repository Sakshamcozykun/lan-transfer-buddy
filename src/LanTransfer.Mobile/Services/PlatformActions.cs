using System.Diagnostics;
using LanTransfer.App;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Storage;

namespace LanTransfer.Mobile.Services;

/// <summary>Thin cross-platform facade over the platform-specific mobile glue.</summary>
public static class PlatformActions
{
    public static void StartTransferService()
    {
#if ANDROID
        Platforms.Android.AndroidPlatform.StartTransferService();
#endif
    }

    public static void SetTransferActive(bool active)
    {
#if ANDROID
        Platforms.Android.AndroidPlatform.SetTransferActive(active);
#endif
    }

    public static void SetSystemBarIcons(bool darkIcons)
    {
#if ANDROID
        Platforms.Android.AndroidPlatform.SetSystemBarIcons(darkIcons);
#endif
    }

    public static void RegisterNetworkMonitor(Action onNetworkChanged)
    {
#if ANDROID
        Platforms.Android.AndroidPlatform.RegisterNetworkMonitor(onNetworkChanged);
#endif
    }

    public static void UnregisterNetworkMonitor()
    {
#if ANDROID
        Platforms.Android.AndroidPlatform.UnregisterNetworkMonitor();
#endif
    }

    public static async Task<bool> EnsureNotificationPermissionAsync()
    {
#if ANDROID
        return await Platforms.Android.AndroidPlatform.EnsureNotificationPermissionAsync();
#else
        await Task.CompletedTask;
        return true;
#endif
    }

    public static (double Top, double Bottom) GetSafeAreaInsets()
    {
#if ANDROID
        return Platforms.Android.AndroidPlatform.GetSafeAreaInsets();
#else
        return (0, 0);
#endif
    }

    public static long? GetAvailableBytes(string path)
    {
#if ANDROID
        return Platforms.Android.AndroidPlatform.GetAvailableBytes(path);
#else
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return null;
            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return null;
        }
#endif
    }

    /// <summary>
    /// Current Wi-Fi band / negotiated link speed (or wired/cellular transport) for the
    /// link-status chip. Returns null when no active link can be described. Never throws.
    /// </summary>
    public static LinkInfo? GetLinkInfo()
    {
#if ANDROID
        return Platforms.Android.AndroidPlatform.GetLinkInfo();
#else
        return null;
#endif
    }

    /// <summary>Opens the system hotspot / tethering settings so the band can be switched to 5 GHz.</summary>
    public static bool OpenHotspotSettings()
    {
#if ANDROID
        return Platforms.Android.AndroidPlatform.OpenHotspotSettings();
#else
        return false;
#endif
    }

    public static async Task ShareFileAsync(SavedTransfer file)
    {
#if ANDROID
        if (Platforms.Android.AndroidPlatform.TryShareViaIntent(file)) return;
#endif
        try
        {
            if (!string.IsNullOrEmpty(file.LocalPath) && File.Exists(file.LocalPath))
            {
                await Share.Default.RequestAsync(new ShareFileRequest
                {
                    Title = $"Share {file.FileName}",
                    File = new ShareFile(file.LocalPath),
                });
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Share] {ex.Message}");
        }
    }

    public static async Task OpenFileAsync(SavedTransfer file)
    {
#if ANDROID
        if (Platforms.Android.AndroidPlatform.TryOpenViaIntent(file)) return;
#endif
        try
        {
            if (!string.IsNullOrEmpty(file.LocalPath) && File.Exists(file.LocalPath))
            {
                await Launcher.Default.OpenAsync(new OpenFileRequest(file.FileName, new ReadOnlyFile(file.LocalPath)));
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Open] {ex.Message}");
        }
    }
}
