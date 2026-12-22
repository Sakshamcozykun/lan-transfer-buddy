using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LanTransfer.Protocol;
using LanTransfer.Utils;
using Microsoft.Win32.SafeHandles;

namespace LanTransfer.Networking
{
    /// <summary>Knobs for a v2 receive. Every field has a sensible default.</summary>
    public sealed class ReceiveOptions
    {
        /// <summary>Sender's cheap content fingerprint (see <see cref="FileSender.FileId"/>). Required for resume.</summary>
        public string FileId { get; set; } = string.Empty;

        /// <summary>Original (sanitized) file name, used to name partial files.</summary>
        public string OriginalFileName { get; set; } = string.Empty;

        /// <summary>Keep the partial file + block hashes when a transfer fails and resume on the next attempt.</summary>
        public bool AllowResume { get; set; }

        /// <summary>Keep the partial file + block hashes when the caller cancels (used by "pause").</summary>
        public bool KeepPartialOnCancel { get; set; }

        public int InitialStreams { get; set; } = TransferProtocol.DefaultInitialStreams;

        public int MaxStreams { get; set; } = TransferProtocol.DefaultMaxStreams;

        /// <summary>Block requests in flight per connection (more keeps sockets busy across stalls).</summary>
        public int PipelineDepth { get; set; } = TransferProtocol.DefaultPipelineDepth;

        /// <summary>Explicit TCP receive buffer size in bytes; 0 keeps the OS default/autotuning.</summary>
        public int SocketBufferBytes { get; set; }

        /// <summary>Add streams while throughput keeps growing (up to <see cref="MaxStreams"/>).</summary>
        public bool AdaptiveStreams { get; set; } = true;

        public int RampIntervalMs { get; set; } = TransferProtocol.RampIntervalMs;

        public double RampGainThreshold { get; set; } = TransferProtocol.RampGainThreshold;

        public int RampStepStreams { get; set; } = TransferProtocol.RampStepStreams;

        /// <summary>Spread connections across local interfaces on the sender's subnet when there is more than one.</summary>
        public bool EnableMultipath { get; set; } = true;

        /// <summary>How many consecutive connection failures a worker tolerates before giving up.</summary>
        public int MaxConnectionFailures { get; set; } = 6;

        /// <summary>
        /// Switches this instance to the Turbo preset: 8→16 persistent streams, 4 requests in
        /// flight per stream and a faster ramp, with socket buffers left to the OS. Receiver-side
        /// only, so it works against any 2.0+ sender. Resume, Merkle verification and the wire
        /// protocol are unchanged.
        /// </summary>
        public ReceiveOptions EnableTurbo()
        {
            InitialStreams = TransferProtocol.TurboInitialStreams;
            MaxStreams = TransferProtocol.TurboMaxStreams;
            PipelineDepth = TransferProtocol.TurboPipelineDepth;
            SocketBufferBytes = 0; // explicit buffers disabled autotuning in benchmarks
            RampIntervalMs = TransferProtocol.TurboRampIntervalMs;
            RampGainThreshold = TransferProtocol.TurboRampGainThreshold;
            RampStepStreams = TransferProtocol.TurboRampStepStreams;
            return this;
        }
    }

    /// <summary>Outcome of a completed v2 receive.</summary>
    public sealed class ReceiveResult
    {
        public string RootHash { get; init; } = string.Empty;
        public long FileSize { get; init; }
        public int BlockCount { get; init; }
        public int ResumedBlocks { get; init; }
        public int StreamsOpened { get; init; }
        public TimeSpan Elapsed { get; init; }
        public double BytesPerSecond => Elapsed.TotalSeconds > 0 ? FileSize / Elapsed.TotalSeconds : 0;
    }

