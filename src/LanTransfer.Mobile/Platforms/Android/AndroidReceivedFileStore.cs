using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using Android.Webkit;
using LanTransfer.App;

namespace LanTransfer.Mobile.Services;

/// <summary>
/// Publishes verified files to public Downloads through MediaStore (Android 10+).
/// No broad storage permission is needed; the row is inserted as pending and only
/// becomes visible once the copy has completed.
/// </summary>
public static class AndroidReceivedFileStore
{
    private static readonly string RelativeDirectory = $"{Android.OS.Environment.DirectoryDownloads}/LAN Transfer Buddy/";
    private const string DisplayDirectory = "Downloads/LAN Transfer Buddy";

    public static async Task<ReceivedFileExport> ExportAsync(string localPath, string fileName, CancellationToken ct = default)
    {
        var context = global::Android.App.Application.Context;
        var resolver = context.ContentResolver ?? throw new IOException("Android content resolver is unavailable.");
        var collection = MediaStore.Downloads.ExternalContentUri
                         ?? throw new IOException("Android Downloads collection is unavailable.");

        string uniqueName = BuildUniqueName(resolver, collection, fileName);
        string mime = GetMimeType(uniqueName);

        var values = new ContentValues();
        values.Put(MediaStore.IMediaColumns.DisplayName, uniqueName);
        values.Put(MediaStore.IMediaColumns.MimeType, mime);
        values.Put(MediaStore.IMediaColumns.RelativePath, RelativeDirectory);
        values.Put(MediaStore.IMediaColumns.IsPending, 1);

        var uri = resolver.Insert(collection, values)
                  ?? throw new IOException("Could not create a Downloads entry.");
        try
        {
            using (var output = resolver.OpenOutputStream(uri) ?? throw new IOException("Could not open the Downloads entry for writing."))
            using (var input = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, useAsync: true))
            {
                await input.CopyToAsync(output, 1024 * 1024, ct).ConfigureAwait(false);
                output.Flush();
            }

            var done = new ContentValues();
            done.Put(MediaStore.IMediaColumns.IsPending, 0);
            resolver.Update(uri, done, null, null);

            return new ReceivedFileExport(
                $"{DisplayDirectory}/{uniqueName}",
                LocalPath: null,
                PlatformUri: uri.ToString(),
                DeleteSource: true);
        }
        catch
        {
            try { resolver.Delete(uri, null, null); } catch { /* best effort */ }
            throw;
        }
    }

    private static string BuildUniqueName(ContentResolver resolver, Android.Net.Uri collection, string fileName)
    {
        string safe = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safe)) safe = "file";
        string stem = Path.GetFileNameWithoutExtension(safe);
        string ext = Path.GetExtension(safe);

        string candidate = safe;
        for (int i = 1; i < 10_000; i++)
        {
            if (!Exists(resolver, collection, candidate)) return candidate;
            candidate = $"{stem} ({i}){ext}";
        }
        return $"{stem}_{Guid.NewGuid():N}{ext}";
    }

    private static bool Exists(ContentResolver resolver, Android.Net.Uri collection, string displayName)
    {
        try
        {
            using var cursor = resolver.Query(
                collection,
                new[] { "_id" },
                $"{MediaStore.IMediaColumns.DisplayName} = ? AND {MediaStore.IMediaColumns.RelativePath} = ?",
                new[] { displayName, RelativeDirectory },
                null);
            return cursor != null && cursor.MoveToFirst();
        }
        catch
        {
            // Some vendor implementations reject this query; a duplicate name still
            // cannot overwrite an existing file because MediaStore creates a new row.
            return false;
        }
    }

    public static string GetMimeType(string fileName)
    {
        string ext = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        if (ext.Length == 0) return "application/octet-stream";
        try
        {
            string? mime = MimeTypeMap.Singleton?.GetMimeTypeFromExtension(ext);
            if (!string.IsNullOrEmpty(mime)) return mime!;
        }
        catch { /* fall through */ }
        return ext switch
        {
            "mkv" => "video/x-matroska",
            "avi" => "video/x-msvideo",
            "apk" => "application/vnd.android.package-archive",
            "zip" => "application/zip",
            "7z" => "application/x-7z-compressed",
            "pdf" => "application/pdf",
            _ => "application/octet-stream",
        };
    }
}
