using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace LanTransfer.Networking
{
    /// <summary>
    /// V2 sender: serves 1 MiB blocks on demand to one receiver over as many TCP
    /// connections as the receiver opens (1..N). Blocks are pull-scheduled by the
    /// receiver, so there are no straggler streams, and the sender hashes each
    /// block while sending it (no pre-pass over the file).
    ///
    /// The listener is bound in the constructor so its port can travel in the
    /// file request before the peer accepts.
    /// </summary>
    public sealed class FileSender : IDisposable
    {
        private const int AcceptPollMs = 50;
        private const int IdleTimeoutMs = 60_000;
        private const int ClientDrainMs = 5_000;
        private const int ManifestReadTimeoutMs = 30_000;
        private const int HandshakeTimeoutMs = 10_000;

        private readonly string _filePath;
        private readonly long _fileSize;
        private readonly string _fileId;
        private readonly int _blockCount;
        private readonly SafeFileHandle _handle;
        private readonly TcpListener _listener;
        private readonly int[] _claimed;            // 0 = still needed, 1 = resumed or served
        private readonly string?[] _blockHashes;    // lower-case SHA-256 per block, filled as blocks are handled
        private readonly object _gate = new();
        private readonly List<Task> _handlers = new();
        private readonly List<TcpClient> _clients = new();
        private readonly TaskCompletionSource _allServed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _doneCount;                     // resumed + served blocks (includes duplicates never counted)
        private int _manifestSeen;
        private int _streamsUsed;
        private long _bytesTransferred;
        private long _lastActivityTicks;
        private int _disposed;

        /// <summary>The TCP port the data listener is bound to.</summary>
        public int Port { get; }

        public long FileSize => _fileSize;

        /// <summary>Cheap content fingerprint the receiver stores to resume this file later.</summary>
        public string FileId => _fileId;

        public int BlockCount => _blockCount;

        /// <summary>Number of authenticated v2 connections the receiver used.</summary>
        public int StreamsUsed => Volatile.Read(ref _streamsUsed);

        /// <summary>Root over all per-block hashes. Non-null once <see cref="SendAsync"/> completes.</summary>
        public string? RootHash { get; private set; }

        /// <summary>Progress callback: (bytes handled including resumed blocks, totalBytes).</summary>
        public Action<long, long>? OnProgress { get; set; }

        public FileSender(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("A file path is required.", nameof(filePath));
            var info = new FileInfo(filePath);
            if (!info.Exists) throw new FileNotFoundException("The file to send was not found.", filePath);

            _filePath = Path.GetFullPath(filePath);
            _fileSize = info.Length;
            _fileId = TransferProtocol.ComputeFileId(_filePath);
            _blockCount = TransferProtocol.BlockCount(_fileSize);
            _claimed = new int[_blockCount];
            _blockHashes = new string?[_blockCount];

            _handle = File.OpenHandle(
                _filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            _listener = new TcpListener(IPAddress.Any, 0);
            _listener.Start(128);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _lastActivityTicks = Stopwatch.GetTimestamp();
        }

        /// <summary>
        /// Accepts receiver connections and serves blocks until every block has either
        /// been validated from a resume manifest or written to a connection.
        /// Throws <see cref="TimeoutException"/> when no progress happens for too long and
        /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled.
        /// </summary>
        public async Task SendAsync(CancellationToken ct = default)
        {
            if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(FileSender));

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            CancellationToken token = linked.Token;
            using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(token);

            try
            {
                while (!_allServed.Task.IsCompleted)
                {
                    token.ThrowIfCancellationRequested();

                    TcpClient client;
                    using (var acceptCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        acceptCts.CancelAfter(AcceptPollMs);
                        try
                        {
                            client = await _listener.AcceptTcpClientAsync(acceptCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!token.IsCancellationRequested)
                        {
                            if (_allServed.Task.IsCompleted) break;
                            CheckIdle();
                            continue;
                        }
                        catch (SocketException) when (token.IsCancellationRequested) { break; }
                        catch (ObjectDisposedException) when (token.IsCancellationRequested) { break; }
                    }

                    try { client.NoDelay = true; } catch { /* socket may already be gone */ }

                    lock (_gate)
                    {
                        _clients.Add(client);
                        _handlers.Add(HandleConnectionAsync(client, token, handshakeCts.Token));
                    }
                }

                // Every block has a hash now, either from a validated resume or from serving it.
                RootHash = TransferProtocol.MerkleRoot(_blockHashes!);

                // Stop accepting new connections and release connections that never completed
                // the handshake (silent/bogus clients). Serving connections keep going until the
                // receiver has read every block it requested and closes its side.
                SafeStopListener();
                try { handshakeCts.Cancel(); } catch { /* ignore */ }
                Task handlers = SnapshotHandlers();
                try
                {
                    await handlers.WaitAsync(TimeSpan.FromMilliseconds(ClientDrainMs), CancellationToken.None).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    CloseAllClients();
                    try { await handlers.ConfigureAwait(false); } catch { /* handlers observe their own errors */ }
                }
            }
            catch
            {
                SafeStopListener();
                CloseAllClients();
                Task handlers = SnapshotHandlers();
                try { await handlers.WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None).ConfigureAwait(false); }
                catch { /* best effort */ }
                throw;
            }
            finally
            {
                SafeStopListener();
            }
        }

        // === Connections ======================================================

        private async Task HandleConnectionAsync(TcpClient client, CancellationToken ct, CancellationToken handshakeToken)
        {
            try
            {
                using (client)
                {
                    NetworkStream stream = client.GetStream();
                    byte[] handshake = new byte[5];
                    using (var hs = CancellationTokenSource.CreateLinkedTokenSource(handshakeToken))
                    {
                        hs.CancelAfter(HandshakeTimeoutMs);
                        if (!await TransferIo.ReadExactOrEofAsync(stream, handshake.AsMemory(0, 5), hs.Token).ConfigureAwait(false))
                            return; // silent or truncated client
                    }
                    if (!handshake.AsSpan(0, 4).SequenceEqual(TransferProtocol.Magic))
                        return; // not a v2 receiver (or garbage)
                    Interlocked.Increment(ref _streamsUsed);

                    byte role = handshake[4];
                    if (role == TransferProtocol.RoleCoordinator)
                    {
                        if (!await HandleManifestAsync(stream, ct).ConfigureAwait(false)) return;
                    }
                    else if (role != TransferProtocol.RoleWorker)
                    {
                        return;
                    }

                    await ServeAsync(stream, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                lock (_gate) _clients.Remove(client);
            }
        }

        /// <summary>
        /// Reads the coordinator's resume manifest (block index + receiver's hash for
        /// every block it already holds), verifies each block against the sender's file,
        /// and answers with one ack byte. Returns true when this connection should serve.
        /// </summary>
        private async Task<bool> HandleManifestAsync(NetworkStream stream, CancellationToken ct)
        {
            int count;
            var indices = new List<int>();
            var hashes = new List<string>();

            using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                readCts.CancelAfter(ManifestReadTimeoutMs);
                CancellationToken readToken = readCts.Token;

                byte[] countBuf = new byte[4];
                if (!await TransferIo.ReadExactOrEofAsync(stream, countBuf.AsMemory(0, 4), readToken).ConfigureAwait(false))
                    return false;
                count = BinaryPrimitives.ReadInt32LittleEndian(countBuf);
                if (count < 0 || count > _blockCount || count > TransferProtocol.MaxResumeManifestEntries)
                {
                    await TrySendAckAsync(stream, TransferProtocol.AckResumeRejected, ct).ConfigureAwait(false);
                    return false;
                }

                if (count > 0)
                {
                    var seen = new HashSet<int>();
                    byte[] entry = new byte[4 + TransferProtocol.BlockHashBytes];
                    for (int i = 0; i < count; i++)
                    {
                        if (!await TransferIo.ReadExactOrEofAsync(stream, entry.AsMemory(0, entry.Length), readToken).ConfigureAwait(false))
                            return false;
                        int index = BinaryPrimitives.ReadInt32LittleEndian(entry.AsSpan(0, 4));
                        if (index < 0 || index >= _blockCount || !seen.Add(index))
                        {
                            await TrySendAckAsync(stream, TransferProtocol.AckResumeRejected, ct).ConfigureAwait(false);
                            return false;
                        }
                        indices.Add(index);
                        hashes.Add(Convert.ToHexString(entry.AsSpan(4, TransferProtocol.BlockHashBytes)).ToLowerInvariant());
                    }
                }
            }

            if (count == 0)
            {
                await stream.WriteAsync(new[] { TransferProtocol.AckResumeAccepted }, ct).ConfigureAwait(false);
                return true;
            }

            // Only one resume manifest may claim blocks; any later one starts fresh.
            if (Interlocked.Exchange(ref _manifestSeen, 1) != 0)
            {
                await TrySendAckAsync(stream, TransferProtocol.AckResumeRejected, ct).ConfigureAwait(false);
                return false;
            }

            // Verify every claimed block against the real file (parallel disk reads + SHA-256).
            var computed = new string?[count];
            int mismatch = 0;
            var parallel = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8),
                CancellationToken = ct
            };
            await Parallel.ForEachAsync(Enumerable.Range(0, count), parallel, async (i, token) =>
            {
                if (Volatile.Read(ref mismatch) != 0) return;
                byte[] buffer = TransferBuffers.Shared.Rent();
                try
                {
                    int len = TransferProtocol.BlockLength(_fileSize, indices[i], _blockCount);
                    if (len > 0) await ReadBlockIntoAsync(_handle, indices[i], buffer, len, token).ConfigureAwait(false);
                    string actual = TransferProtocol.HashBlock(buffer.AsSpan(0, len));
                    if (!string.Equals(actual, hashes[i], StringComparison.Ordinal))
                    {
                        Interlocked.Exchange(ref mismatch, 1);
                        return;
                    }
                    computed[i] = actual;
                }
                finally
                {
                    TransferBuffers.Shared.Return(buffer);
                }
            }).ConfigureAwait(false);

            if (Volatile.Read(ref mismatch) != 0)
            {
                await TrySendAckAsync(stream, TransferProtocol.AckResumeRejected, ct).ConfigureAwait(false);
                return false;
            }

            long resumedBytes = 0;
            for (int i = 0; i < indices.Count; i++)
            {
                int index = indices[i];
                Volatile.Write(ref _blockHashes[index], computed[i]!);
                resumedBytes += TransferProtocol.BlockLength(_fileSize, index, _blockCount);
                if (Interlocked.Exchange(ref _claimed[index], 1) == 0)
                    Interlocked.Increment(ref _doneCount);
            }

            long totalDone = Interlocked.Add(ref _bytesTransferred, resumedBytes);
            Volatile.Write(ref _lastActivityTicks, Stopwatch.GetTimestamp());
            await stream.WriteAsync(new[] { TransferProtocol.AckResumeAccepted }, ct).ConfigureAwait(false);
            OnProgress?.Invoke(totalDone, _fileSize);

            if (Volatile.Read(ref _doneCount) >= _blockCount)
                _allServed.TrySetResult();
            return true;
        }

        /// <summary>
        /// Serves pipelined block requests until the client closes, a request is invalid, or all
        /// blocks are done. Two buffers per connection let the sender hash the current block while
        /// it is being written and read the next requested block from disk into the spare buffer
        /// during the same write (whenever that request has already arrived, so pipeline depth 1
        /// still works without deadlocking).
        /// </summary>
        private async Task ServeAsync(NetworkStream stream, CancellationToken ct)
        {
            byte[] bufferA = TransferBuffers.Shared.Rent();
            byte[] bufferB = TransferBuffers.Shared.Rent();
            byte[] request = new byte[4];
            byte[] nextRequest = new byte[4];
            try
            {
                byte[] current = bufferA;
                byte[] spare = bufferB;
                int index = -1;
                int len = 0;
                bool havePrefetched = false;

                while (!ct.IsCancellationRequested)
                {
                    if (!havePrefetched)
                    {
                        if (!await TransferIo.ReadExactOrEofAsync(stream, request.AsMemory(0, 4), ct).ConfigureAwait(false))
                            break;
                        index = BinaryPrimitives.ReadInt32LittleEndian(request);
                        if ((uint)index >= (uint)_blockCount) break; // out-of-range request: drop this connection
                        len = TransferProtocol.BlockLength(_fileSize, index, _blockCount);
                        if (len > 0)
                            await ReadBlockIntoAsync(_handle, index, current, len, ct).ConfigureAwait(false);
                    }
                    havePrefetched = false;

                    // Start the socket write first, then hash the same buffer while it is in flight.
                    Task? writeTask = len > 0 ? stream.WriteAsync(current.AsMemory(0, len), ct).AsTask() : null;
                    string? known;
                    if (len == 0)
                    {
                        known = TransferProtocol.HashBlock(ReadOnlySpan<byte>.Empty);
                    }
                    else
                    {
                        known = Volatile.Read(ref _blockHashes[index]);
                        if (known == null)
                            known = TransferProtocol.HashBlock(current.AsSpan(0, len));
                    }

                    // If the next request is already buffered, load its block into the spare buffer
                    // while the current write and hash are still running.
                    bool peerDone = false;
                    bool nextPrefetched = false;
                    int nextIndex = -1;
                    int nextLen = 0;
                    Task? nextReadTask = null;
                    if (writeTask != null && stream.DataAvailable)
                    {
                        if (await TransferIo.ReadExactOrEofAsync(stream, nextRequest.AsMemory(0, 4), ct).ConfigureAwait(false))
                        {
                            int idx = BinaryPrimitives.ReadInt32LittleEndian(nextRequest);
                            if ((uint)idx < (uint)_blockCount)
                            {
                                int nlen = TransferProtocol.BlockLength(_fileSize, idx, _blockCount);
                                nextIndex = idx;
                                nextLen = nlen;
                                nextPrefetched = true;
                                if (nlen > 0)
                                    nextReadTask = ReadBlockIntoAsync(_handle, idx, spare, nlen, ct);
                            }
                            else
                            {
                                peerDone = true;
                            }
                        }
                        else
                        {
                            peerDone = true;
                        }
                    }

                    try
                    {
                        if (writeTask != null) await writeTask.ConfigureAwait(false);
                        if (nextReadTask != null) await nextReadTask.ConfigureAwait(false);
                    }
                    catch
                    {
                        if (nextReadTask != null) { try { await nextReadTask.ConfigureAwait(false); } catch { /* observe */ } }
                        throw;
                    }

                    Volatile.Write(ref _blockHashes[index], known!); // also records the empty-block hash for 0-byte files
                    RecordServed(index, len);

                    if (peerDone) break;
                    if (nextPrefetched)
                    {
                        (current, spare) = (spare, current);
                        index = nextIndex;
                        len = nextLen;
                        havePrefetched = true;
                    }
                }
            }
            finally
            {
                TransferBuffers.Shared.Return(bufferA);
                TransferBuffers.Shared.Return(bufferB);
            }
        }

        private void RecordServed(int index, int len)
        {
            if (Interlocked.Exchange(ref _claimed[index], 1) == 0)
            {
                int done = Interlocked.Increment(ref _doneCount);
                long bytes = Interlocked.Add(ref _bytesTransferred, len);
                Volatile.Write(ref _lastActivityTicks, Stopwatch.GetTimestamp());
                OnProgress?.Invoke(bytes, _fileSize);
                if (done >= _blockCount)
                    _allServed.TrySetResult();
                // Keep serving until the receiver closes this connection: it may still be
                // reading requests that were pipelined before the final block was claimed.
            }
        }

        private static async Task ReadBlockIntoAsync(
            SafeFileHandle handle, int blockIndex, byte[] buffer, int len, CancellationToken ct)
        {
            long offset = TransferProtocol.BlockOffset(blockIndex);
            int readTotal = 0;
            while (readTotal < len)
            {
                int n = await RandomAccess.ReadAsync(
                    handle, buffer.AsMemory(readTotal, len - readTotal), offset + readTotal, ct).ConfigureAwait(false);
                if (n <= 0)
                    throw new IOException("The file changed or could not be read while it was being sent.");
                readTotal += n;
            }
        }

        private void CheckIdle()
        {
            if (_allServed.Task.IsCompleted) return;
            long last = Volatile.Read(ref _lastActivityTicks);
            if (Stopwatch.GetElapsedTime(last).TotalMilliseconds <= IdleTimeoutMs) return;
            if (Volatile.Read(ref _doneCount) == 0)
                throw new TimeoutException("Timed out waiting for the receiver to connect.");
            throw new TimeoutException("The receiver stopped responding.");
        }

        private static async Task TrySendAckAsync(NetworkStream stream, byte ack, CancellationToken ct)
        {
            try { await stream.WriteAsync(new[] { ack }, ct).ConfigureAwait(false); }
            catch { /* the receiver may already have hung up */ }
        }

        private Task SnapshotHandlers()
        {
            lock (_gate) return Task.WhenAll(_handlers.ToArray());
        }

        private void CloseAllClients()
        {
            TcpClient[] clients;
            lock (_gate) clients = _clients.ToArray();
            foreach (TcpClient c in clients)
            {
                try { c.Close(); } catch { /* ignore */ }
            }
        }

        private void SafeStopListener()
        {
            try { _listener.Stop(); } catch { /* ignore */ }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            SafeStopListener();
            CloseAllClients();
            try { _handle.Dispose(); } catch { /* ignore */ }
        }
    }
}