    /// <summary>
    /// V2 receiver: pulls 1 MiB blocks from a <see cref="FileSender"/> using a dynamic
    /// pool of TCP connections, writes them with positioned I/O and hashes each block
    /// in flight (no separate verification pass). Dropped connections are retried and
    /// their in-flight blocks are re-queued. Failed transfers keep a ".ltbpart" file and
    /// a ".ltbmeta" block map so the next attempt resumes from the validated blocks.
    /// </summary>
    public static class FileReceiver
    {
        /// <summary>Receives <paramref name="fileSize"/> bytes from <paramref name="senderIp"/>:<paramref name="port"/> into <paramref name="destPath"/>.</summary>
        public static Task<ReceiveResult> ReceiveAsync(
            string senderIp, int port, string destPath, long fileSize,
            Action<long, long>? onProgress = null,
            CancellationToken ct = default,
            ReceiveOptions? options = null)
        {
            if (fileSize < 0) throw new ArgumentOutOfRangeException(nameof(fileSize));
            if (fileSize > ProtocolLimits.MaxFileSizeBytes)
                throw new ArgumentOutOfRangeException(nameof(fileSize), "File is larger than the supported limit.");
            if (string.IsNullOrWhiteSpace(senderIp)) throw new ArgumentException("Sender address is required.", nameof(senderIp));
            if (port <= 0 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            if (string.IsNullOrWhiteSpace(destPath)) throw new ArgumentException("Destination path is required.", nameof(destPath));

            var session = new ReceiveSession(senderIp, port, Path.GetFullPath(destPath), fileSize, onProgress, options ?? new ReceiveOptions(), ct);
            return session.RunAsync();
        }

        /// <summary>Path of the resumable partial file for a destination, or null when resume is not possible.</summary>
        public static string? GetPartialPath(string destPath, string originalFileName, string fileId)
        {
            if (!ChecksumHelper.IsValidSha256(fileId) || string.IsNullOrWhiteSpace(originalFileName)) return null;
            return BuildPaths(Path.GetFullPath(destPath), originalFileName, fileId).tempPath;
        }

        internal static (string tempPath, string metaPath) BuildPaths(string destPath, string originalFileName, string fileId)
        {
            string dir = Path.GetDirectoryName(destPath) ?? string.Empty;
            if (dir.Length == 0) dir = Directory.GetCurrentDirectory();
            string safeName = SanitizeLeafName(originalFileName);
            string shortId = fileId.Substring(0, 16).ToLowerInvariant();
            return (Path.Combine(dir, $".{safeName}.{shortId}.ltbpart"),
                    Path.Combine(dir, $".{safeName}.{shortId}.ltbmeta"));
        }

        private static string SanitizeLeafName(string raw)
        {
            string name = raw.Replace('/', '\\');
            int slash = name.LastIndexOf('\\');
            if (slash >= 0) name = name.Substring(slash + 1);
            foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
            name = name.Trim().TrimEnd('.');
            if (name.Length > 80) name = name.Substring(0, 80);
            return name.Length == 0 ? "file" : name;
        }
    }

    internal sealed class FatalTransferException : Exception
    {
        public FatalTransferException(Exception inner) : base(inner.Message, inner) { }
    }

    internal sealed class ReceiveSession
    {
        private const int ConnectTimeoutMs = 10_000;
        private const int BlockReadTimeoutMs = 60_000;
        private const int MetaSaveIntervalMs = 500;

        private readonly string _senderIp;
        private readonly int _port;
        private readonly string _destPath;
        private readonly long _fileSize;
        private readonly int _blockCount;
        private readonly ReceiveOptions _options;
        private readonly int _initialStreams;
        private readonly int _maxStreams;
        private readonly int _pipelineDepth;
        private readonly int _socketBufferBytes;
        private readonly int _rampIntervalMs;
        private readonly double _rampGainThreshold;
        private readonly int _rampStepStreams;
        private readonly Action<long, long>? _onProgress;
        private readonly CancellationToken _ct;
        private readonly CancellationTokenSource _transferCts;

        private readonly string?[] _blockHashes;
        private readonly string _tempPath;
        private readonly string _metaPath;
        private readonly bool _resumable;
        private readonly List<IPAddress> _localAddresses;
        private int _localRoundRobin;

        private FileStream? _fs;
        private SafeFileHandle? _handle;

        // Scheduler state
        private int _nextFresh;                        // next never-claimed block (monotonic)
        private readonly System.Collections.Concurrent.ConcurrentQueue<int> _retry = new();
        private int _completedCount;
        private int _resumedBlocks;
        private int _streamsOpened;
        private long _bytesDone;
        private readonly TaskCompletionSource _allDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly SemaphoreSlim _wake = new(0, 256);
        private volatile Exception? _fatal;
        private readonly object _workersGate = new();
        private readonly List<Task> _workers = new();

        private readonly object _metaGate = new();
        private long _lastMetaSaveTicks;

        private CancellationToken TransferCt => _transferCts.Token;

