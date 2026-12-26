using System.Threading;
using System.Threading.Tasks;

namespace LanTransfer.App
{
    /// <summary>Detail shown in the accept / decline sheet for an incoming file.</summary>
    public sealed record IncomingTransferInfo(
        string SenderName,
        string FileName,
        long FileSize,
        string FileSizeText,
        string DestinationPath,
        long PartialBytes,
        bool IsResume)
    {
        public string ResumeText => IsResume
            ? $"{FormatBytes(PartialBytes)} from an earlier attempt is already here and will be resumed."
            : string.Empty;

        private static string FormatBytes(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }
            return unit == 0 ? $"{value:0} {units[unit]}" : $"{value:0.0} {units[unit]}";
        }
    }

    /// <summary>A verified file that is ready to open or share.</summary>
    public sealed record SavedTransfer(
        string FileName,
        string DisplayPath,
        string? LocalPath,
        string? PlatformUri,
        long FileSize);

    /// <summary>Result of moving a verified file from the app workspace to user-visible storage.</summary>
    public sealed record ReceivedFileExport(
        string DisplayPath,
        string? LocalPath,
        string? PlatformUri = null,
        bool DeleteSource = false);

    /// <summary>
    /// Platform storage hook. The coordinator receives into a persistent app workspace
    /// (so resume survives), then asks the platform to publish the verified file to the
    /// user's visible downloads location.
    /// </summary>
    public interface IReceivedFileStore
    {
        Task<ReceivedFileExport> ExportAsync(string localPath, string fileName, CancellationToken ct = default);
    }
}
