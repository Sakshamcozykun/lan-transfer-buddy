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

        /// <summary>
        /// Returns the SHA-256 hex string for the given file.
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
            while ((bytesRead = await fs.ReadAsync(buffer.AsMemory(0, BufferSize), ct)) > 0)
            {
                sha.TransformBlock(buffer, 0, bytesRead, null, 0);
            }

            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return BitConverter.ToString(sha.Hash!).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>
        /// Computes SHA-256 for a file that is still being written, reading up
        /// to <paramref name="length"/> bytes.
        /// </summary>
        public static async Task<string> ComputeSha256Async(
            string filePath, long length, CancellationToken ct = default)
        {
            using var sha = SHA256.Create();
            await using var fs = new FileStream(
                filePath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

            var buffer = new byte[BufferSize];
            long remaining = length;

            while (remaining > 0)
            {
                int toRead = (int)Math.Min(BufferSize, remaining);
                int bytesRead = await fs.ReadAsync(buffer.AsMemory(0, toRead), ct);
                if (bytesRead == 0) break;
                sha.TransformBlock(buffer, 0, bytesRead, null, 0);
                remaining -= bytesRead;
            }

            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return BitConverter.ToString(sha.Hash!).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>
        /// Returns a human-readable file size string (e.g. "2.5 GB").
        /// </summary>
        public static string FormatFileSize(long bytes)
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            double size = bytes;
            while (size >= 1024 && i < suffixes.Length - 1)
            {
                size /= 1024;
                i++;
            }
            return $"{size:0.##} {suffixes[i]}";
        }
    }
}
