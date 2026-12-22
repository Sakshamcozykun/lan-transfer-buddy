using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using LanTransfer.Networking;

namespace LanTransfer.Bench;

/// <summary>
/// Loopback benchmark for the v2 transport engine.
///
/// Usage:
///   dotnet run --project tools/LanTransfer.Bench -c Release -- [--mb 1024] [--runs 3] [--keep]
///       [--turbo] [--streams N] [--init N] [--max N] [--pipeline N] [--sockbuf MB]
///
/// Sends a generated file from a FileSender to a FileReceiver over 127.0.0.1, three runs
/// by default, and prints wall time, MiB/s, CPU utilization, allocation churn and stream
/// usage, plus an iperf3 loopback reference when iperf3 is on PATH. Because both ends run
/// in this process, "CPU%" is total process CPU time / wall time (one core = 100%).
///
/// Tuning flags override the receiver options:
///   --turbo       8→16 adaptive streams, pipeline 4, 2 MiB socket buffers
///   --streams N   exactly N persistent streams (adaptive ramp off)
///   --init N      starting streams when ramping        --max N   stream cap
///   --pipeline N  block requests in flight per stream  --sockbuf MB  TCP receive buffer (0 = OS)
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        long mb = 1024;
        int runs = 3;
        bool keep = false;
        bool turbo = false;
        var options = new ReceiveOptions();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--mb" when i + 1 < args.Length:
                    mb = long.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--runs" when i + 1 < args.Length:
                    runs = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--keep":
                    keep = true;
                    break;
                case "--turbo":
                    turbo = true;
                    options.EnableTurbo();
                    break; // later tuning flags override the preset
                case "--streams" when i + 1 < args.Length:
                    int streams = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    options.InitialStreams = streams;
                    options.MaxStreams = streams;
                    options.AdaptiveStreams = false;
                    break;
                case "--init" when i + 1 < args.Length:
                    options.InitialStreams = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--max" when i + 1 < args.Length:
                    options.MaxStreams = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--pipeline" when i + 1 < args.Length:
                    options.PipelineDepth = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--sockbuf" when i + 1 < args.Length:
                    options.SocketBufferBytes = int.Parse(args[++i], CultureInfo.InvariantCulture) * 1024 * 1024;
                    break;
                default:
                    Console.Error.WriteLine($"Unknown argument: {args[i]}");
                    return 2;
            }
        }

        if (mb <= 0 || runs <= 0)
        {
            Console.Error.WriteLine("--mb and --runs must be positive.");
            return 2;
        }

        const long MiB = 1024 * 1024;
        long bytes = mb * MiB;
        string root = Path.Combine(Path.GetTempPath(), "LanTransferBench");
        Directory.CreateDirectory(root);
        string src = Path.Combine(root, $"src-{mb}mb.bin");
        if (!File.Exists(src) || new FileInfo(src).Length != bytes)
        {
            Console.WriteLine($"Generating {mb} MiB test file in {root} …");
            GenerateFile(src, bytes);
        }

        Console.WriteLine($"LAN Transfer Buddy v2 benchmark — {mb} MiB, {runs} run(s), loopback 127.0.0.1, block {TransferProtocol.BlockSize / MiB} MiB");
        Console.WriteLine($"Source: {src} ({new FileInfo(src).Length / (double)MiB:0.0} MiB)");
        Console.WriteLine($"Tuning: {(turbo ? "Turbo" : "custom")} — streams {options.InitialStreams}→{options.MaxStreams}" +
                          $"{(options.AdaptiveStreams ? " (adaptive)" : " (fixed)")}, pipeline {options.PipelineDepth}, " +
                          $"socket buffer {(options.SocketBufferBytes == 0 ? "OS default" : $"{options.SocketBufferBytes / MiB} MiB")}");
        Console.WriteLine();
        Console.WriteLine("  Run   Time(s)     MiB/s    MB/s    CPU%   Alloc(MB)   Streams   Merkle OK");

        Process process = Process.GetCurrentProcess();
        double best = 0;
        int lastStreams = 0;
        for (int run = 1; run <= runs; run++)
        {
            string dst = Path.Combine(root, $"dst-{run}.bin");
            TryDelete(dst);
            using var sender = new FileSender(src);
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(60));

            GC.Collect();
            GC.WaitForPendingFinalizers();
            long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
            TimeSpan cpuBefore = process.TotalProcessorTime;
            var sw = Stopwatch.StartNew();

            var recvTask = FileReceiver.ReceiveAsync("127.0.0.1", sender.Port, dst, bytes, null, cts.Token, options);
            var sendTask = sender.SendAsync(cts.Token);
            await Task.WhenAll(sendTask, recvTask);
            sw.Stop();

            TimeSpan cpuAfter = process.TotalProcessorTime;
            long allocAfter = GC.GetTotalAllocatedBytes(precise: true);
            ReceiveResult result = await recvTask;

            double seconds = sw.Elapsed.TotalSeconds;
            double mibPerSecond = mb / seconds;
            double mbPerSecond = bytes / seconds / 1_000_000.0;
            double cpuPercent = (cpuAfter - cpuBefore).TotalMilliseconds / sw.Elapsed.TotalMilliseconds * 100.0;
            double allocMb = (allocAfter - allocBefore) / (double)MiB;
            bool merkleOk = string.Equals(sender.RootHash, result.RootHash, StringComparison.Ordinal);
            best = Math.Max(best, mibPerSecond);
            lastStreams = sender.StreamsUsed;

            Console.WriteLine($"{run,5}   {seconds,7:0.000}  {mibPerSecond,8:0.0} {mbPerSecond,7:0.0} {cpuPercent,6:0}  {allocMb,10:0.0}  {sender.StreamsUsed,8}   {(merkleOk ? "yes" : "NO")}");

            if (!merkleOk) Console.Error.WriteLine("  WARNING: sender and receiver Merkle roots differ!");
            TryDelete(dst);
        }

        Console.WriteLine();
        Console.WriteLine($"Best: {best:0.0} MiB/s ({best * MiB / 1_000_000.0:0.0} MB/s) with {lastStreams} stream(s).");
        if (runs > 1) Console.WriteLine("(Run 1 includes cold page-cache reads; later runs measure cached-source throughput.)");

        string? iperf = await TryIperf3Async();
        if (iperf != null) Console.WriteLine("iperf3 loopback reference: " + iperf);
        else Console.WriteLine("iperf3 not found on PATH — skipped the TCP reference measurement.");

        if (!keep)
        {
            TryDelete(src);
            try { Directory.Delete(root); } catch { /* best effort */ }
        }
        return 0;
    }

    private static void GenerateFile(string path, long bytes)
    {
        using var fs = File.Create(path);
        byte[] chunk = new byte[4 * 1024 * 1024];
        new Random(42).NextBytes(chunk);
        long written = 0;
        while (written < bytes)
        {
            int n = (int)Math.Min(chunk.Length, bytes - written);
            fs.Write(chunk, 0, n);
            written += n;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
    }

    private static async Task<string?> TryIperf3Async()
    {
        try
        {
            var psi = new ProcessStartInfo("iperf3", "-c 127.0.0.1 -t 3 -P 4 --json")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using Process? p = Process.Start(psi);
            if (p == null) return null;
            string stdout = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            if (p.ExitCode != 0) return null;
            using var doc = JsonDocument.Parse(stdout);
            double bps = doc.RootElement.GetProperty("end").GetProperty("sum_received").GetProperty("bits_per_second").GetDouble();
            return $"{bps / 8.0 / (1024 * 1024):0.0} MiB/s ({bps / 1_000_000_000:0.00} Gbps) over 4 streams";
        }
        catch
        {
            return null;
        }
    }
}
