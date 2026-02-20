using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace LanTransfer.Networking
{
    /// <summary>
    /// Handles the actual file data transfer using parallel TCP streams.
    /// The sender listens on a port; the receiver connects with up to 4 streams.
    /// Each stream handles a contiguous byte range (chunk).
    /// </summary>
    public class TransferService
    {
        // === Configuration ====================================================
        private const int DefaultChunkSize  = 8 * 1024 * 1024;  // 8 MB
        private const int IoBufferSize      = 256 * 1024;        // 256 KB
        private const int MaxParallelStreams = 4;

        // === Progress callback ================================================
        private long _totalBytes;
        private long _bytesTransferred;

        /// <summary>Progress callback: (bytesTransferred, totalBytes).</summary>
        public Action<long, long>? OnProgress;

        // =====================================================================
        // SENDER
        // =====================================================================

        /// <summary>
        /// Listens on <paramref name="port"/> and serves the file to connecting peers.
        /// Expects exactly <see cref="MaxParallelStreams"/> connections, one per chunk range.
        /// </summary>
        public async Task SendFileAsync(
            string filePath, int port, CancellationToken ct)
        {
            var fileInfo = new FileInfo(filePath);
            _totalBytes = fileInfo.Length;
            _bytesTransferred = 0;

            var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();

            try
            {
                var chunks = ComputeChunks(_totalBytes);
                var tasks  = new Task[chunks.Length];

                for (int i = 0; i < chunks.Length; i++)
                {
                    var client = await listener.AcceptTcpClientAsync(ct);
                    ConfigureSocket(client);
                    var (offset, length) = chunks[i];
                    tasks[i] = SendChunkAsync(client, filePath, offset, length, ct);
                }

                await Task.WhenAll(tasks);
            }
            finally
            {
                listener.Stop();
            }
        }

        private async Task SendChunkAsync(
            TcpClient client, string filePath, long offset, long length, CancellationToken ct)
        {
            try
            {
                await using var ns = client.GetStream();
                await using var fs = new FileStream(
                    filePath, FileMode.Open, FileAccess.Read,
                    FileShare.Read, IoBufferSize,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);

                fs.Seek(offset, SeekOrigin.Begin);
                var buffer = new byte[IoBufferSize];
                long remaining = length;

                while (remaining > 0 && !ct.IsCancellationRequested)
                {
                    int toRead = (int)Math.Min(IoBufferSize, remaining);
                    int read = await fs.ReadAsync(buffer.AsMemory(0, toRead), ct);
                    if (read == 0) break;

                    await ns.WriteAsync(buffer.AsMemory(0, read), ct);
                    remaining -= read;

                    Interlocked.Add(ref _bytesTransferred, read);
                    OnProgress?.Invoke(Interlocked.Read(ref _bytesTransferred), _totalBytes);
                }

                await ns.FlushAsync(ct);
            }
            finally
            {
                client.Dispose();
            }
        }

        // =====================================================================
        // RECEIVER
        // =====================================================================

        /// <summary>
        /// Connects to the sender on <paramref name="senderIp"/>:<paramref name="port"/>
        /// with parallel streams and reassembles the file.
        /// </summary>
        public async Task ReceiveFileAsync(
            string senderIp, int port, string destPath, long fileSize, CancellationToken ct)
        {
            _totalBytes = fileSize;
            _bytesTransferred = 0;

            // Pre-allocate the destination file
            string tempPath = destPath + ".tmp";
            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write,
                             FileShare.None, IoBufferSize, FileOptions.Asynchronous))
            {
                fs.SetLength(fileSize);
            }

            var chunks = ComputeChunks(fileSize);
            var tasks  = new Task[chunks.Length];

            for (int i = 0; i < chunks.Length; i++)
            {
                var (offset, length) = chunks[i];
                tasks[i] = ReceiveChunkAsync(senderIp, port, tempPath, offset, length, ct);
            }

            await Task.WhenAll(tasks);

            // Rename temp file to final destination
            if (File.Exists(destPath)) File.Delete(destPath);
            File.Move(tempPath, destPath);
        }

        private async Task ReceiveChunkAsync(
            string senderIp, int port, string tempPath,
            long offset, long length, CancellationToken ct)
        {
            using var client = new TcpClient();
            ConfigureSocket(client);
            await client.ConnectAsync(senderIp, port, ct);
            await using var ns = client.GetStream();

            await using var fs = new FileStream(
                tempPath, FileMode.Open, FileAccess.Write,
                FileShare.ReadWrite, IoBufferSize, FileOptions.Asynchronous);

            fs.Seek(offset, SeekOrigin.Begin);
            var buffer = new byte[IoBufferSize];
            long remaining = length;

            while (remaining > 0 && !ct.IsCancellationRequested)
            {
                int toRead = (int)Math.Min(IoBufferSize, remaining);
                int read = await ns.ReadAsync(buffer.AsMemory(0, toRead), ct);
                if (read == 0) break;

                // FileStream with specific position — lock-free because each
                // chunk writes to a non-overlapping region.
                await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                remaining -= read;

                Interlocked.Add(ref _bytesTransferred, read);
                OnProgress?.Invoke(Interlocked.Read(ref _bytesTransferred), _totalBytes);
            }
        }

        // === Helpers ==========================================================

        /// <summary>Splits a file into up to <see cref="MaxParallelStreams"/> chunk ranges.</summary>
        private static (long Offset, long Length)[] ComputeChunks(long totalBytes)
        {
            int numChunks = Math.Min(MaxParallelStreams,
                (int)Math.Max(1, (totalBytes + DefaultChunkSize - 1) / DefaultChunkSize));

            long baseSize  = totalBytes / numChunks;
            long remainder = totalBytes % numChunks;

            var chunks = new (long, long)[numChunks];
            long offset = 0;
            for (int i = 0; i < numChunks; i++)
            {
                long size = baseSize + (i < remainder ? 1 : 0);
                chunks[i] = (offset, size);
                offset += size;
            }
            return chunks;
        }

        private static void ConfigureSocket(TcpClient client)
        {
            client.SendBufferSize    = 64 * 1024;
            client.ReceiveBufferSize = 64 * 1024;
            client.NoDelay           = true;
        }
    }
}