        public ReceiveSession(
            string senderIp, int port, string destPath, long fileSize,
            Action<long, long>? onProgress, ReceiveOptions options, CancellationToken ct)
        {
            _senderIp = senderIp;
            _port = port;
            _destPath = destPath;
            _fileSize = fileSize;
            _blockCount = TransferProtocol.BlockCount(fileSize);
            _options = options;
            _initialStreams = Math.Clamp(options.InitialStreams, 1, TransferProtocol.MaxStreamsCap);
            _maxStreams = Math.Clamp(options.MaxStreams, 1, TransferProtocol.MaxStreamsCap);
            _pipelineDepth = Math.Clamp(options.PipelineDepth, 1, 16);
            _socketBufferBytes = Math.Clamp(options.SocketBufferBytes, 0, 16 * 1024 * 1024);
            _rampIntervalMs = Math.Clamp(options.RampIntervalMs, 20, 5000);
            _rampGainThreshold = Math.Clamp(options.RampGainThreshold, 1.0, 10.0);
            _rampStepStreams = Math.Clamp(options.RampStepStreams, 1, TransferProtocol.MaxStreamsCap);
            _onProgress = onProgress;
            _ct = ct;
            _transferCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _blockHashes = new string?[_blockCount];
            _resumable = options.AllowResume &&
                         ChecksumHelper.IsValidSha256(options.FileId) &&
                         !string.IsNullOrWhiteSpace(options.OriginalFileName);
            if (_resumable)
            {
                (_tempPath, _metaPath) = FileReceiver.BuildPaths(destPath, options.OriginalFileName, options.FileId);
            }
            else
            {
                _tempPath = destPath + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
                _metaPath = string.Empty;
            }
            _localAddresses = options.EnableMultipath ? FindLocalCandidates(senderIp) : new List<IPAddress>();
        }

        public async Task<ReceiveResult> RunAsync()
        {
            var sw = Stopwatch.StartNew();
            try
            {
                _ct.ThrowIfCancellationRequested();
                await PrepareFilesAsync().ConfigureAwait(false);

                TcpClient coordinator = await ConnectCoordinatorAsync().ConfigureAwait(false);
                int missing = _blockCount - _completedCount;
                if (missing > 0)
                    await RunTransferAsync(coordinator).ConfigureAwait(false);
                else
                    coordinator.Dispose(); // everything was already on disk and validated

                sw.Stop();
                string root = TransferProtocol.MerkleRoot(_blockHashes!);
                CloseFile();
                File.Move(_tempPath, _destPath);
                if (_resumable) TryDelete(_metaPath);

                return new ReceiveResult
                {
                    RootHash = root,
                    FileSize = _fileSize,
                    BlockCount = _blockCount,
                    ResumedBlocks = _resumedBlocks,
                    StreamsOpened = Math.Max(1, Volatile.Read(ref _streamsOpened)),
                    Elapsed = sw.Elapsed
                };
            }
            catch (OperationCanceledException)
            {
                await StopWorkersAsync().ConfigureAwait(false);
                CloseFile();
                if (_resumable && _options.KeepPartialOnCancel) SaveMeta();
                else CleanupFiles();
                throw;
            }
            catch (Exception ex)
            {
                await StopWorkersAsync().ConfigureAwait(false);
                CloseFile();
                if (_resumable && ex is IOException or SocketException or TimeoutException)
                    SaveMeta(); // keep the partial + hashes so the next attempt can resume
                else
                    CleanupFiles();
                throw;
            }
        }

        // === Partial files & resume metadata ==================================

        private async Task PrepareFilesAsync()
        {
            string dir = Path.GetDirectoryName(_destPath) ?? string.Empty;
            if (dir.Length == 0) dir = Directory.GetCurrentDirectory();
            Directory.CreateDirectory(dir);

            if (_resumable)
            {
                Dictionary<int, string>? resumed = LoadResumeState();
                bool existing = resumed != null && resumed.Count > 0 && File.Exists(_tempPath) &&
                                new FileInfo(_tempPath).Length == _fileSize;

                if (existing)
                {
                    // ReadWrite: the resume pass re-reads every claimed block from this handle
                    // to verify it still matches its stored hash before asking the sender to
                    // validate the manifest.
                    _fs = new FileStream(_tempPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1,
                        FileOptions.Asynchronous | FileOptions.RandomAccess);
                    _handle = _fs.SafeFileHandle;

                    // Re-hash every block we are about to claim. The manifest must describe what
                    // is actually on disk now, not what was there when the metadata was written:
                    // a block that no longer matches its stored hash is dropped and fetched again.
                    int[] keys = resumed!.Keys.ToArray();
                    bool[] valid = new bool[keys.Length];
                    var parallel = new ParallelOptions
                    {
                        MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8),
                        CancellationToken = _ct
                    };
                    await Parallel.ForEachAsync(Enumerable.Range(0, keys.Length), parallel, async (i, token) =>
                    {
                        int index = keys[i];
                        int len = TransferProtocol.BlockLength(_fileSize, index, _blockCount);
                        byte[] buffer = TransferBuffers.Shared.Rent();
                        try
                        {
                            if (len > 0) await ReadBlockFromDiskAsync(_handle!, index, buffer, len, token).ConfigureAwait(false);
                            string hash = TransferProtocol.HashBlock(buffer.AsSpan(0, len));
                            if (string.Equals(hash, resumed[index], StringComparison.OrdinalIgnoreCase))
                            {
                                _blockHashes[index] = resumed[index];
                                valid[i] = true;
                            }
                        }
                        catch (IOException)
                        {
                            valid[i] = false; // unreadable block: drop it and download it again
                        }
                        finally
                        {
                            TransferBuffers.Shared.Return(buffer);
                        }
                    }).ConfigureAwait(false);

                    long resumedBytes = 0;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        if (!valid[i]) continue;
                        _resumedBlocks++;
                        resumedBytes += TransferProtocol.BlockLength(_fileSize, keys[i], _blockCount);
                    }
                    _completedCount = _resumedBlocks;
                    _bytesDone = resumedBytes;
                    if (_resumedBlocks > 0) _onProgress?.Invoke(_bytesDone, _fileSize);
                    return;
                }

