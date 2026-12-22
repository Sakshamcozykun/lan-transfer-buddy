using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace LanTransfer.Utils
{
    /// <summary>
    /// Computes SHA-256 checksums asynchronously using streaming to keep
    /// memory usage constant regardless of file size.
    /// </summary>
    public static class ChecksumHelper
    {
        private const int BufferSize = 256 * 1024; // 256 KB
        private const int HashChunkSize = 1024 * 1024; // 1 MB granularity for progress

        /// <summary>
        /// Returns the lower-case SHA-256 hex string for the given file.
        /// </summary>
        public static async Task<string> ComputeSha256Async(
            string filePath, CancellationToken ct = default)
        {
            using var sha = SHA256.Create();
            await using var fs = new FileStream(
                filePath, FileMode.Open, FileAccess.Read,
                FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

            var buffer = new byte[BufferSize];
            int bytesRead;
            while ((bytesRead = await fs.ReadAsync(buffer.AsMemory(0, BufferSize), ct).ConfigureAwait(false)) > 0)
            {
                sha.TransformBlock(buffer, 0, bytesRead, null, 0);
            }

            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }

        /// <summary>
        /// Same as <see cref="ComputeSha256Async(string, CancellationToken)"/> and additionally
        /// reports progress (bytes hashed, total bytes) roughly once per megabyte.
        /// </summary>
        public static async Task<string> ComputeSha256Async(
            string filePath, IProgress<long>? progress, CancellationToken ct = default)
        {
            using var sha = SHA256.Create();
            await using var fs = new FileStream(
                filePath, FileMode.Open, FileAccess.Read,
                FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

            long total = fs.Length;
            long hashed = 0;
            long nextReport = 0;
            var buffer = new byte[BufferSize];
            int bytesRead;
            while ((bytesRead = await fs.ReadAsync(buffer.AsMemory(0, BufferSize), ct).ConfigureAwait(false)) > 0)
            {
                sha.TransformBlock(buffer, 0, bytesRead, null, 0);
                hashed += bytesRead;
                if (progress != null && hashed >= nextReport)
                {
                    progress.Report(hashed);
                    nextReport = hashed + HashChunkSize;
                }
            }

            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            progress?.Report(total);
            return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }

        /// <summary>Returns true when the string is a 64-character hexadecimal SHA-256 digest.</summary>
        public static bool IsValidSha256(string? value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 64) return false;
            foreach (char c in value)
            {
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }
            return true;
        }

        /// <summary>
        /// Returns a human-readable file size string (e.g. "2.5 GB").
        /// </summary>
        public static string FormatFileSize(long bytes)
        {
            if (bytes < 0) bytes = 0;
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            double size = bytes;
            while (size >= 1024 && i < suffixes.Length - 1)
            {
                size /= 1024;
                i++;
            }
            return i == 0 ? $"{bytes} B" : $"{size:0.##} {suffixes[i]}";
        }
    }
}
