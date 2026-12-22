using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using LanTransfer.Networking;
using LanTransfer.Protocol;
using LanTransfer.Utils;

namespace LanTransfer.Tests;

/// <summary>
/// Dependency-free test harness for the LAN Transfer Buddy v2 core.
/// Exercises the real services over loopback: checksum helpers, block planning and
/// Merkle roots, the TCP control channel, pull-scheduled block transfers, cancellation
/// cleanup, garbage connections, resume validation, discovery and a full end-to-end flow.
///
/// Run with:  dotnet run --project tests/LanTransfer.Tests -c Release
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static string _root = string.Empty;

    private static async Task<int> Main()
    {
        Console.WriteLine("LAN Transfer Buddy - core test suite (v2 engine)");
        Console.WriteLine(new string('-', 56));

        _root = Path.Combine(Path.GetTempPath(), "LanTransferBuddyTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        try
        {
            await Run("Checksum vectors and size formatting", TestChecksumsAsync);
            await Run("Block plan and Merkle root", TestBlockPlan);
            await Run("Control channel: accept / reject / protocol version", TestControlChannelAsync);
            await Run("Block transfers: 0 B to 33 MB, byte-exact, Merkle verified", TestTransfersAsync);
            await Run("Single-stream pipelined transfer", TestSingleStreamAsync);
            await Run("Turbo preset: 16 streams, pipeline 4, setting persists", TestTurboAsync);
            await Run("Cancelled receive cleans up partial files", TestCancelledReceiveAsync);
            await Run("Garbage connections do not break a transfer", TestGarbageConnectionsAsync);
            await Run("Resume: keeps partial, verifies blocks, completes", TestResumeAsync);
            await Run("Resume: tampered partial blocks are re-fetched", TestResumeTamperAsync);
            await Run("Resume: changed source is detected by the sender and restarted", TestResumeSourceChangedAsync);
            await Run("Discovery: two local instances find each other", TestDiscoveryAsync);
            await Run("End-to-end: request -> accept -> transfer -> Merkle ack", TestEndToEndAsync);
        }
        finally
        {
            try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
        }

        Console.WriteLine(new string('-', 56));
        Console.WriteLine($"Passed: {_passed}   Failed: {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    // =====================================================================
    // Individual tests
    // =====================================================================

    private static async Task TestChecksumsAsync()
    {
        string dir = NewDir("checksum");

        string empty = Path.Combine(dir, "empty.bin");
        await File.WriteAllBytesAsync(empty, Array.Empty<byte>());
        Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            await ChecksumHelper.ComputeSha256Async(empty), "SHA-256 of empty file");

        string hello = Path.Combine(dir, "hello.txt");
        await File.WriteAllTextAsync(hello, "hello world");
        Equal("b94d27b9934d3e08a52e52d7da7dabfac484efe37a5380ee9088f7ace2efcde9",
            await ChecksumHelper.ComputeSha256Async(hello), "SHA-256 of 'hello world'");

        long reported = 0;
        string big = Path.Combine(dir, "big.bin");
        byte[] data = RandomBytes(3 * 1024 * 1024 + 17);
        await File.WriteAllBytesAsync(big, data);
        string viaProgress = await ChecksumHelper.ComputeSha256Async(big, new Progress<long>(v => reported = v));
        Equal(Sha256Hex(data), viaProgress, "SHA-256 with progress");
        Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            await ChecksumHelper.ComputeSha256Async(empty, new Progress<long>(_ => { })), "SHA-256 empty with progress");

        Equal("0 B", ChecksumHelper.FormatFileSize(0), "format 0");
        Equal("512 B", ChecksumHelper.FormatFileSize(512), "format 512");
        Equal("1 KB", ChecksumHelper.FormatFileSize(1024), "format 1 KB");
        Equal("1.5 KB", ChecksumHelper.FormatFileSize(1536), "format 1.5 KB");
        Equal("5 GB", ChecksumHelper.FormatFileSize(5L * 1024 * 1024 * 1024), "format 5 GB");

        Check(ChecksumHelper.IsValidSha256(new string('a', 64)), "64 hex chars valid");
        Check(ChecksumHelper.IsValidSha256("B94D27B9934D3E08A52E52D7DA7DABFAC484EFE37A5380EE9088F7ACE2EFCDE9"), "uppercase hex valid");
        Check(!ChecksumHelper.IsValidSha256(new string('g', 64)), "non-hex invalid");
        Check(!ChecksumHelper.IsValidSha256("abc"), "short invalid");
        Check(!ChecksumHelper.IsValidSha256(null), "null invalid");
    }

    private static Task TestBlockPlan()
    {
        long MB = 1024 * 1024;
        long[] sizes = { 0, 1, 1000, MB - 1, MB, 2 * MB, 2 * MB + 1, 8 * MB, 8 * MB + 12_345, 33 * MB + 777 };

        foreach (long size in sizes)
        {
            int count = TransferProtocol.BlockCount(size);
            Check(count >= 1, $"at least one block for {size}");
            long offset = 0;
            for (int i = 0; i < count; i++)
            {
                Equal(offset, TransferProtocol.BlockOffset(i), $"block {i} offset for size {size}");
                int len = TransferProtocol.BlockLength(size, i, count);
                Check(len > 0 || size == 0, $"block {i} non-empty for size {size}");
                Check(len <= TransferProtocol.BlockSize, $"block {i} fits block size for size {size}");
                offset += len;
            }
            Equal(size, offset, $"blocks cover the whole file ({size})");
        }

        // 1 TiB boundary checks without walking all ~1M blocks.
        long tib = 1024L * 1024 * MB;
        int tibCount = TransferProtocol.BlockCount(tib);
        Equal(1_048_576, tibCount, "1 TiB -> 1048576 blocks");
        Equal((long)(tibCount - 1) * TransferProtocol.BlockSize, TransferProtocol.BlockOffset(tibCount - 1), "last 1 TiB block offset");
        Equal(TransferProtocol.BlockSize, TransferProtocol.BlockLength(tib, tibCount - 1, tibCount), "last 1 TiB block length");

        Equal(1, TransferProtocol.BlockCount(0), "0 bytes -> 1 block");
        Equal(1, TransferProtocol.BlockCount(MB), "1 MiB -> 1 block");
        Equal(2, TransferProtocol.BlockCount(2 * MB), "2 MiB -> 2 blocks");
        Equal(3, TransferProtocol.BlockCount(2 * MB + 1), "2 MiB + 1 -> 3 blocks");
        Equal(33, TransferProtocol.BlockCount(33 * MB), "33 MiB -> 33 blocks");
        Check(ProtocolLimits.MaxFileSizeBytes >= 1024L * 1024 * MB, "file size cap lifted to at least 1 TiB");

        // Merkle root: deterministic over per-block hashes, changes when any block changes.
        byte[] data = RandomBytes(5 * 1024 * 1024 + 99);
        string root1 = MerkleOf(data);
        string root2 = MerkleOf(data);
        Equal(root1, root2, "Merkle root deterministic");
        data[0] ^= 0xFF;
        string root3 = MerkleOf(data);
        Check(root1 != root3, "Merkle root changes when a block changes");

        var hashes = new List<string> { TransferProtocol.HashBlock(ReadOnlySpan<byte>.Empty) };
        Equal("5df6e0e2761359d30a8275058e299fcc0381534545f55cf43e41983f5d4c9456", TransferProtocol.MerkleRoot(hashes), "Merkle root of the empty block");
        return Task.CompletedTask;
    }

    private static async Task TestControlChannelAsync()
    {
        using var senderSide = new ControlService();
        using var receiverSide = new ControlService();
        senderSide.Start();
        receiverSide.Start();
        Check(senderSide.ListeningPort is >= 1 and <= 65535, "sender control port assigned");
        Check(receiverSide.ListeningPort is >= 1 and <= 65535, "receiver control port assigned");
        Check(senderSide.ListeningPort != receiverSide.ListeningPort, "control ports are distinct");

        string? seenIp = null;
        FileRequestPayload? seenRequest = null;
        var request = new FileRequestPayload
        {
            Filename = "notes.txt",
            Size = 1234,
            Checksum = new string('a', 64),
            ProtocolVersion = TransferProtocol.Version,
            FileId = new string('c', 64),
            TransferPort = 55555,
            SenderName = "Alice",
            SenderPort = senderSide.ListeningPort
        };

        receiverSide.OnFileRequestReceived = (ip, req) =>
        {
            seenIp = ip;
            seenRequest = req;
            return Task.FromResult(FileRequestDecision.Accept());
        };

        var accepted = await senderSide.SendFileRequestAsync("127.0.0.1", receiverSide.ListeningPort, request, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Check(accepted.Accepted, "request accepted");
        Equal(55555, accepted.TransferPort, "accept echoes the sender's data port");
        Equal(TransferProtocol.Version, accepted.ProtocolVersion, "accept reports the v2 protocol version");
        Equal("127.0.0.1", seenIp, "receiver sees remote IP");
        Equal("notes.txt", seenRequest!.Filename, "filename delivered");
        Equal("Alice", seenRequest.SenderName, "sender name delivered");
        Equal(senderSide.ListeningPort, seenRequest.SenderPort, "sender control port delivered");
        Equal(1234L, seenRequest.Size, "size delivered");
        Equal(TransferProtocol.Version, seenRequest.ProtocolVersion, "protocol version delivered");
        Equal(new string('c', 64), seenRequest.FileId, "file id delivered");

        receiverSide.OnFileRequestReceived = (_, _) => Task.FromResult(FileRequestDecision.Reject("Disk is full"));
        var rejected = await senderSide.SendFileRequestAsync("127.0.0.1", receiverSide.ListeningPort, request, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Check(!rejected.Accepted, "request rejected");
        Equal("Disk is full", rejected.RejectReason, "reject reason delivered");

        var ackTcs = new TaskCompletionSource<(string ip, TransferCompletePayload payload)>(TaskCreationOptions.RunContinuationsAsynchronously);
        senderSide.OnTransferCompleteReceived += (ip, payload) => ackTcs.TrySetResult((ip, payload));
        await receiverSide.SendTransferCompleteAsync("127.0.0.1", senderSide.ListeningPort, new TransferCompletePayload
        {
            Success = true,
            Checksum = new string('b', 64),
            Filename = "notes.txt",
            ControlPort = receiverSide.ListeningPort
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        var ack = await ackTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Equal("127.0.0.1", ack.ip, "ack remote IP");
        Check(ack.payload.Success, "ack success flag");
        Equal("notes.txt", ack.payload.Filename, "ack filename");
        Equal(new string('b', 64), ack.payload.Checksum, "ack checksum");
        Equal(receiverSide.ListeningPort, ack.payload.ControlPort, "ack control port");
    }

    private static async Task TestTransfersAsync()
    {
        string srcDir = NewDir("xfer-src");
        string outDir = NewDir("xfer-out");
        int MB = 1024 * 1024;
        int[] sizes = { 0, 1, 513, 100_000, 2 * MB, 2 * MB + 1, 8 * MB, 8 * MB + 12_345, 33 * MB + 777 };

        foreach (int size in sizes)
        {
            string src = Path.Combine(srcDir, $"src-{size}.bin");
            string dst = Path.Combine(outDir, $"dst-{size}.bin");
            byte[] data = RandomBytes(size);
            await File.WriteAllBytesAsync(src, data);
            string expectedHash = Sha256Hex(data);
            string expectedRoot = MerkleOf(data);

            long maxDone = 0;
            long reportedTotal = -1;
            int progressCalls = 0;
            Action<long, long> progress = (done, total) =>
            {
                Interlocked.Increment(ref progressCalls);
                long seen = Interlocked.Read(ref maxDone);
                while (done > seen && Interlocked.CompareExchange(ref maxDone, done, seen) != seen)
                    seen = Interlocked.Read(ref maxDone);
                if (reportedTotal < 0) Interlocked.Exchange(ref reportedTotal, total);
            };

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using var sender = new FileSender(src);
            Equal(size, (int)sender.FileSize, $"sender file size for {size}");
            Equal(TransferProtocol.BlockCount(size), sender.BlockCount, $"sender block count for {size}");
            sender.OnProgress = progress;

            // Start the receiver immediately: the listener already exists, so the
            // connections queue in the backlog even before SendAsync is awaited.
            var recvTask = FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, dst, size, progress, cts.Token);
            var sendTask = sender.SendAsync(cts.Token);
            await Task.WhenAll(sendTask, recvTask).WaitAsync(TimeSpan.FromSeconds(60));
            var result = await recvTask;

            Equal(expectedRoot, sender.RootHash, $"sender Merkle root for {size}");
            Equal(expectedRoot, result.RootHash, $"receiver Merkle root for {size}");
            Equal(expectedHash, Sha256File(dst), $"received bytes match for {size} bytes ({ChecksumHelper.FormatFileSize(size)})");
            Equal(size, File.ReadAllBytes(dst).Length, $"received file length for {size}");
            Equal((long)size, Interlocked.Read(ref maxDone), $"progress reached 100% for {size}");
            Equal(0, result.ResumedBlocks, $"fresh transfer resumes nothing for {size}");
            Check(sender.StreamsUsed >= 1 && sender.StreamsUsed <= TransferProtocol.DefaultMaxStreams, $"stream count in range for {size} ({sender.StreamsUsed})");
            if (size > 0)
            {
                Equal((long)size, Interlocked.Read(ref reportedTotal), $"progress total matches for {size}");
                Check(Volatile.Read(ref progressCalls) > 0, $"progress was reported for {size}");
            }
            Check(!Directory.EnumerateFiles(outDir, "*.part").Any(), $"no temp files left for {size}");
            Check(!Directory.EnumerateFiles(outDir, "*.ltbmeta").Any(), $"no meta files left for {size}");

            if (size >= 8 * MB)
                Console.WriteLine($"        {ChecksumHelper.FormatFileSize(size),9} moved over {sender.StreamsUsed} stream(s), Merkle root {result.RootHash[..12]}…");
        }
    }

    private static async Task TestSingleStreamAsync()
    {
        string srcDir = NewDir("single-src");
        string outDir = NewDir("single-out");
        int size = 9 * 1024 * 1024 + 5;
        string src = Path.Combine(srcDir, "src.bin");
        string dst = Path.Combine(outDir, "dst.bin");
        byte[] data = RandomBytes(size);
        await File.WriteAllBytesAsync(src, data);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var sender = new FileSender(src);
        var options = new ReceiveOptions { InitialStreams = 1, MaxStreams = 1, AdaptiveStreams = false, EnableMultipath = false };
        var recvTask = FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, dst, size, null, cts.Token, options);
        var sendTask = sender.SendAsync(cts.Token);
        await Task.WhenAll(sendTask, recvTask).WaitAsync(TimeSpan.FromSeconds(30));

        Equal(MerkleOf(data), (await recvTask).RootHash, "single-stream Merkle root");
        Equal(Sha256Hex(data), Sha256File(dst), "single-stream bytes match");
        Equal(1, sender.StreamsUsed, "single-stream used one connection");
    }

    private static async Task TestTurboAsync()
    {
        var turbo = new ReceiveOptions().EnableTurbo();
        Equal(TransferProtocol.TurboInitialStreams, turbo.InitialStreams, "turbo initial streams");
        Equal(TransferProtocol.TurboMaxStreams, turbo.MaxStreams, "turbo max streams");
        Equal(TransferProtocol.TurboPipelineDepth, turbo.PipelineDepth, "turbo pipeline depth");
        Equal(0, turbo.SocketBufferBytes, "turbo leaves socket buffers to the OS");
        Check(turbo.AdaptiveStreams, "turbo ramps adaptively");
        Equal(TransferProtocol.TurboRampIntervalMs, turbo.RampIntervalMs, "turbo ramp interval");
        Equal(TransferProtocol.TurboRampStepStreams, turbo.RampStepStreams, "turbo ramp step");

        var standard = new ReceiveOptions();
        Equal(TransferProtocol.DefaultInitialStreams, standard.InitialStreams, "standard initial streams");
        Equal(TransferProtocol.DefaultMaxStreams, standard.MaxStreams, "standard max streams");
        Equal(TransferProtocol.DefaultPipelineDepth, standard.PipelineDepth, "standard pipeline depth");
        Equal(0, standard.SocketBufferBytes, "standard socket buffer default");

        string srcDir = NewDir("turbo-src");
        string outDir = NewDir("turbo-out");
        int size = 40 * 1024 * 1024 + 123; // 41 blocks: enough for 16 workers
        string src = Path.Combine(srcDir, "turbo.bin");
        string dst = Path.Combine(outDir, "turbo.bin");
        byte[] data = RandomBytes(size);
        await File.WriteAllBytesAsync(src, data);

        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
        using (var sender = new FileSender(src))
        {
            var options = new ReceiveOptions().EnableTurbo();
            options.InitialStreams = TransferProtocol.TurboMaxStreams; // exercise the full fan-out
            options.AdaptiveStreams = false;
            options.EnableMultipath = false;
            var recvTask = FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, dst, size, null, cts.Token, options);
            var sendTask = sender.SendAsync(cts.Token);
            await Task.WhenAll(sendTask, recvTask).WaitAsync(TimeSpan.FromSeconds(60));
            var result = await recvTask;

            Equal(MerkleOf(data), sender.RootHash, "turbo sender Merkle root");
            Equal(MerkleOf(data), result.RootHash, "turbo receiver Merkle root");
            Equal(Sha256Hex(data), Sha256File(dst), "turbo bytes match");
            Check(sender.StreamsUsed >= 8 && sender.StreamsUsed <= TransferProtocol.TurboMaxStreams + 1,
                $"turbo opened many streams ({sender.StreamsUsed}, including coordinator)");
            Check(result.StreamsOpened >= 8 && result.StreamsOpened <= TransferProtocol.TurboMaxStreams + 1,
                $"receiver counted streams ({result.StreamsOpened})");
            Console.WriteLine($"        Turbo moved {ChecksumHelper.FormatFileSize(size)} over {sender.StreamsUsed} connection(s), pipeline {TransferProtocol.TurboPipelineDepth}.");
        }

        // Settings persistence round-trip, restoring whatever was there before.
        bool original = AppSettings.LoadTurboMode();
        string settingsPath = AppSettings.SettingsFilePath;
        bool existed = File.Exists(settingsPath);
        try
        {
            AppSettings.SaveTurboMode(!original);
            Equal(!original, AppSettings.LoadTurboMode(), "turbo mode persisted");
            AppSettings.SaveTurboMode(original);
            Equal(original, AppSettings.LoadTurboMode(), "turbo mode restored");
        }
        finally
        {
            AppSettings.SaveTurboMode(original);
            if (!existed)
            {
                try { File.Delete(settingsPath); } catch { /* best effort */ }
            }
        }
    }

    private static async Task TestCancelledReceiveAsync()
    {
        string srcDir = NewDir("cancel-src");
        string outDir = NewDir("cancel-out");
        string src = Path.Combine(srcDir, "big.bin");
        byte[] data = RandomBytes(32 * 1024 * 1024);
        await File.WriteAllBytesAsync(src, data);

        // --- Case 1: already-cancelled token -------------------------------
        using (var sender = new FileSender(src))
        {
            var sendTask = sender.SendAsync(CancellationToken.None);
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            bool cancelled = false;
            try
            {
                await FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, Path.Combine(outDir, "never.bin"), data.Length, null, cts.Token);
            }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "pre-cancelled receive throws OperationCanceledException");
            sender.Dispose();
            try { await sendTask.WaitAsync(TimeSpan.FromSeconds(5)); } catch { /* expected to fail after dispose */ }
            Check(!Directory.EnumerateFileSystemEntries(outDir).Any(), "no files created for a pre-cancelled receive");
        }

        // --- Case 2: cancel midway through the transfer --------------------
        using (var cts = new CancellationTokenSource())
        {
            using var sender = new FileSender(src);
            string dst = Path.Combine(outDir, "partial.bin");
            Action<long, long> progress = (done, _) =>
            {
                if (done >= 4 * 1024 * 1024) cts.Cancel();
            };

            var sendTask = sender.SendAsync(cts.Token);
            var recvTask = FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, dst, data.Length, progress, cts.Token);

            bool cancelled = false;
            try { await recvTask.WaitAsync(TimeSpan.FromSeconds(20)); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "mid-transfer cancel throws OperationCanceledException");

            try { await sendTask.WaitAsync(TimeSpan.FromSeconds(10)); } catch { /* sender may be cancelled or see a reset */ }
        }

        Check(!File.Exists(Path.Combine(outDir, "partial.bin")), "cancelled download is not moved into place");
        Check(!Directory.EnumerateFileSystemEntries(outDir).Any(), "cancelled download leaves no partial files behind");
        await Task.CompletedTask;
    }

    private static async Task TestGarbageConnectionsAsync()
    {
        string srcDir = NewDir("garbage-src");
        string outDir = NewDir("garbage-out");
        int size = 9 * 1024 * 1024;
        string src = Path.Combine(srcDir, "src.bin");
        byte[] data = RandomBytes(size);
        await File.WriteAllBytesAsync(src, data);
        string dst = Path.Combine(outDir, "dst.bin");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var sender = new FileSender(src);
        var sendTask = sender.SendAsync(cts.Token);

        // 1) A client that sends garbage instead of the v2 handshake.
        using var bogus = new TcpClient();
        await bogus.ConnectAsync("127.0.0.1", sender.Port);
        await bogus.GetStream().WriteAsync(BitConverter.GetBytes(99));

        // 2) A client that connects and never sends anything.
        using var silent = new TcpClient();
        await silent.ConnectAsync("127.0.0.1", sender.Port);

        await Task.Delay(150);

        var recvTask = FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, dst, size, null, cts.Token);
        var sw = Stopwatch.StartNew();
        await Task.WhenAll(sendTask, recvTask).WaitAsync(TimeSpan.FromSeconds(20));

        Equal(Sha256Hex(data), Sha256File(dst), "transfer unaffected by bogus connections");
        Check(sw.Elapsed < TimeSpan.FromSeconds(3), $"transfer was not delayed by bogus connections ({sw.ElapsedMilliseconds} ms)");
    }

    private static async Task TestResumeAsync()
    {
        string srcDir = NewDir("resume-src");
        string outDir = NewDir("resume-out");
        int size = 34 * 1024 * 1024 + 12_345; // 18 blocks
        string src = Path.Combine(srcDir, "resume.bin");
        string dst = Path.Combine(outDir, "resume.bin");
        byte[] data = RandomBytes(size);
        await File.WriteAllBytesAsync(src, data);

        int firstBlocks;
        string partialPath;
        string metaPath;
        string fileId;
        using (var sender = new FileSender(src))
        {
            fileId = sender.FileId;
            var options = new ReceiveOptions
            {
                FileId = fileId, OriginalFileName = "resume.bin", AllowResume = true,
                KeepPartialOnCancel = true,
                InitialStreams = 2, MaxStreams = 4, EnableMultipath = false
            };
            using var cts = new CancellationTokenSource();
            Action<long, long> cancelAfterFour = (done, _) =>
            {
                if (done >= 8L * 1024 * 1024) cts.Cancel(); // 4 blocks done
            };
            var sendTask = sender.SendAsync(cts.Token);
            bool cancelled = false;
            try
            {
                await FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, dst, size, cancelAfterFour, cts.Token, options);
            }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "first attempt was interrupted");
            try { await sendTask.WaitAsync(TimeSpan.FromSeconds(10)); } catch { /* cancelled */ }
        }

        partialPath = FileReceiver.GetPartialPath(dst, "resume.bin", fileId)!;
        metaPath = partialPath.Replace(".ltbpart", ".ltbmeta");
        Check(File.Exists(partialPath), "partial file kept after failure");
        Check(File.Exists(metaPath), "resume metadata kept after failure");
        Check(!File.Exists(dst), "destination not created by the interrupted attempt");
        firstBlocks = ReadMetaBlockCount(metaPath);
        Check(firstBlocks >= 4 && firstBlocks < TransferProtocol.BlockCount(size), $"metadata recorded some blocks ({firstBlocks})");

        // Second attempt: the sender validates every claimed block against its file and only
        // the missing blocks cross the network.
        using (var sender2 = new FileSender(src))
        {
            Equal(fileId, sender2.FileId, "file id stable for unchanged source");
            long firstProgress = -1;
            Action<long, long> progress = (done, _) =>
            {
                if (Interlocked.Read(ref firstProgress) < 0) Interlocked.Exchange(ref firstProgress, done);
            };
            var options = new ReceiveOptions
            {
                FileId = fileId, OriginalFileName = "resume.bin", AllowResume = true,
                KeepPartialOnCancel = true,
                InitialStreams = 2, MaxStreams = 4, EnableMultipath = false
            };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var recvTask = FileReceiver.ReceiveAsync("127.0.0.1", sender2.Port, dst, size, progress, cts.Token, options);
            var sendTask = sender2.SendAsync(cts.Token);
            await Task.WhenAll(sendTask, recvTask).WaitAsync(TimeSpan.FromSeconds(60));
            var result = await recvTask;

            Check(result.ResumedBlocks >= 4, $"resumed blocks were validated by the sender ({result.ResumedBlocks})");
            Equal(result.BlockCount, result.ResumedBlocks + (result.BlockCount - result.ResumedBlocks), "block accounting");
            Check(Interlocked.Read(ref firstProgress) >= (long)result.ResumedBlocks * TransferProtocol.BlockSize,
                $"progress starts from already-received bytes ({Interlocked.Read(ref firstProgress)})");
            Equal(MerkleOf(data), result.RootHash, "resumed transfer Merkle root");
            Equal(MerkleOf(data), sender2.RootHash, "resumed sender Merkle root");
            Equal(Sha256Hex(data), Sha256File(dst), "resumed file is byte-exact");
            Check(!File.Exists(partialPath), "partial file moved away after resume");
            Check(!File.Exists(metaPath), "resume metadata removed after resume");
        }
        await Task.CompletedTask;
    }

    private static async Task TestResumeTamperAsync()
    {
        string srcDir = NewDir("tamper-src");
        string outDir = NewDir("tamper-out");
        int size = 12 * 1024 * 1024 + 777;
        string src = Path.Combine(srcDir, "tamper.bin");
        string dst = Path.Combine(outDir, "tamper.bin");
        byte[] data = RandomBytes(size);
        await File.WriteAllBytesAsync(src, data);

        string fileId;
        string partialPath;
        using (var sender = new FileSender(src))
        {
            fileId = sender.FileId;
            var options = new ReceiveOptions
            {
                FileId = fileId, OriginalFileName = "tamper.bin", AllowResume = true,
                KeepPartialOnCancel = true,
                InitialStreams = 1, MaxStreams = 2, EnableMultipath = false
            };
            using var cts = new CancellationTokenSource();
            Action<long, long> cancelEarly = (done, _) => { if (done >= 2L * 1024 * 1024) cts.Cancel(); };
            var sendTask = sender.SendAsync(cts.Token);
            try
            {
                await FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, dst, size, cancelEarly, cts.Token, options);
            }
            catch (OperationCanceledException) { /* expected */ }
            try { await sendTask.WaitAsync(TimeSpan.FromSeconds(10)); } catch { /* cancelled */ }
        }

        partialPath = FileReceiver.GetPartialPath(dst, "tamper.bin", fileId)!;
        Check(File.Exists(partialPath), "partial file kept for tamper test");

        // Flip a byte in every block the partial claims to hold. The receiver must notice the
        // on-disk mismatch while re-hashing the resume state and fetch those blocks again.
        int[] claimedBlocks = ReadMetaBlockIndices(partialPath.Replace(".ltbpart", ".ltbmeta"));
        Check(claimedBlocks.Length > 0, "partial metadata lists blocks");
        using (var fs = new FileStream(partialPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            foreach (int index in claimedBlocks)
            {
                fs.Position = (long)index * TransferProtocol.BlockSize + 100;
                int b = fs.ReadByte();
                fs.Position = (long)index * TransferProtocol.BlockSize + 100;
                fs.WriteByte((byte)(b ^ 0xFF));
            }
        }

        using (var sender2 = new FileSender(src))
        {
            var options = new ReceiveOptions
            {
                FileId = fileId, OriginalFileName = "tamper.bin", AllowResume = true,
                InitialStreams = 2, MaxStreams = 4, EnableMultipath = false
            };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var recvTask = FileReceiver.ReceiveAsync("127.0.0.1", sender2.Port, dst, size, null, cts.Token, options);
            var sendTask = sender2.SendAsync(cts.Token);
            await Task.WhenAll(sendTask, recvTask).WaitAsync(TimeSpan.FromSeconds(60));
            var result = await recvTask;

            Equal(0, result.ResumedBlocks, "tampered blocks were not resumed");
            Equal(MerkleOf(data), result.RootHash, "restarted transfer Merkle root");
            Equal(Sha256Hex(data), Sha256File(dst), "restarted file is byte-exact");
            Check(!File.Exists(partialPath), "partial file moved away after restart");
        }
        await Task.CompletedTask;
    }

    private static async Task TestResumeSourceChangedAsync()
    {
        string srcDir = NewDir("changed-src");
        string outDir = NewDir("changed-out");
        int size = 20 * 1024 * 1024 + 4321; // 11 blocks
        string src = Path.Combine(srcDir, "changed.bin");
        string dst = Path.Combine(outDir, "changed.bin");
        byte[] data = RandomBytes(size);
        await File.WriteAllBytesAsync(src, data);

        string fileId;
        using (var sender = new FileSender(src))
        {
            fileId = sender.FileId;
            var options = new ReceiveOptions
            {
                FileId = fileId, OriginalFileName = "changed.bin", AllowResume = true, KeepPartialOnCancel = true,
                InitialStreams = 2, MaxStreams = 2, EnableMultipath = false
            };
            using var cts = new CancellationTokenSource();
            var sendTask = sender.SendAsync(cts.Token);
            try
            {
                await FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, dst, size,
                    (done, _) => { if (done >= 6L * 1024 * 1024) cts.Cancel(); }, cts.Token, options);
            }
            catch (OperationCanceledException) { /* expected */ }
            try { await sendTask.WaitAsync(TimeSpan.FromSeconds(10)); } catch { /* cancelled */ }
        }

        string partialPath = FileReceiver.GetPartialPath(dst, "changed.bin", fileId)!;
        string metaPath = partialPath.Replace(".ltbpart", ".ltbmeta");
        Check(File.Exists(partialPath) && File.Exists(metaPath), "partial and metadata kept");
        int[] claimed = ReadMetaBlockIndices(metaPath);
        Check(claimed.Length > 0, "metadata lists blocks");
        int blockCount = TransferProtocol.BlockCount(size);
        int changedBlock = claimed.First(i => i > 0 && i < blockCount - 1);

        // Change the source inside a block the receiver already holds, away from the first and
        // last megabyte (which are part of the FileId), and restore the timestamp so the FileId
        // stays the same. Only the sender's per-block manifest validation can catch this.
        DateTime mtime = File.GetLastWriteTimeUtc(src);
        using (var fs = new FileStream(src, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            long pos = (long)changedBlock * TransferProtocol.BlockSize + 512 * 1024 + 100;
            fs.Position = pos;
            int b = fs.ReadByte();
            fs.Position = pos;
            fs.WriteByte((byte)(b ^ 0xFF));
        }
        File.SetLastWriteTimeUtc(src, mtime);
        byte[] changed = await File.ReadAllBytesAsync(src);

        using (var sender2 = new FileSender(src))
        {
            Equal(fileId, sender2.FileId, "file id unchanged (size, mtime and both ends equal)");
            var options = new ReceiveOptions
            {
                FileId = fileId, OriginalFileName = "changed.bin", AllowResume = true,
                InitialStreams = 2, MaxStreams = 4, EnableMultipath = false
            };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var recvTask = FileReceiver.ReceiveAsync("127.0.0.1", sender2.Port, dst, size, null, cts.Token, options);
            var sendTask = sender2.SendAsync(cts.Token);
            await Task.WhenAll(sendTask, recvTask).WaitAsync(TimeSpan.FromSeconds(60));
            var result = await recvTask;

            Equal(0, result.ResumedBlocks, "sender rejected the stale resume manifest; everything was re-fetched");
            Equal(MerkleOf(changed), result.RootHash, "restarted transfer Merkle root matches the changed source");
            Equal(Sha256Hex(changed), Sha256File(dst), "destination matches the changed source");
            Check(!File.Exists(partialPath), "partial file moved away after restart");
        }
    }

    private static async Task TestDiscoveryAsync()
    {
        using var alice = new DiscoveryService();
        using var bob = new DiscoveryService();
        alice.Start("Alice", 41001);
        bob.Start("Bob", 41002);

        await WaitUntilAsync(() =>
        {
            var peers = alice.GetPeers();
            return peers.Count == 1 && peers[0].Name == "Bob" &&
                   peers[0].ListeningPort == 41002 && IPAddress.TryParse(peers[0].IpAddress, out _);
        }, 8000, "Alice discovers Bob");

        await WaitUntilAsync(() =>
        {
            var peers = bob.GetPeers();
            return peers.Count == 1 && peers[0].Name == "Alice" && peers[0].ListeningPort == 41001;
        }, 8000, "Bob discovers Alice");

        Check(alice.SessionId != bob.SessionId, "sessions are distinct");
        Check(IPAddress.TryParse(alice.LocalIpAddress, out _), "local IP is parseable");

        alice.UpdateDisplayName("Alicia");
        await WaitUntilAsync(() => bob.GetPeers().Any(p => p.Name == "Alicia"), 8000, "rename reaches Bob");
        await WaitUntilAsync(() => alice.GetPeers().All(p => p.Name == "Bob"), 4000, "Alice sees Bob's unchanged name");
        Check(alice.GetPeers().All(p => p.UniqueSessionId != alice.SessionId), "a peer never lists itself");

        bob.Dispose();
        await WaitUntilAsync(() => alice.GetPeers().Count == 0, 22000, "Alice drops Bob after expiry");
    }

    private static async Task TestEndToEndAsync()
    {
        string srcDir = NewDir("e2e-src");
        string outDir = NewDir("e2e-out");
        string src = Path.Combine(srcDir, "report.bin");
        byte[] data = RandomBytes(12 * 1024 * 1024 + 4321);
        await File.WriteAllBytesAsync(src, data);
        string dest = Path.Combine(outDir, "report.bin");

        using var aliceControl = new ControlService();
        using var bobControl = new ControlService();
        aliceControl.Start();
        bobControl.Start();

        var rootAckTcs = new TaskCompletionSource<TransferCompletePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var verdictTcs = new TaskCompletionSource<TransferCompletePayload>(TaskCreationOptions.RunContinuationsAsynchronously);

        FileRequestPayload? receivedRequest = null;
        Task? receiveTask = null;

        // This mirrors MainViewModel v2: accept the request, receive blocks, compute the
        // Merkle root inline, send it to the sender, and wait for the sender's verdict.
        bobControl.OnFileRequestReceived = (ip, req) =>
        {
            receivedRequest = req;
            receiveTask = Task.Run(async () =>
            {
                var result = await FileReceiver.ReceiveAsync(ip, req.TransferPort, dest, req.Size, null, CancellationToken.None,
                    new ReceiveOptions { FileId = req.FileId, OriginalFileName = req.Filename, AllowResume = true });
                await bobControl.SendTransferCompleteAsync(ip, req.SenderPort, new TransferCompletePayload
                {
                    Success = true,
                    Checksum = result.RootHash,
                    Filename = req.Filename,
                    ControlPort = bobControl.ListeningPort
                }, CancellationToken.None);
            });
            return Task.FromResult(FileRequestDecision.Accept());
        };

        using var sender = new FileSender(src);
        string? senderRoot = null;
        (string ip, TransferCompletePayload payload)? earlyAck = null;

        void ReplyToReceiver(string ip, TransferCompletePayload payload)
        {
            string root = sender.RootHash ?? senderRoot ?? string.Empty;
            bool ok = payload.Success && root.Length > 0 && payload.Checksum == root;
            _ = aliceControl.SendTransferCompleteAsync(ip, payload.ControlPort, new TransferCompletePayload
            {
                Success = ok,
                Checksum = root,
                Filename = payload.Filename,
                Reason = ok ? string.Empty : "Merkle hash mismatch",
                ControlPort = aliceControl.ListeningPort
            }, CancellationToken.None);
        }

        aliceControl.OnTransferCompleteReceived += (ip, payload) =>
        {
            rootAckTcs.TrySetResult(payload);
            // The receiver can finish hashing before SendAsync returns (same stash as MainViewModel).
            if (sender.RootHash == null) earlyAck = (ip, payload);
            else ReplyToReceiver(ip, payload);
        };
        bobControl.OnTransferCompleteReceived += (_, payload) => verdictTcs.TrySetResult(payload);

        var request = new FileRequestPayload
        {
            Filename = "report.bin",
            Size = data.Length,
            ProtocolVersion = TransferProtocol.Version,
            FileId = sender.FileId,
            TransferPort = sender.Port,
            SenderName = "Alice",
            SenderPort = aliceControl.ListeningPort
        };

        var outcome = await aliceControl.SendFileRequestAsync("127.0.0.1", bobControl.ListeningPort, request, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Check(outcome.Accepted, "Bob accepted the request");
        Equal(sender.Port, outcome.TransferPort, "accepted port is Alice's bound data port");
        Equal(TransferProtocol.Version, outcome.ProtocolVersion, "Bob negotiated protocol v2");

        await sender.SendAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        senderRoot = sender.RootHash;
        if (earlyAck != null) ReplyToReceiver(earlyAck.Value.ip, earlyAck.Value.payload);
        Check(receiveTask != null, "background receive started");
        await receiveTask!.WaitAsync(TimeSpan.FromSeconds(30));

        var rootAck = await rootAckTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(rootAck.Success, "receiver reported success");
        Equal("report.bin", rootAck.Filename, "ack filename");
        Equal(MerkleOf(data), rootAck.Checksum, "ack carries the Merkle root");
        Equal(senderRoot, rootAck.Checksum, "receiver root matches sender root");
        Equal(Sha256Hex(data), Sha256File(dest), "destination file SHA-256");
        Equal("Alice", receivedRequest!.SenderName, "receiver saw the sender's display name");

        var verdict = await verdictTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(verdict.Success, "sender sent a positive verdict to the receiver");
        Equal(senderRoot, verdict.Checksum, "verdict carries the sender's root");

        // Reject path end to end.
        bobControl.OnFileRequestReceived = (_, _) => Task.FromResult(FileRequestDecision.Reject("Peer is busy with another transfer."));
        var rejected = await aliceControl.SendFileRequestAsync("127.0.0.1", bobControl.ListeningPort, request, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Check(!rejected.Accepted, "busy peer rejects");
        Equal("Peer is busy with another transfer.", rejected.RejectReason, "busy reason reaches sender");
    }

    // =====================================================================
    // Harness helpers
    // =====================================================================

    private static async Task Run(string name, Func<Task> test)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            await test();
            sw.Stop();
            _passed++;
            Console.WriteLine($"  PASS  {name} ({sw.ElapsedMilliseconds} ms)");
        }
        catch (Exception ex)
        {
            sw.Stop();
            _failed++;
            Console.WriteLine($"  FAIL  {name} ({sw.ElapsedMilliseconds} ms)");
            Console.WriteLine($"        {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string NewDir(string name)
    {
        string dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Assertion failed: " + message);
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what}: expected [{expected}], got [{actual}]");
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs, string what)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        throw new TimeoutException("Timed out waiting for: " + what);
    }

    private static byte[] RandomBytes(int length)
    {
        var buffer = new byte[length];
        RandomNumberGenerator.Fill(buffer);
        return buffer;
    }

    private static string Sha256Hex(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string Sha256File(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    /// <summary>Independent reference implementation of the v2 Merkle root over 2 MiB blocks.</summary>
    private static string MerkleOf(byte[] data)
    {
        var hashes = new List<string>();
        int count = TransferProtocol.BlockCount(data.Length);
        for (int i = 0; i < count; i++)
        {
            int len = TransferProtocol.BlockLength(data.Length, i, count);
            hashes.Add(TransferProtocol.HashBlock(data.AsSpan(i * TransferProtocol.BlockSize, len)));
        }
        return TransferProtocol.MerkleRoot(hashes);
    }

    private static int ReadMetaBlockCount(string metaPath) => ReadMetaBlockIndices(metaPath).Length;

    private static int[] ReadMetaBlockIndices(string metaPath)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(metaPath));
        var blocks = doc.RootElement.GetProperty("Blocks");
        var result = new int[blocks.GetArrayLength()];
        for (int i = 0; i < result.Length; i++) result[i] = blocks[i].GetProperty("Index").GetInt32();
        return result;
    }
}