                TryDelete(_tempPath);
                TryDelete(_metaPath);
            }

            _fs = new FileStream(_tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1,
                FileOptions.Asynchronous | FileOptions.RandomAccess);
            _fs.SetLength(_fileSize);
            _handle = _fs.SafeFileHandle;
        }

        private static async Task ReadBlockFromDiskAsync(SafeFileHandle handle, int blockIndex, byte[] buffer, int len, CancellationToken ct)
        {
            long offset = TransferProtocol.BlockOffset(blockIndex);
            int readTotal = 0;
            while (readTotal < len)
            {
                int n = await RandomAccess.ReadAsync(handle, buffer.AsMemory(readTotal, len - readTotal), offset + readTotal, ct).ConfigureAwait(false);
                if (n <= 0) throw new IOException("The partial file is shorter than expected.");
                readTotal += n;
            }
        }

        private Dictionary<int, string>? LoadResumeState()
        {
            try
            {
                if (!File.Exists(_metaPath) || !File.Exists(_tempPath)) return null;
                ResumeMeta? meta = JsonSerializer.Deserialize<ResumeMeta>(File.ReadAllText(_metaPath), ProtocolJson.Options);
                if (meta == null ||
                    !string.Equals(meta.FileId, _options.FileId, StringComparison.OrdinalIgnoreCase) ||
                    meta.Size != _fileSize ||
                    meta.BlockSize != TransferProtocol.BlockSize ||
                    meta.BlockCount != _blockCount)
                {
                    return null;
                }
                if (new FileInfo(_tempPath).Length != _fileSize) return null;

                var result = new Dictionary<int, string>();
                foreach (ResumeBlockEntry entry in meta.Blocks)
                {
                    if (entry.Index < 0 || entry.Index >= _blockCount || !ChecksumHelper.IsValidSha256(entry.Hash))
                        return null;
                    result[entry.Index] = entry.Hash.ToLowerInvariant();
                }
                return result;
            }
            catch
            {
                return null;
            }
        }

        private void SaveMeta()
        {
            if (!_resumable) return;
            lock (_metaGate)
            {
                try
                {
                    var blocks = new List<ResumeBlockEntry>();
                    for (int i = 0; i < _blockCount; i++)
                    {
                        string? hash = Volatile.Read(ref _blockHashes[i]);
                        if (hash != null) blocks.Add(new ResumeBlockEntry { Index = i, Hash = hash });
                    }
                    var meta = new ResumeMeta
                    {
                        FileId = _options.FileId.ToLowerInvariant(),
                        FileName = _options.OriginalFileName,
                        Size = _fileSize,
                        BlockSize = TransferProtocol.BlockSize,
                        BlockCount = _blockCount,
                        Blocks = blocks
                    };
                    string tmp = _metaPath + ".tmp";
                    File.WriteAllText(tmp, JsonSerializer.Serialize(meta, ProtocolJson.Options));
                    File.Move(tmp, _metaPath, overwrite: true);
                }
                catch
                {
                    /* resume metadata is best-effort */
                }
            }
        }

        private void MaybeSaveMeta()
        {
            long now = Stopwatch.GetTimestamp();
            long last = Volatile.Read(ref _lastMetaSaveTicks);
            if (Stopwatch.GetElapsedTime(last, now).TotalMilliseconds < MetaSaveIntervalMs) return;
            if (Interlocked.CompareExchange(ref _lastMetaSaveTicks, now, last) != last) return;
            SaveMeta();
        }

        private void ResetToFresh()
        {
            CloseFile();
            TryDelete(_tempPath);
            TryDelete(_metaPath);
            Array.Clear(_blockHashes, 0, _blockHashes.Length);
            _completedCount = 0;
            _resumedBlocks = 0;
            _bytesDone = 0;
            Interlocked.Exchange(ref _nextFresh, 0);
            while (_retry.TryDequeue(out _)) { }
            _fatal = null;

            _fs = new FileStream(_tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1,
                FileOptions.Asynchronous | FileOptions.RandomAccess);
            _fs.SetLength(_fileSize);
            _handle = _fs.SafeFileHandle;
        }

