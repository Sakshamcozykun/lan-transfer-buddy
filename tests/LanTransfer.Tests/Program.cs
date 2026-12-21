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
/// Dependency-free test harness for the LAN Transfer Buddy core.
/// Exercises the real services over loopback: checksum helpers, chunk planning,
/// the TCP control channel, parallel file transfer, cancellation cleanup,
/// UDP discovery (including two instances on one machine) and a full end-to-end flow.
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
        Console.WriteLine("LAN Transfer Buddy - core test suite");
        Console.WriteLine(new string('-', 56));

        _root = Path.Combine(Path.GetTempPath(), "LanTransferBuddyTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        try
        {
            await Run("Checksum vectors and size formatting", TestChecksumsAsync);
            await Run("Chunk planning", TestChunkPlan);
            await Run("Control channel: accept / reject / verification ack", TestControlChannelAsync);
            await Run("Parallel transfers: 0 B to 33 MB, byte-exact", TestTransfersAsync);
            await Run("Cancelled receive cleans up partial files", TestCancelledReceiveAsync);
            await Run("Garbage connections do not break a transfer", TestGarbageConnectionsAsync);
            await Run("Discovery: two local instances find each other", TestDiscoveryAsync);
            await Run("End-to-end: request -> accept -> transfer -> verify -> ack", TestEndToEndAsync);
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

        // Progress overload must return the same digest and report the final size.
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

    private static Task TestChunkPlan()
    {
        long MB = 1024 * 1024;
        long[] sizes = { 0, 1, 1000, MB - 1, MB, 8 * MB, 8 * MB + 1, 16 * MB, 24 * MB, 32 * MB, 33 * MB, 5L * 1024 * MB, 100L * 1024 * MB };

        foreach (long size in sizes)
        {
            var chunks = TransferPlan.ComputeChunks(size);
            Check(chunks.Length is >= 1 and <= TransferPlan.MaxParallelStreams, $"chunk count 1..4 for {size}");
            long offset = 0;
            for (int i = 0; i < chunks.Length; i++)
            {
                Equal(offset, chunks[i].Offset, $"chunk {i} offset for size {size}");
                Check(chunks[i].Length > 0 || size == 0, $"chunk {i} non-empty for size {size}");
                offset += chunks[i].Length;
            }
            Equal(size, offset, $"chunks cover the whole file ({size})");
        }

        Equal(1, TransferPlan.ComputeChunks(0).Length, "0 bytes -> 1 chunk");
        Equal(1, TransferPlan.ComputeChunks(8 * MB).Length, "8 MB -> 1 chunk");
        Equal(2, TransferPlan.ComputeChunks(8 * MB + 1).Length, "8 MB + 1 -> 2 chunks");
        Equal(4, TransferPlan.ComputeChunks(32 * MB).Length, "32 MB -> 4 chunks");
        Equal(4, TransferPlan.ComputeChunks(33 * MB).Length, "33 MB -> 4 chunks");
        Equal(4, TransferPlan.ComputeChunks(100L * 1024 * MB).Length, "100 GB -> capped at 4 chunks");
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
        Equal("127.0.0.1", seenIp, "receiver sees remote IP");
        Equal("notes.txt", seenRequest!.Filename, "filename delivered");
        Equal("Alice", seenRequest.SenderName, "sender name delivered");
        Equal(senderSide.ListeningPort, seenRequest.SenderPort, "sender control port delivered");
        Equal(1234L, seenRequest.Size, "size delivered");

        // Reject path carries the reason back.
        receiverSide.OnFileRequestReceived = (_, _) => Task.FromResult(FileRequestDecision.Reject("Disk is full"));
        var rejected = await senderSide.SendFileRequestAsync("127.0.0.1", receiverSide.ListeningPort, request, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Check(!rejected.Accepted, "request rejected");
        Equal("Disk is full", rejected.RejectReason, "reject reason delivered");

        // Verification acknowledgement travels back on a fresh connection.
        var ackTcs = new TaskCompletionSource<(string ip, TransferCompletePayload payload)>(TaskCreationOptions.RunContinuationsAsynchronously);
        senderSide.OnTransferCompleteReceived += (ip, payload) => ackTcs.TrySetResult((ip, payload));
        await receiverSide.SendTransferCompleteAsync("127.0.0.1", senderSide.ListeningPort, new TransferCompletePayload
        {
            Success = true,
            Checksum = new string('b', 64),
            Filename = "notes.txt"
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        var ack = await ackTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Equal("127.0.0.1", ack.ip, "ack remote IP");
        Check(ack.payload.Success, "ack success flag");
        Equal("notes.txt", ack.payload.Filename, "ack filename");
        Equal(new string('b', 64), ack.payload.Checksum, "ack checksum");
    }

    private static async Task TestTransfersAsync()
    {
        string srcDir = NewDir("xfer-src");
        string outDir = NewDir("xfer-out");
        int MB = 1024 * 1024;
        int[] sizes = { 0, 1, 513, 100_000, 8 * MB, 8 * MB + 12_345, 33 * MB + 777 };

        foreach (int size in sizes)
        {
            string src = Path.Combine(srcDir, $"src-{size}.bin");
            string dst = Path.Combine(outDir, $"dst-{size}.bin");
            byte[] data = RandomBytes(size);
            await File.WriteAllBytesAsync(src, data);
            string expectedHash = Sha256Hex(data);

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
            Equal(TransferPlan.ComputeChunks(size).Length, sender.ChunkCount, $"sender chunk count for {size}");
            sender.OnProgress = progress;

            // Start the receiver immediately: the listener already exists, so the
            // connections queue in the backlog even before SendAsync is awaited.
            var recvTask = FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, dst, size, progress, cts.Token);
            var sendTask = sender.SendAsync(cts.Token);
            await Task.WhenAll(sendTask, recvTask);

            Equal(expectedHash, Sha256File(dst), $"received bytes match for {size} bytes ({ChecksumHelper.FormatFileSize(size)})");
            Equal(size, File.ReadAllBytes(dst).Length, $"received file length for {size}");
            Equal((long)size, Interlocked.Read(ref maxDone), $"progress reached 100% for {size}");
            if (size > 0)
            {
                Equal((long)size, Interlocked.Read(ref reportedTotal), $"progress total matches for {size}");
                Check(Volatile.Read(ref progressCalls) > 0, $"progress was reported for {size}");
            }
            Check(!Directory.EnumerateFiles(outDir, "*.part").Any(), $"no temp files left for {size}");

            if (size >= 8 * MB)
                Console.WriteLine($"        {ChecksumHelper.FormatFileSize(size),9} sent over {sender.ChunkCount} stream(s), sha256 verified");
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

        // 1) A client that claims an out-of-range chunk.
        using var bogusIndex = new TcpClient();
        await bogusIndex.ConnectAsync("127.0.0.1", sender.Port);
        await bogusIndex.GetStream().WriteAsync(BitConverter.GetBytes(99));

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

        // Renames propagate quickly thanks to the immediate announcement.
        alice.UpdateDisplayName("Alicia");
        await WaitUntilAsync(() => bob.GetPeers().Any(p => p.Name == "Alicia"), 8000, "rename reaches Bob");
        await WaitUntilAsync(() => alice.GetPeers().All(p => p.Name == "Bob"), 4000, "Alice sees Bob's unchanged name");
        Check(alice.GetPeers().All(p => p.UniqueSessionId != alice.SessionId), "a peer never lists itself");

        // Disposing must stop heartbeats; the peer expires within the expiry window.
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
        string checksum = Sha256Hex(data);
        string dest = Path.Combine(outDir, "report.bin");

        using var aliceControl = new ControlService();
        using var bobControl = new ControlService();
        aliceControl.Start();
        bobControl.Start();

        var ackTcs = new TaskCompletionSource<TransferCompletePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        aliceControl.OnTransferCompleteReceived += (_, payload) => ackTcs.TrySetResult(payload);

        FileRequestPayload? receivedRequest = null;
        Task? receiveTask = null;

        // This mirrors MainViewModel: accept the request, receive in the background,
        // verify the checksum, then report the result back to the sender's control port.
        bobControl.OnFileRequestReceived = (ip, req) =>
        {
            receivedRequest = req;
            receiveTask = Task.Run(async () =>
            {
                await FileReceiver.ReceiveAsync(ip, req.TransferPort, dest, req.Size, null, CancellationToken.None);
                string actual = Sha256File(dest);
                bool ok = string.Equals(actual, req.Checksum, StringComparison.OrdinalIgnoreCase);
                await bobControl.SendTransferCompleteAsync(ip, req.SenderPort, new TransferCompletePayload
                {
                    Success = ok,
                    Checksum = actual,
                    Filename = req.Filename,
                    Reason = ok ? string.Empty : "Checksum mismatch"
                }, CancellationToken.None);
            });
            return Task.FromResult(FileRequestDecision.Accept());
        };

        using var sender = new FileSender(src);
        var request = new FileRequestPayload
        {
            Filename = "report.bin",
            Size = data.Length,
            Checksum = checksum,
            TransferPort = sender.Port,
            SenderName = "Alice",
            SenderPort = aliceControl.ListeningPort
        };

        var outcome = await aliceControl.SendFileRequestAsync("127.0.0.1", bobControl.ListeningPort, request, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Check(outcome.Accepted, "Bob accepted the request");
        Equal(sender.Port, outcome.TransferPort, "accepted port is Alice's bound data port");

        await sender.SendAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        Check(receiveTask != null, "background receive started");
        await receiveTask!.WaitAsync(TimeSpan.FromSeconds(30));

        var ack = await ackTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(ack.Success, "receiver reported success");
        Equal("report.bin", ack.Filename, "ack filename");
        Equal(checksum, ack.Checksum, "ack checksum");
        Equal(checksum, Sha256File(dest), "destination file checksum");
        Equal("Alice", receivedRequest!.SenderName, "receiver saw the sender's display name");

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
}
