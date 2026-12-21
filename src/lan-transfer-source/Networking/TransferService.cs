using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace LanTransfer.Networking
{
    /// <summary>A contiguous byte range of a file handled by one TCP stream.</summary>
    public readonly record struct ChunkRange(long Offset, long Length);

    /// <summary>Deterministic chunk planning shared by sender and receiver.</summary>
    public static class TransferPlan
    {
        public const int MaxParallelStreams = 4;
        public const long TargetChunkSize = 8L * 1024 * 1024; // 8 MB

        /// <summary>
        /// Splits a file into 1..<see cref="MaxParallelStreams"/> contiguous ranges.
        /// Files up to 8 MB use a single stream; larger files get one stream per 8 MB,
        /// capped at four balanced streams. Both sides compute the same plan from the
        /// file size, so only the chunk index has to travel over the wire.
        /// </summary>
        public static ChunkRange[] ComputeChunks(long totalBytes)
        {
            if (totalBytes < 0) throw new ArgumentOutOfRangeException(nameof(totalBytes));

            int numChunks = (int)Math.Min(
                MaxParallelStreams,
                Math.Max(1L, (totalBytes + TargetChunkSize - 1) / TargetChunkSize));

            long baseSize = totalBytes / numChunks;
            long remainder = totalBytes % numChunks;

            var chunks = new ChunkRange[numChunks];
            long offset = 0;
            for (int i = 0; i < numChunks; i++)
            {
                long size = baseSize + (i < remainder ? 1 : 0);
                chunks[i] = new ChunkRange(offset, size);
                offset += size;
            }
            return chunks;
        }
    }

    /// <summary>Socket tuning shared by both ends of the data channel.</summary>
    internal static class TransferSocket
    {
        public const int IoBufferSize = 256 * 1024;       // 256 KB per stream
        public const int SocketBufferSize = 256 * 1024;   // request larger kernel buffers for bulk data

        public static void Configure(TcpClient client)
        {
            client.NoDelay = true;
            try
            {
                client.SendBufferSize = SocketBufferSize;
                client.ReceiveBufferSize = SocketBufferSize;
            }
            catch (SocketException) { /* the OS may refuse a buffer size; defaults still work */ }
        }
    }

    // =========================================================================
    // SENDER
    // =========================================================================

    /// <summary>
    /// Serves a single file to one receiver over 1-4 parallel TCP streams.
    ///
    /// The listener is bound in the constructor, so the port can be put into the
    /// file request *before* the peer is asked to accept. By the time the peer
    /// connects, the listener already exists and connections simply queue in the
    /// backlog - this removes the accept/connect race the original design had.
    ///
    /// Protocol per connection: the receiver writes a 4-byte little-endian chunk
    /// index, the sender streams exactly that range and closes the connection.
    /// Because each connection identifies its own range, stream order does not matter.
    /// </summary>
    public sealed class FileSender : IDisposable
    {
        private const int AcceptTimeoutMs = 30_000;   // wait for the receiver between connections
        private const int HeaderTimeoutMs = 5_000;    // wait for a connection to identify its chunk
        private const int WriteTimeoutMs  = 60_000;   // abort if a write makes no progress

        private readonly string _filePath;
        private readonly long _fileSize;
        private readonly ChunkRange[] _chunks;
        private readonly TcpListener _listener;
        private readonly int[] _claimed;
        private int _claimedCount;
        private long _bytesTransferred;
        private int _disposed;

        /// <summary>The TCP port the data listener is bound to.</summary>
        public int Port { get; }

        public long FileSize => _fileSize;

        public int ChunkCount => _chunks.Length;

        /// <summary>Progress callback: (bytesSent, totalBytes). Invoked from pool threads.</summary>
        public Action<long, long>? OnProgress { get; set; }

        public FileSender(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("A file path is required.", nameof(filePath));
            var info = new FileInfo(filePath);
            if (!info.Exists) throw new FileNotFoundException("The file to send was not found.", filePath);

            _filePath = filePath;
            _fileSize = info.Length;
            _chunks = TransferPlan.ComputeChunks(_fileSize);
            _claimed = new int[_chunks.Length];

            _listener = new TcpListener(IPAddress.Any, 0);
            _listener.Start(64);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        /// <summary>
        /// Accepts the receiver's chunk connections and streams the whole file.
        /// Completes when every byte has been written to the socket. Throws
        /// <see cref="TimeoutException"/> if the receiver never shows up, or
        /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled.
        /// </summary>
        public async Task SendAsync(CancellationToken ct = default)
        {
            if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(FileSender));

            using var transferCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            using var pendingCts = CancellationTokenSource.CreateLinkedTokenSource(transferCts.Token);
            var handlers = new List<Task>();

            try
            {
                while (Volatile.Read(ref _claimedCount) < _chunks.Length)
                {
                    TcpClient client;
                    using (var acceptCts = CancellationTokenSource.CreateLinkedTokenSource(pendingCts.Token))
                    {
                        acceptCts.CancelAfter(AcceptTimeoutMs);
                        try
                        {
                            client = await _listener.AcceptTcpClientAsync(acceptCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!pendingCts.IsCancellationRequested)
                        {
                            throw new TimeoutException("Timed out waiting for the receiver to connect.");
                        }
                    }

                    TransferSocket.Configure(client);
                    handlers.Add(HandleConnectionAsync(client, transferCts, pendingCts.Token));
                }

                // Every chunk has been claimed. Release any lingering bogus connections
                // that are still sitting in the header-read phase, then wait for the sends.
                pendingCts.Cancel();
                await Task.WhenAll(handlers).ConfigureAwait(false);
            }
            catch
            {
                try { transferCts.Cancel(); } catch { /* ignore */ }
                SafeStopListener();
                try { await Task.WhenAll(handlers).ConfigureAwait(false); } catch { /* observe all */ }
                throw;
            }
            finally
            {
                SafeStopListener();
            }
        }

        private async Task HandleConnectionAsync(
            TcpClient client, CancellationTokenSource transferCts, CancellationToken pendingToken)
        {
            using (client)
            {
                int index;
                try
                {
                    using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(pendingToken);
                    headerCts.CancelAfter(HeaderTimeoutMs);
                    byte[] header = new byte[4];
                    int n = await ReadExactAsync(client.GetStream(), header, 4, headerCts.Token).ConfigureAwait(false);
                    if (n < 4) return;
                    index = BitConverter.ToInt32(header, 0);
                }
                catch (OperationCanceledException) { return; }
                catch (IOException) { return; }
                catch (SocketException) { return; }
                catch (ObjectDisposedException) { return; }

                if (index < 0 || index >= _chunks.Length) return;
                if (Interlocked.Exchange(ref _claimed[index], 1) != 0) return; // duplicate connection
                Interlocked.Increment(ref _claimedCount);

                try
                {
                    await SendChunkAsync(client, _chunks[index], transferCts.Token).ConfigureAwait(false);
                }
                catch
                {
                    // A failed chunk invalidates the whole file; abort the sibling streams.
                    try { transferCts.Cancel(); } catch { /* ignore */ }
                    throw;
                }
            }
        }

        private async Task SendChunkAsync(TcpClient client, ChunkRange range, CancellationToken ct)
        {
            var stream = client.GetStream();
            await using var fs = new FileStream(
                _filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                TransferSocket.IoBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            fs.Seek(range.Offset, SeekOrigin.Begin);

            byte[] buffer = ArrayPool<byte>.Shared.Rent(TransferSocket.IoBufferSize);
            try
            {
                long remaining = range.Length;
                while (remaining > 0)
                {
                    ct.ThrowIfCancellationRequested();

                    int toRead = (int)Math.Min(buffer.Length, remaining);
                    int read = await fs.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
                    if (read <= 0)
                        throw new IOException("The file changed or could not be read while it was being sent.");

                    using (var writeCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        writeCts.CancelAfter(WriteTimeoutMs);
                        try
                        {
                            await stream.WriteAsync(buffer.AsMemory(0, read), writeCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            throw new IOException("The receiver stopped responding.");
                        }
                    }

                    remaining -= read;
                    long done = Interlocked.Add(ref _bytesTransferred, read);
                    OnProgress?.Invoke(done, _fileSize);
                }

                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private static async Task<int> ReadExactAsync(
            NetworkStream stream, byte[] buffer, int count, CancellationToken ct)
        {
            int offset = 0;
            while (offset < count)
            {
                int n = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), ct).ConfigureAwait(false);
                if (n == 0) return offset;
                offset += n;
            }
            return offset;
        }

        private void SafeStopListener()
        {
            try { _listener.Stop(); } catch { /* ignore */ }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            SafeStopListener();
        }
    }

    // =========================================================================
    // RECEIVER
    // =========================================================================

    /// <summary>
    /// Downloads a file from a <see cref="FileSender"/> using parallel streams and
    /// atomically moves it into place once every byte has arrived. On any failure or
    /// cancellation the partial ".part" file is removed.
    /// </summary>
    public static class FileReceiver
    {
        private const int ConnectTimeoutMs = 10_000;
        private const int ReadTimeoutMs    = 60_000;   // abort if the sender goes silent

        private sealed class ProgressCounter
        {
            public readonly long Total;
            public readonly Action<long, long>? Callback;
            private long _bytes;

            public ProgressCounter(long total, Action<long, long>? callback)
            {
                Total = total;
                Callback = callback;
            }

            public void Add(int count)
            {
                long done = Interlocked.Add(ref _bytes, count);
                Callback?.Invoke(done, Total);
            }
        }

        /// <summary>
        /// Receives <paramref name="fileSize"/> bytes from <paramref name="senderIp"/>:<paramref name="port"/>
        /// and writes them to <paramref name="destPath"/> (which must not exist yet).
        /// </summary>
        public static async Task ReceiveAsync(
            string senderIp, int port, string destPath, long fileSize,
            Action<long, long>? onProgress = null, CancellationToken ct = default)
        {
            if (fileSize < 0) throw new ArgumentOutOfRangeException(nameof(fileSize));
            if (fileSize > Protocol.ProtocolLimits.MaxFileSizeBytes)
                throw new ArgumentOutOfRangeException(nameof(fileSize), "File is larger than the supported limit.");
            if (string.IsNullOrWhiteSpace(senderIp)) throw new ArgumentException("Sender address is required.", nameof(senderIp));
            if (port <= 0 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            if (string.IsNullOrWhiteSpace(destPath)) throw new ArgumentException("Destination path is required.", nameof(destPath));

            string? directory = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            // A unique temp name next to the destination keeps the final move atomic
            // and avoids clashing with other transfers writing to the same folder.
            string tempPath = destPath + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
            var chunks = TransferPlan.ComputeChunks(fileSize);
            var counter = new ProgressCounter(fileSize, onProgress);
            bool moved = false;

            try
            {
                using (var fs = new FileStream(
                    tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                    FileOptions.Asynchronous | FileOptions.RandomAccess))
                {
                    fs.SetLength(fileSize);
                    SafeFileHandle handle = fs.SafeFileHandle;

                    var tasks = new Task[chunks.Length];
                    for (int i = 0; i < chunks.Length; i++)
                    {
                        int index = i;
                        tasks[i] = ReceiveChunkAsync(senderIp, port, handle, chunks[index], index, counter, ct);
                    }

                    try
                    {
                        await Task.WhenAll(tasks).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Wait for every stream to stop touching the file before cleanup.
                        try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { /* observe all */ }
                        throw;
                    }

                    await fs.FlushAsync(ct).ConfigureAwait(false);
                }

                File.Move(tempPath, destPath);
                moved = true;
            }
            catch
            {
                if (!moved) TryDelete(tempPath);
                throw;
            }
        }

        private static async Task ReceiveChunkAsync(
            string senderIp, int port, SafeFileHandle handle, ChunkRange range, int index,
            ProgressCounter counter, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            using var client = new TcpClient();
            TransferSocket.Configure(client);

            using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connectCts.CancelAfter(ConnectTimeoutMs);
                try
                {
                    await client.ConnectAsync(senderIp, port, connectCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TimeoutException($"Could not connect to the sender at {senderIp}:{port}.");
                }
                catch (SocketException ex)
                {
                    throw new IOException($"Could not connect to the sender at {senderIp}:{port} ({ex.SocketErrorCode}).", ex);
                }
            }

            var stream = client.GetStream();

            // Tell the sender which chunk this stream carries.
            byte[] header = BitConverter.GetBytes(index);
            await stream.WriteAsync(header, ct).ConfigureAwait(false);

            long offset = range.Offset;
            long remaining = range.Length;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(TransferSocket.IoBufferSize);
            try
            {
                while (remaining > 0)
                {
                    int toRead = (int)Math.Min(buffer.Length, remaining);
                    int read;
                    using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        readCts.CancelAfter(ReadTimeoutMs);
                        try
                        {
                            read = await stream.ReadAsync(buffer.AsMemory(0, toRead), readCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            throw new IOException("The transfer stalled: the sender stopped sending data.");
                        }
                    }

                    if (read <= 0)
                        throw new IOException("The sender closed the connection before the file was fully received.");

                    // Positioned writes are thread-safe, so all streams can share one file handle.
                    await RandomAccess.WriteAsync(handle, buffer.AsMemory(0, read), offset, ct).ConfigureAwait(false);

                    offset += read;
                    remaining -= read;
                    counter.Add(read);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
        }
    }
}