        // === Connections ======================================================

        private async Task<TcpClient> ConnectCoordinatorAsync()
        {
            while (true)
            {
                var entries = new List<(int Index, string Hash)>();
                for (int i = 0; i < _blockCount; i++)
                {
                    string? h = Volatile.Read(ref _blockHashes[i]);
                    if (h != null) entries.Add((i, h));
                }

                TcpClient client = await ConnectAsync(TransferProtocol.RoleCoordinator).ConfigureAwait(false);
                try
                {
                    NetworkStream stream = client.GetStream();
                    await WriteManifestAsync(stream, entries).ConfigureAwait(false);

                    byte[] ack = new byte[1];
                    using (var ackCts = CancellationTokenSource.CreateLinkedTokenSource(TransferCt))
                    {
                        // Validating a large resume manifest means hashing every block the receiver
                        // already holds, so allow plenty of time (the sender hashes in parallel).
                        ackCts.CancelAfter(TimeSpan.FromSeconds(600));
                        await TransferIo.ReadExactAsync(stream, ack.AsMemory(0, 1), ackCts.Token).ConfigureAwait(false);
                    }

                    if (ack[0] == TransferProtocol.AckResumeAccepted)
                    {
                        Interlocked.Increment(ref _streamsOpened);
                        return client;
                    }

                    if (ack[0] == TransferProtocol.AckResumeRejected && entries.Count > 0)
                    {
                        client.Dispose();
                        ResetToFresh();
                        continue; // reconnect with a zero-entry manifest and transfer everything again
                    }

                    throw new IOException("The sender rejected the transfer handshake.");
                }
                catch (OperationCanceledException) when (!_ct.IsCancellationRequested)
                {
                    client.Dispose();
                    throw new IOException("Timed out waiting for the sender to validate the resume state.");
                }
                catch
                {
                    client.Dispose();
                    throw;
                }
            }
        }

