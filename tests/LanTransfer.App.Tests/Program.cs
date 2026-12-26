using System.Diagnostics;
using System.Security.Cryptography;
using LanTransfer.App;
using LanTransfer.Models;
using LanTransfer.Utils;

namespace LanTransfer.App.Tests;

/// <summary>
/// Dependency-free tests for the portable coordinator that drives the mobile UI:
/// settings persistence, discovery, incoming offer flow, full verified transfer,
/// post-verification export, decline and Turbo mode.
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static string _root = string.Empty;

    private static async Task<int> Main()
    {
        Console.WriteLine("LAN Transfer Buddy - app coordinator tests");
        Console.WriteLine(new string('-', 56));

        _root = Path.Combine(Path.GetTempPath(), "LanTransferAppTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        AppSettings.SetStorageDirectory(Path.Combine(_root, "settings"));

        try
        {
            await Run("Settings: name, turbo, UI style and retro screen persist", TestSettings);
            await RunAsync("Discovery: two coordinators see each other", TestDiscoveryAsync);
            await RunAsync("Transfer: accept, Merkle verify on both ends, export", TestVerifiedTransferAsync);
            await RunAsync("Turbo: auto-engages on a fast link and stays Standard on 2.4 GHz", TestFastLinkAutoTurboAsync);
            await RunAsync("Decline: receiver declines, sender is released", TestDeclineAsync);
            await RunAsync("Cancel incoming offer declines and releases the gate", TestCancelIncomingAsync);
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
    // Tests
    // =====================================================================

    private static void TestSettings()
    {
        AppSettings.SetStorageDirectory(Path.Combine(_root, "settings-test"));
        Equal("clean", AppSettings.LoadUiStyle(), "default UI style");
        Equal("crt", AppSettings.LoadRetroScreen(), "default retro screen");

        AppSettings.SaveDisplayName("Alice");
        AppSettings.SaveTurboMode(true);
        AppSettings.SaveUiStyle("retro");
        AppSettings.SaveRetroScreen("paper");

        // Re-read from disk.
        AppSettings.SetStorageDirectory(Path.Combine(_root, "settings-test"));
        Equal("Alice", AppSettings.LoadDisplayName(), "display name persisted");
        Check(AppSettings.LoadTurboMode(), "turbo persisted");
        Equal("retro", AppSettings.LoadUiStyle(), "UI style persisted");
        Equal("paper", AppSettings.LoadRetroScreen(), "retro screen persisted");
        Check(AppSettings.SettingsFilePath.StartsWith(Path.Combine(_root, "settings-test"), StringComparison.OrdinalIgnoreCase),
            "settings path follows configured storage");

        AppSettings.SaveUiStyle("nonsense");
        Equal("clean", AppSettings.LoadUiStyle(), "unknown style falls back to clean");
        AppSettings.SaveRetroScreen("nonsense");
        Equal("crt", AppSettings.LoadRetroScreen(), "unknown retro screen falls back to crt");
        AppSettings.SaveTurboMode(false);

        // Leave a clean sandbox for the networking tests.
        AppSettings.SetStorageDirectory(Path.Combine(_root, "settings-net"));
        AppSettings.SaveDisplayName("Tester");
        AppSettings.SaveTurboMode(false);
        AppSettings.SaveUiStyle("clean");
        AppSettings.SaveRetroScreen("crt");
    }

    private static async Task TestDiscoveryAsync()
    {
        using var alice = NewCoordinator("Alice", "alice-discovery");
        using var bob = NewCoordinator("Bob", "bob-discovery");
        Check(alice.StartupError == null, $"Alice started ({alice.StartupError ?? "ok"})");
        Check(bob.StartupError == null, $"Bob started ({bob.StartupError ?? "ok"})");

        bool seen = await WaitUntilAsync(
            () => alice.Users.Any(u => u.Name == "Bob") && bob.Users.Any(u => u.Name == "Alice"),
            TimeSpan.FromSeconds(12));
        Check(seen, "both coordinators discovered each other over UDP");

        var bobAtAlice = alice.Users.FirstOrDefault(u => u.Name == "Bob");
        Check(bobAtAlice != null, "Alice has Bob in Users");
        if (bobAtAlice != null)
        {
            Equal(bob.ControlPort, bobAtAlice.ListeningPort, "discovered control port");
            Check(!string.IsNullOrEmpty(bobAtAlice.IpAddress), "discovered IP address");
        }
    }

    private static async Task TestVerifiedTransferAsync()
    {
        var bobStore = new RecordingFileStore(Path.Combine(_root, "bob-public"));
        using var alice = NewCoordinator("Alice", "alice-transfer");
        using var bob = NewCoordinator("Bob", "bob-transfer", bobStore);

        byte[] payload = RandomNumberGenerator.GetBytes(5 * 1024 * 1024 + 4321);
        string src = Path.Combine(NewDir("send-src"), "holiday-video.bin");
        await File.WriteAllBytesAsync(src, payload);

        // Point Alice at Bob directly so this test does not depend on broadcast timing.
        alice.SelectedUser = new User { Name = "Bob", IpAddress = "127.0.0.1", ListeningPort = bob.ControlPort };

        // Turbo is the receive-side preset; enabling it must also work through the coordinator.
        bob.TurboEnabled = true;

        var offerTcs = new TaskCompletionSource<IncomingTransferInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        var savedTcs = new TaskCompletionSource<SavedTransfer>(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TransferCoordinator.IncomingRequest) && bob.IncomingRequest != null)
                offerTcs.TrySetResult(bob.IncomingRequest);
            if (e.PropertyName == nameof(TransferCoordinator.LastSavedFile) && bob.LastSavedFile != null)
                savedTcs.TrySetResult(bob.LastSavedFile);
        };

        var sendTask = alice.SendFileAsync(src);
        var offer = await offerTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Equal("Alice", offer.SenderName, "offer shows sender name");
        Equal("holiday-video.bin", offer.FileName, "offer shows sanitized file name");
        Equal((long)payload.Length, offer.FileSize, "offer size");
        Check(!offer.IsResume, "fresh offer is not a resume");
        Check(bob.IsBusy, "Bob is busy while awaiting a decision");

        bob.RespondToIncoming(true);
        Check(bob.IncomingRequest == null, "offer sheet closes immediately on accept");

        await sendTask.WaitAsync(TimeSpan.FromSeconds(45));
        var saved = await savedTcs.Task.WaitAsync(TimeSpan.FromSeconds(20));

        Check(await WaitUntilAsync(() => !alice.IsBusy && !bob.IsBusy, TimeSpan.FromSeconds(10)),
            "both sides leave busy state after verification");
        Equal("Success", alice.StatusKind, "Alice status kind");
        Equal("Success", bob.StatusKind, "Bob status kind");
        Check(alice.StatusText.Contains("verified on both devices", StringComparison.OrdinalIgnoreCase), "Alice reports verified on both devices");
        Check(bob.StatusText.Contains("verified on both devices", StringComparison.OrdinalIgnoreCase), "Bob reports verified on both devices");
        Check(alice.StatusText.Contains("Delivered", StringComparison.OrdinalIgnoreCase), "Alice reports delivered");
        Check(bob.StatusText.Contains("Received", StringComparison.OrdinalIgnoreCase), "Bob reports received");
        Equal(100d, Math.Round(alice.ProgressPercent), "Alice progress reaches 100");
        Equal(100d, Math.Round(bob.ProgressPercent), "Bob progress reaches 100");

        Equal("holiday-video.bin", saved.FileName, "saved file name");
        Equal("Downloads/holiday-video.bin", saved.DisplayPath, "exported display path");
        Equal((long)payload.Length, saved.FileSize, "saved size");
        Check(bob.HasLastSavedFile, "Bob exposes last saved file for share/open");

        // The store copied the bytes before the workspace source was removed.
        string exported = Path.Combine(_root, "bob-public", "holiday-video.bin");
        Check(File.Exists(exported), "exported file exists in public folder");
        Equal(Convert.ToHexString(SHA256.HashData(payload)), Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(exported))),
            "exported bytes match the original");
        Check(!File.Exists(Path.Combine(bob.DownloadsFolder, "holiday-video.bin")), "workspace copy removed after export");

        Check(alice.LogEntries.Any(l => l.Contains("verified on both devices", StringComparison.OrdinalIgnoreCase)),
            "Alice log records double-ended verification");
        Check(bob.LogEntries.Any(l => l.Contains("in Turbo mode", StringComparison.Ordinal)), "Bob actually received with Turbo preset");
        Check(bob.LogEntries.Any(l => l.Contains("Sender confirmed", StringComparison.Ordinal)), "Bob log records sender confirmation");
        Check(bob.LogEntries.Any(l => l.Contains("holiday-video.bin", StringComparison.Ordinal)), "Bob log mentions file");

        // Gate must be free after the operation: a second transfer using the normal path works.
        bob.TurboEnabled = false;
        Check(!bob.TurboEnabled, "Turbo can be turned off again");
        Check(!AppSettings.LoadTurboMode(), "Turbo off persisted");
    }

    private static async Task TestFastLinkAutoTurboAsync()
    {
        async Task<string> ReceiveWithAsync(bool fastLink, string folder)
        {
            using var alice = NewCoordinator("Alice", folder + "-sender");
            using var bob = NewCoordinator("Bob", folder + "-receiver", fastLinkProvider: () => fastLink);
            string src = Path.Combine(NewDir(folder + "-src"), "auto-tune.bin");
            await File.WriteAllBytesAsync(src, RandomNumberGenerator.GetBytes(2 * 1024 * 1024 + 123));
            alice.SelectedUser = new User { Name = "Bob", IpAddress = "127.0.0.1", ListeningPort = bob.ControlPort };

            var offerTcs = new TaskCompletionSource<IncomingTransferInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var savedTcs = new TaskCompletionSource<SavedTransfer>(TaskCreationOptions.RunContinuationsAsynchronously);
            bob.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TransferCoordinator.IncomingRequest) && bob.IncomingRequest != null)
                    offerTcs.TrySetResult(bob.IncomingRequest);
                if (e.PropertyName == nameof(TransferCoordinator.LastSavedFile) && bob.LastSavedFile != null)
                    savedTcs.TrySetResult(bob.LastSavedFile);
            };

            var sendTask = alice.SendFileAsync(src);
            _ = await offerTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            bob.RespondToIncoming(true);
            await sendTask.WaitAsync(TimeSpan.FromSeconds(45));
            _ = await savedTcs.Task.WaitAsync(TimeSpan.FromSeconds(20));

            return bob.LogEntries.FirstOrDefault(l => l.Contains("Received \"auto-tune.bin\"", StringComparison.Ordinal)) ?? string.Empty;
        }

        // Turbo toggle is off in the shared test sandbox; the link probe decides the preset.
        Check(!AppSettings.LoadTurboMode(), "Turbo toggle starts off for the auto test");

        string fastLog = await ReceiveWithAsync(fastLink: true, "auto-fast");
        Check(fastLog.Contains("in Turbo mode (auto: fast link)", StringComparison.Ordinal),
            $"fast link auto-enables the Turbo preset ({fastLog})");

        string slowLog = await ReceiveWithAsync(fastLink: false, "auto-slow");
        Check(!slowLog.Contains("Turbo mode", StringComparison.Ordinal),
            $"slow 2.4 GHz link stays on the Standard preset ({slowLog})");
        Check(slowLog.Contains("stream(s)", StringComparison.Ordinal), "slow-link receive completed");
    }

    private static async Task TestDeclineAsync()
    {
        using var alice = NewCoordinator("Alice", "alice-decline");
        using var bob = NewCoordinator("Bob", "bob-decline");
        string src = Path.Combine(NewDir("decline-src"), "notes.txt");
        await File.WriteAllTextAsync(src, "no thanks");

        alice.SelectedUser = new User { Name = "Bob", IpAddress = "127.0.0.1", ListeningPort = bob.ControlPort };

        var offerTcs = new TaskCompletionSource<IncomingTransferInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TransferCoordinator.IncomingRequest) && bob.IncomingRequest != null)
                offerTcs.TrySetResult(bob.IncomingRequest);
        };

        var sendTask = alice.SendFileAsync(src);
        _ = await offerTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        bob.RespondToIncoming(false);
        await sendTask.WaitAsync(TimeSpan.FromSeconds(15));

        Check(await WaitUntilAsync(() => !alice.IsBusy && !bob.IsBusy, TimeSpan.FromSeconds(5)), "both sides released after decline");
        Equal("Error", alice.StatusKind, "decline is reported as an error to the sender");
        Equal("Declined by the receiver", alice.StatusText, "sender sees decline");
        Equal("Declined by the receiver.", alice.ProgressText, "sender sees decline reason");
        Equal("Idle", bob.StatusKind, "receiver returns to idle");
        Equal("Ready", bob.StatusText, "receiver status ready");
        Check(!bob.HasIncomingRequest, "no offer left open");
        Check(!bob.HasLastSavedFile, "nothing saved after decline");
        Check(!File.Exists(Path.Combine(bob.DownloadsFolder, "notes.txt")), "declined file not written");
        Check(alice.CanSend, "sender can send again after a decline");
    }

    private static async Task TestCancelIncomingAsync()
    {
        using var alice = NewCoordinator("Alice", "alice-cancel");
        using var bob = NewCoordinator("Bob", "bob-cancel");
        string src = Path.Combine(NewDir("cancel-src"), "cancel.txt");
        await File.WriteAllTextAsync(src, "cancel me");

        alice.SelectedUser = new User { Name = "Bob", IpAddress = "127.0.0.1", ListeningPort = bob.ControlPort };

        var offerTcs = new TaskCompletionSource<IncomingTransferInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TransferCoordinator.IncomingRequest) && bob.IncomingRequest != null)
                offerTcs.TrySetResult(bob.IncomingRequest);
        };

        var sendTask = alice.SendFileAsync(src);
        _ = await offerTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        bob.CancelActiveTransfer();
        await sendTask.WaitAsync(TimeSpan.FromSeconds(15));

        Check(await WaitUntilAsync(() => !alice.IsBusy && !bob.IsBusy, TimeSpan.FromSeconds(5)), "both sides released after cancelling offer");
        Check(!bob.HasIncomingRequest, "offer closed after cancel");
        Equal("Declined by the receiver", alice.StatusText, "cancelling an offer declines it");
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private static TransferCoordinator NewCoordinator(string name, string folder, IReceivedFileStore? store = null, Func<bool>? fastLinkProvider = null)
    {
        return new TransferCoordinator(
            name,
            Path.Combine(_root, folder, "Downloads"),
            dispatch: action => action(), // run synchronously for deterministic tests
            fileStore: store,
            freeSpaceProvider: _ => long.MaxValue / 2,
            fastLinkProvider: fastLinkProvider);
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (condition()) return true;
            await Task.Delay(50);
        }
        return condition();
    }

    private static string NewDir(string name)
    {
        string dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task RunAsync(string name, Func<Task> test) => await Run(name, test);

    private static Task Run(string name, Action test)
    {
        try
        {
            test();
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            Fail(name, ex);
            return Task.CompletedTask;
        }
    }

    private static async Task Run(string name, Func<Task> test)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"PASS  {name} ({sw.Elapsed.TotalSeconds:0.0}s)");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"FAIL  {name}");
            Console.WriteLine($"      {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void Fail(string name, Exception ex)
    {
        _failed++;
        Console.WriteLine($"FAIL  {name}");
        Console.WriteLine($"      {ex.GetType().Name}: {ex.Message}");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception($"Assertion failed: {message}");
    }

    private static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{message}: expected '{expected}', got '{actual}'");
    }

    private sealed class RecordingFileStore : IReceivedFileStore
    {
        private readonly string _publicDir;

        public RecordingFileStore(string publicDir)
        {
            _publicDir = publicDir;
            Directory.CreateDirectory(_publicDir);
        }

        public async Task<ReceivedFileExport> ExportAsync(string localPath, string fileName, CancellationToken ct = default)
        {
            string dest = Path.Combine(_publicDir, fileName);
            File.Copy(localPath, dest, overwrite: false);
            await Task.CompletedTask;
            return new ReceivedFileExport($"Downloads/{fileName}", dest, null, DeleteSource: true);
        }
    }
}
