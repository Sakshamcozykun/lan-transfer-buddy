using LanTransfer.App;

namespace LanTransfer.Mobile.Services;

/// <summary>
/// Publishes a verified received file from the app workspace into user-visible storage.
/// Android uses MediaStore Downloads (no storage permission required on Android 10+);
/// iOS copies into the app's Documents folder, exposed through the Files app.
/// </summary>
public static class MobileReceivedFileStore
{
    /// <summary>Where verified files appear for the user, shown in offers and settings.</summary>
#if ANDROID
    public const string DisplayLocationText = "Downloads/LAN Transfer Buddy";
#else
    public const string DisplayLocationText = "Files › LAN Transfer Buddy";
#endif

#if ANDROID
    public static Task<ReceivedFileExport> ExportAsync(string localPath, string fileName, CancellationToken ct = default)
        => AndroidReceivedFileStore.ExportAsync(localPath, fileName, ct);
#else
    public static async Task<ReceivedFileExport> ExportAsync(string localPath, string fileName, CancellationToken ct = default)
    {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(docs))
            docs = Path.Combine(Microsoft.Maui.Storage.FileSystem.AppDataDirectory, "Received");
        string folder = Path.Combine(docs, "LAN Transfer Buddy");
        Directory.CreateDirectory(folder);

        string fileNameOnly = Path.GetFileName(fileName);
        string destination = UniquePath(folder, fileNameOnly);
        await using (var source = File.OpenRead(localPath))
        await using (var target = File.Create(destination))
        {
            await source.CopyToAsync(target, 1024 * 1024, ct);
            await target.FlushAsync(ct);
        }

        return new ReceivedFileExport($"Files › LAN Transfer Buddy › {Path.GetFileName(destination)}",
            destination, null, DeleteSource: true);
    }

    private static string UniquePath(string folder, string fileName)
    {
        string candidate = Path.Combine(folder, fileName);
        if (!File.Exists(candidate)) return candidate;
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int i = 1; i < 10000; i++)
        {
            candidate = Path.Combine(folder, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(folder, $"{stem}_{Guid.NewGuid():N}{ext}");
    }
#endif
}

/// <summary>Adapter passed to <see cref="TransferCoordinator"/>.</summary>
public sealed class MobileFileStore : IReceivedFileStore
{
    public Task<ReceivedFileExport> ExportAsync(string localPath, string fileName, CancellationToken ct = default)
        => MobileReceivedFileStore.ExportAsync(localPath, fileName, ct);
}