        private async Task WriteManifestAsync(NetworkStream stream, List<(int Index, string Hash)> entries)
        {
            byte[] header = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(header, entries.Count);
            await stream.WriteAsync(header, TransferCt).ConfigureAwait(false);

            if (entries.Count == 0) return;
            byte[] record = new byte[4 + TransferProtocol.BlockHashBytes];
            foreach (var (index, hash) in entries)
            {
                BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(0, 4), index);
                Convert.FromHexString(hash).CopyTo(record.AsSpan(4));
                await stream.WriteAsync(record, TransferCt).ConfigureAwait(false);
            }
        }

        private async Task<TcpClient> ConnectAsync(byte role)
        {
            TcpClient client = await ConnectTransportAsync(TransferCt).ConfigureAwait(false);
            try
            {
                client.NoDelay = true;
                byte[] handshake = new byte[5];
                TransferProtocol.Magic.CopyTo(handshake);
                handshake[4] = role;
                await client.GetStream().WriteAsync(handshake, TransferCt).ConfigureAwait(false);
                return client;
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        private async Task<TcpClient> ConnectTransportAsync(CancellationToken ct)
        {
            IPAddress? local = NextLocalBinding();
            if (local != null)
            {
                try
                {
                    return await ConnectWithLocalAsync(local, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException)
                {
                    // Bound path failed: fall back to the default route below.
                }
            }
            return await ConnectDefaultAsync(ct).ConfigureAwait(false);
        }

        private void ApplyReceiveBuffer(TcpClient client)
        {
            if (_socketBufferBytes <= 0) return;
            try { client.ReceiveBufferSize = _socketBufferBytes; }
            catch (SocketException) { /* keep the OS default if the size is refused */ }
        }

        private async Task<TcpClient> ConnectWithLocalAsync(IPAddress local, CancellationToken ct)
        {
            var client = new TcpClient(AddressFamily.InterNetwork);
            try
            {
                ApplyReceiveBuffer(client);
                client.Client.Bind(new IPEndPoint(local, 0));
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(ConnectTimeoutMs);
                await client.ConnectAsync(_senderIp, _port, cts.Token).ConfigureAwait(false);
                return client;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                client.Dispose();
                throw new IOException($"Could not connect to the sender at {_senderIp}:{_port}.");
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        private async Task<TcpClient> ConnectDefaultAsync(CancellationToken ct)
        {
            var client = new TcpClient();
            try
            {
                ApplyReceiveBuffer(client);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(ConnectTimeoutMs);
                await client.ConnectAsync(_senderIp, _port, cts.Token).ConfigureAwait(false);
                return client;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                client.Dispose();
                throw new IOException($"Could not connect to the sender at {_senderIp}:{_port}.");
            }
            catch (SocketException ex)
            {
                client.Dispose();
                throw new IOException($"Could not connect to the sender at {_senderIp}:{_port} ({ex.SocketErrorCode}).", ex);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        private IPAddress? NextLocalBinding()
        {
            if (_localAddresses.Count == 0) return null;
            int i = Interlocked.Increment(ref _localRoundRobin);
            return _localAddresses[(int)((uint)i % _localAddresses.Count)];
        }

        /// <summary>
        /// Local IPv4 addresses on the sender's /24, excluding the sender's own IP.
        /// Returns an empty list unless there are at least two, i.e. unless binding a
        /// source address can actually spread flows over more than one interface.
        /// </summary>
        private static List<IPAddress> FindLocalCandidates(string senderIp)
        {
            var result = new List<IPAddress>();
            if (!IPAddress.TryParse(senderIp, out IPAddress? remote) ||
                remote.AddressFamily != AddressFamily.InterNetwork ||
                IPAddress.IsLoopback(remote))
            {
                return result;
            }

            byte[] rb = remote.GetAddressBytes();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        byte[] b = ua.Address.GetAddressBytes();
                        if (b[0] == rb[0] && b[1] == rb[1] && b[2] == rb[2] && b[3] != rb[3])
                            result.Add(ua.Address);
                    }
                }
            }
            catch
            {
                return new List<IPAddress>();
            }

            result = result.Distinct().ToList();
            return result.Count >= 2 ? result : new List<IPAddress>();
        }

        // === Transfer orchestration ==========================================

        private async Task RunTransferAsync(TcpClient coordinator)
        {
            int missing = _blockCount - _completedCount;
            int maxUseful = Math.Min(_maxStreams, Math.Max(1, missing));
            int initial = Math.Clamp(_initialStreams, 1, maxUseful);

            StartWorker(coordinator);
            for (int i = 1; i < initial; i++) StartWorker(null);

            using var rampCts = CancellationTokenSource.CreateLinkedTokenSource(TransferCt);
            Task rampTask = Task.CompletedTask;
            if (_options.AdaptiveStreams && initial < maxUseful)
                rampTask = RampAsync(initial, maxUseful, rampCts.Token);

            try
            {
                await _allDone.Task.WaitAsync(TransferCt).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (_fatal != null)
                    throw new IOException("Receiving failed: " + _fatal.Message, _fatal);
                throw;
            }
            finally
            {
                try { rampCts.Cancel(); } catch { /* ignore */ }
            }

            try { await rampTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }

            // Every block is hashed and written; release idle/reconnecting workers before finalizing.
            await StopWorkersAsync().ConfigureAwait(false);

            if (_fatal != null)
                throw new IOException("Receiving failed: " + _fatal.Message, _fatal);
            if (Volatile.Read(ref _completedCount) < _blockCount)
                throw new IOException("The transfer ended before every block arrived.");
        }

        private void StartWorker(TcpClient? existing)
        {
            Interlocked.Increment(ref ActiveWorkers);
            Task task = Task.Run(() => WorkerLoopAsync(existing));
            lock (_workersGate) _workers.Add(task);
        }

        private int ActiveWorkers;

        private async Task StopWorkersAsync()
        {
            try { _transferCts.Cancel(); } catch { /* ignore */ }
            Task[] snapshot;
            lock (_workersGate) snapshot = _workers.ToArray();
            if (snapshot.Length == 0) return;
            try { await Task.WhenAll(snapshot).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(false); }
            catch { /* workers catch their own errors */ }
        }

        private async Task RampAsync(int initial, int maxUseful, CancellationToken ct)
        {
            try
            {
                double windowSeconds = _rampIntervalMs / 1000.0;
                long prev = Interlocked.Read(ref _bytesDone);
                await Task.Delay(_rampIntervalMs, ct).ConfigureAwait(false);
                long now = Interlocked.Read(ref _bytesDone);
                double baseline = (now - prev) / windowSeconds;
                prev = now;
                if (baseline <= 0) return;

                int spawned = initial;
                while (spawned < maxUseful && !ct.IsCancellationRequested)
                {
                    int add = Math.Min(_rampStepStreams, maxUseful - spawned);
                    for (int i = 0; i < add; i++)
                    {
                        StartWorker(null);
                        spawned++;
                    }

                    await Task.Delay(_rampIntervalMs, ct).ConfigureAwait(false);
                    now = Interlocked.Read(ref _bytesDone);
                    double rate = (now - prev) / windowSeconds;
                    prev = now;

                    if (rate >= baseline * _rampGainThreshold)
                        baseline = rate; // more streams are still buying throughput
                    else
                        break;
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        }

        // === Workers & block pipeline =========================================

        private async Task WorkerLoopAsync(TcpClient? existing)
        {
            CancellationToken ct = TransferCt;
            try
            {
                if (existing != null)
                {
                    int first = ClaimBlock();
                    if (first < 0)
                    {
                        existing.Dispose();
                    }
                    else
                    {
                        try { await ProcessConnectionAsync(existing, first, ct).ConfigureAwait(false); }
                        catch (Exception ex) when (IsRetryable(ex, ct)) { /* blocks were re-queued; reconnect below */ }
                        catch (FatalTransferException ex) { SetFatal(ex.InnerException ?? ex); return; }
                        catch (OperationCanceledException) { return; }
                        catch (Exception ex) { SetFatal(ex); return; }
                    }
                }

                int failures = 0;
                int maxFailures = Math.Max(0, _options.MaxConnectionFailures);

                while (!ct.IsCancellationRequested)
                {
                    int first = ClaimBlock();
                    if (first < 0)
                    {
                        if (Volatile.Read(ref _completedCount) >= _blockCount || _fatal != null) return;
                        try { await _wake.WaitAsync(100, ct).ConfigureAwait(false); }
                        catch (OperationCanceledException) { return; }
                        continue;
                    }

                    TcpClient? client = null;
                    try
                    {
                        int before = Volatile.Read(ref _completedCount);
                        client = await ConnectAsync(TransferProtocol.RoleWorker).ConfigureAwait(false);
                        Interlocked.Increment(ref _streamsOpened);
                        await ProcessConnectionAsync(client, first, ct).ConfigureAwait(false);
                        if (Volatile.Read(ref _completedCount) > before) failures = 0;
                    }
                    catch (Exception ex) when (IsRetryable(ex, ct))
                    {
                        // ProcessConnectionAsync re-queues every block it had in flight.
                        failures++;
                        if (failures > maxFailures)
                        {
                            SetFatal(new IOException("Lost the connection to the sender and could not reconnect.", ex));
                            return;
                        }
                        int delayMs = Math.Min(1000, 100 * (1 << Math.Min(failures - 1, 4)));
                        try { await Task.Delay(delayMs, ct).ConfigureAwait(false); }
                        catch (OperationCanceledException) { return; }
                    }
                    catch (FatalTransferException ex)
                    {
                        SetFatal(ex.InnerException ?? ex);
                        return;
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex)
                    {
                        SetFatal(ex);
                        return;
                    }
                    finally
                    {
                        client?.Dispose();
                    }
                }
            }
            finally
            {
                if (Interlocked.Decrement(ref ActiveWorkers) == 0) _allDone.TrySetResult();
            }
        }

        /// <summary>
        /// Pulls blocks over one connection with up to <see cref="ReceiveOptions.PipelineDepth"/>
        /// requests in flight. The socket read of the next block overlaps the disk write + hash
        /// of the previous one. On a connection failure every requested-but-unread block is re-queued.
        /// </summary>
        private async Task ProcessConnectionAsync(TcpClient client, int firstBlock, CancellationToken ct)
        {
            using (client)
            {
                NetworkStream stream = client.GetStream();
                var inflight = new Queue<int>();
                int sendBlock = -1;
                int cur = -1;
                byte[]? buffer = null;
                int pendingBlock = -1;
                Task? pendingWrite = null;

                try
                {
                    // Prime the pipeline with the block claimed before connecting.
                    await TransferIo.WriteInt32Async(stream, firstBlock, ct).ConfigureAwait(false);
                    inflight.Enqueue(firstBlock);

                    while (true)
                    {
                        while (inflight.Count < _pipelineDepth)
                        {
                            sendBlock = ClaimBlock();
                            if (sendBlock < 0) break;
                            await TransferIo.WriteInt32Async(stream, sendBlock, ct).ConfigureAwait(false);
                            inflight.Enqueue(sendBlock);
                            sendBlock = -1;
                        }

                        if (inflight.Count == 0) break;
                        cur = inflight.Dequeue();
                        int len = TransferProtocol.BlockLength(_fileSize, cur, _blockCount);
                        buffer = TransferBuffers.Shared.Rent();
                        if (len > 0)
                            await ReadBlockFromSocketAsync(stream, buffer, len, ct).ConfigureAwait(false);

                        if (pendingWrite != null)
                        {
                            Task previous = pendingWrite;
                            int previousBlock = pendingBlock;
                            pendingWrite = null;
                            pendingBlock = -1;
                            try
                            {
                                await previous.ConfigureAwait(false);
                            }
                            catch
                            {
                                // The previous block was never recorded as complete: fetch it again.
                                Requeue(previousBlock);
                                throw;
                            }
                        }

                        pendingWrite = WriteBlockAsync(cur, buffer, len);
                        pendingBlock = cur;
                        buffer = null; // ownership passed to WriteBlockAsync (returned in its finally)
                        cur = -1;
                    }

                    if (pendingWrite != null)
                    {
                        Task last = pendingWrite;
                        int lastBlock = pendingBlock;
                        pendingWrite = null;
                        pendingBlock = -1;
                        try { await last.ConfigureAwait(false); }
                        catch { Requeue(lastBlock); throw; }
                    }
                }
                catch (Exception ex) when (IsRetryable(ex, ct))
                {
                    if (buffer != null) TransferBuffers.Shared.Return(buffer);
                    if (sendBlock >= 0) Requeue(sendBlock);
                    if (cur >= 0) Requeue(cur);
                    while (inflight.Count > 0) Requeue(inflight.Dequeue());
                    if (pendingWrite != null)
                    {
                        try { await pendingWrite.ConfigureAwait(false); }
                        catch { Requeue(pendingBlock); }
                        pendingWrite = null;
                    }
                    throw;
                }
                catch (OperationCanceledException)
                {
                    if (buffer != null) TransferBuffers.Shared.Return(buffer);
                    throw;
                }
                catch (FatalTransferException)
                {
                    if (buffer != null) TransferBuffers.Shared.Return(buffer);
                    throw;
                }
            }
        }

        private async Task WriteBlockAsync(int block, byte[] buffer, int len)
        {
            try
            {
                if (_handle == null) throw new ObjectDisposedException(nameof(FileReceiver), "The destination file is no longer open.");
                SafeFileHandle handle = _handle;
                long offset = TransferProtocol.BlockOffset(block);

                Task writeTask = len > 0 ? WriteAllAsync(handle, buffer, len, offset, _transferCts.Token) : Task.CompletedTask;
                string hash = TransferProtocol.HashBlock(buffer.AsSpan(0, len));
                await writeTask.ConfigureAwait(false);

                Volatile.Write(ref _blockHashes[block], hash);
                long done = Interlocked.Add(ref _bytesDone, len);
                _onProgress?.Invoke(done, _fileSize);

                if (Interlocked.Increment(ref _completedCount) >= _blockCount)
                {
                    _allDone.TrySetResult();
                    WakeAll();
                }

                if (_resumable) MaybeSaveMeta();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new FatalTransferException(ex);
            }
            finally
            {
                TransferBuffers.Shared.Return(buffer);
            }
        }

        private static async Task WriteAllAsync(SafeFileHandle handle, byte[] buffer, int len, long offset, CancellationToken ct)
        {
            await RandomAccess.WriteAsync(handle, buffer.AsMemory(0, len), offset, ct).ConfigureAwait(false);
        }

        private static async Task ReadBlockFromSocketAsync(NetworkStream stream, byte[] buffer, int len, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(BlockReadTimeoutMs);
            try
            {
                await TransferIo.ReadExactAsync(stream, buffer.AsMemory(0, len), timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new IOException("The transfer stalled: the sender stopped sending data.");
            }
        }

        // === Scheduler ========================================================

        private int ClaimBlock()
        {
            while (_retry.TryDequeue(out int retried)) return retried;
            while (true)
            {
                int i = Interlocked.Increment(ref _nextFresh) - 1;
                if (i >= _blockCount) return -1;
                // Blocks restored from the resume manifest already have a validated hash.
                if (Volatile.Read(ref _blockHashes[i]) == null) return i;
            }
        }

        private void Requeue(int block)
        {
            if (block < 0) return;
            _retry.Enqueue(block);
            try { _wake.Release(); } catch (SemaphoreFullException) { } catch (ObjectDisposedException) { }
        }

        private void WakeAll()
        {
            try { _wake.Release(128); } catch (SemaphoreFullException) { } catch (ObjectDisposedException) { }
        }

        private void SetFatal(Exception error)
        {
            if (_fatal == null) _fatal = error;
            try { _transferCts.Cancel(); } catch { /* ignore */ }
        }

        private static bool IsRetryable(Exception ex, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return false;
            return ex is IOException or SocketException or TimeoutException;
        }

        // === Cleanup helpers ==================================================

        private void CloseFile()
        {
            FileStream? fs = _fs;
            _fs = null;
            _handle = null;
            try { fs?.Dispose(); } catch { /* ignore */ }
        }

        private void CleanupFiles()
        {
            TryDelete(_tempPath);
            if (_resumable) TryDelete(_metaPath);
        }

        private static void TryDelete(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
        }
    }

    internal sealed class ResumeMeta
    {
        public string FileId { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public long Size { get; set; }
        public int BlockSize { get; set; }
        public int BlockCount { get; set; }
        public List<ResumeBlockEntry> Blocks { get; set; } = new();
    }

    internal sealed class ResumeBlockEntry
    {
        public int Index { get; set; }
        public string Hash { get; set; } = string.Empty;
    }
}
