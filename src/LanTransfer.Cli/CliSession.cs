using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LanTransfer.Models;
using LanTransfer.Networking;
using LanTransfer.Protocol;
using LanTransfer.Utils;

namespace LanTransfer.Cli;

internal enum AcceptMode
{
    /// <summary>Ask on the interactive prompt (accept / decline).</summary>
    Prompt,
    /// <summary>Accept every incoming file automatically (--yes).</summary>
    AutoAccept,
    /// <summary>Reject incoming offers (used while sending or listing peers).</summary>
    AutoDecline
}

internal sealed class IncomingOffer
{
    public required string SenderIp { get; init; }
    public required string SenderLabel { get; init; }
    public required string SafeName { get; init; }
    public required long FileSize { get; init; }
    public required string DestPath { get; init; }
    public required string? PartialPath { get; init; }
    public required long PartialBytes { get; init; }
    public required TaskCompletionSource<FileRequestDecision> Decision { get; init; }
}

/// <summary>
/// CLI counterpart of MainViewModel: owns discovery/control services, guarantees one active
/// transfer at a time, handles accept/decline, resume, Turbo mode, Merkle verification and
/// the sender/receiver verdict handshake. No WPF types are referenced.
/// </summary>
internal sealed class CliSession : IDisposable
{
    private sealed class PendingSendReport
    {
        public required string FileName { get; init; }
        public required TaskCompletionSource<TransferCompletePayload> Tcs { get; init; }
    }

    private sealed class PendingReceiveVerdict
    {
        public required string FileName { get; init; }
        public required TaskCompletionSource<TransferCompletePayload> Tcs { get; init; }
    }

    private readonly DiscoveryService _discovery = new();
    private readonly ControlService _control = new();
    private readonly ConsoleUi _ui;
    private readonly string _downloadsDir;
    private readonly AcceptMode _acceptMode;

    private readonly object _stateLock = new();
    private int _gate;
    private int _activeOpId;
    private CancellationTokenSource? _opCts;
    private string? _activeDescription;
    private Stopwatch? _progressSw;
    private long _lastProgressTicks;

    private PendingSendReport? _awaitingSendReport;
    private PendingReceiveVerdict? _awaitingReceiveVerdict;

    private readonly object _offerLock = new();
    private IncomingOffer? _pendingOffer;

    private readonly object _peersLogLock = new();
    private readonly Dictionary<Guid, string> _knownPeers = new();

    private int _turboOverride; // -1 = use saved setting, 0 = off, 1 = on
    private int _disposed;

    public string DisplayName { get; private set; }
    public string LocalAddressText { get; }
    public int ListeningPort => _control.ListeningPort;
    public string DownloadsFolder => _downloadsDir;
    public ConsoleUi Ui => _ui;
    public AcceptMode AcceptMode => _acceptMode;
    public bool IsBusy => Volatile.Read(ref _gate) != 0;

    public string? ActiveDescription
    {
        get { lock (_stateLock) return _activeDescription; }
    }

    /// <summary>True when Turbo is active for the next/current incoming transfer.</summary>
    public bool EffectiveTurbo
    {
        get
        {
            int o = Volatile.Read(ref _turboOverride);
            return o >= 0 ? o == 1 : AppSettings.LoadTurboMode();
        }
    }

    public bool TurboOverridden => Volatile.Read(ref _turboOverride) >= 0;

    public IncomingOffer? PendingOffer
    {
        get
        {
            lock (_offerLock)
            {
                return _pendingOffer != null && !_pendingOffer.Decision.Task.IsCompleted ? _pendingOffer : null;
            }
        }
    }

    public CliSession(
        string displayName,
        string downloadsDir,
        bool? turboOverride,
        int controlPort,
        AcceptMode acceptMode,
        ConsoleUi ui,
        bool startDiscovery = true)
    {
        DisplayName = displayName;
        _downloadsDir = downloadsDir;
        _acceptMode = acceptMode;
        _ui = ui;
        _turboOverride = turboOverride.HasValue ? (turboOverride.Value ? 1 : 0) : -1;

        _control.OnFileRequestReceived = HandleIncomingRequestAsync;
        _control.OnTransferCompleteReceived += OnTransferCompleteReceived;
        _control.Start(controlPort);

        if (startDiscovery)
        {
            _discovery.PeersChanged += OnPeersChanged;
            _discovery.Start(displayName, _control.ListeningPort);
        }
        LocalAddressText = $"{_discovery.LocalIpAddress}:{_control.ListeningPort}";
    }

    // === Discovery ========================================================

    public List<User> GetPeers() => _discovery.GetPeers();

    private void OnPeersChanged()
    {
        try
        {
            var peers = _discovery.GetPeers();
            lock (_peersLogLock)
            {
                var seen = new HashSet<Guid>();
                foreach (var peer in peers)
                {
                    seen.Add(peer.UniqueSessionId);
                    if (!_knownPeers.ContainsKey(peer.UniqueSessionId))
                    {
                        _knownPeers[peer.UniqueSessionId] = peer.Name;
                        _ui.Info($"Discovered {peer.Name} ({peer.IpAddress}:{peer.ListeningPort})");
                    }
                }

                foreach (var id in _knownPeers.Keys.Where(k => !seen.Contains(k)).ToList())
                {
                    _ui.Info($"{_knownPeers[id]} went offline");
                    _knownPeers.Remove(id);
                }
            }
        }
        catch (Exception ex)
        {
            _ui.Warn($"[Discovery] {ex.Message}");
        }
    }

    // === Settings / identity =============================================

    public void UpdateDisplayName(string newName)
    {
        string clean = TransferRules.NormalizeOwnDisplayName(newName);
        if (string.Equals(clean, DisplayName, StringComparison.Ordinal)) return;
        DisplayName = clean;
        _discovery.UpdateDisplayName(clean);
        AppSettings.SaveDisplayName(clean);
        _ui.Info($"Display name changed to \"{clean}\".");
    }

    /// <summary>Persists Turbo mode and clears any one-run override.</summary>
    public void SetPersistedTurbo(bool enabled)
    {
        AppSettings.SaveTurboMode(enabled);
        Volatile.Write(ref _turboOverride, -1);
    }

    // === Operation lifecycle =============================================

    private bool TryClaimGate() => Interlocked.CompareExchange(ref _gate, 1, 0) == 0;

    private void ReleaseGate() => Interlocked.Exchange(ref _gate, 0);

    private int BeginOperation(CancellationTokenSource cts, string description)
    {
        int opId;
        lock (_stateLock)
        {
            _opCts = cts;
            _activeDescription = description;
            opId = ++_activeOpId;
            _progressSw = Stopwatch.StartNew();
        }
        Interlocked.Exchange(ref _lastProgressTicks, 0);
        return opId;
    }

    /// <summary>Marks the end of an operation and releases the gate. Safe to call once per BeginOperation.</summary>
    private void EndOperation()
    {
        lock (_stateLock)
        {
            _activeOpId++;
            _activeDescription = null;
            var cts = _opCts;
            _opCts = null;
            if (cts != null)
            {
                try { cts.Dispose(); } catch { /* ignore */ }
            }
        }
        _ui.ClearProgress();
        ReleaseGate();
    }

    public bool CancelActive()
    {
        CancellationTokenSource? cts;
        lock (_stateLock)
        {
            cts = _opCts;
            if (cts != null) _activeOpId++;
        }
        if (cts == null) return false;
        try
        {
            cts.Cancel();
            _ui.Warn("Cancelling the active transfer...");
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    public void AnswerOffer(IncomingOffer offer, bool accept)
    {
        offer.Decision.TrySetResult(accept
            ? FileRequestDecision.Accept()
            : FileRequestDecision.Reject("Declined by the receiver."));
    }

    // === Progress ========================================================

    private void ReportProgress(int opId, string label, long done, long total)
    {
        if (opId != Volatile.Read(ref _activeOpId)) return;

        long now = Stopwatch.GetTimestamp();
        long last = Volatile.Read(ref _lastProgressTicks);
        bool isFinal = total == 0 || done >= total;
        double elapsedMs = (now - last) * 1000.0 / Stopwatch.Frequency;
        double minMs = _ui.IsTty ? 100 : 2000;
        if (!isFinal && elapsedMs < minMs) return;
        if (Interlocked.CompareExchange(ref _lastProgressTicks, now, last) != last) return;

        Stopwatch? sw;
        lock (_stateLock) sw = _progressSw;
        double seconds = sw != null ? Math.Max(0.001, sw.Elapsed.TotalSeconds) : 0.001;
        double speed = done > 0 ? done / seconds : 0;
        _ui.Progress(label, done, total, speed);
    }

    // === Sending =========================================================

    /// <summary>Claims the operation gate, offers the file and serves it until every block is sent.</summary>
    public async Task<bool> SendFileAsync(FileInfo fi, User target, CancellationToken ct = default)
    {
        if (!TryClaimGate())
        {
            _ui.Warn("This device is busy with another transfer.");
            return false;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        int opId = BeginOperation(cts, $"Sending \"{fi.Name}\" to {target.Name}");
        FileSender? sender = null;
        TaskCompletionSource<TransferCompletePayload>? reportTcs = null;

        try
        {
            if (!fi.Exists) throw new FileNotFoundException("The file to send was not found.", fi.FullName);
            if (fi.Length > ProtocolLimits.MaxFileSizeBytes)
            {
                _ui.Warn($"\"{fi.Name}\" is larger than the {ChecksumHelper.FormatFileSize(ProtocolLimits.MaxFileSizeBytes)} limit.");
                return false;
            }

            sender = new FileSender(fi.FullName);
            sender.OnProgress = (done, total) => ReportProgress(opId, $"Sending \"{fi.Name}\"", done, total);

            reportTcs = new TaskCompletionSource<TransferCompletePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_stateLock)
            {
                _awaitingSendReport = new PendingSendReport { FileName = fi.Name, Tcs = reportTcs };
            }

            var request = new FileRequestPayload
            {
                Filename = fi.Name,
                Size = fi.Length,
                Checksum = string.Empty,
                ProtocolVersion = TransferProtocol.Version,
                FileId = sender.FileId,
                TransferPort = sender.Port,
                SenderName = DisplayName,
                SenderPort = _control.ListeningPort
            };

            _ui.Info($"Offering \"{fi.Name}\" ({ChecksumHelper.FormatFileSize(fi.Length)}) to {target.Name} ({target.IpAddress}:{target.ListeningPort})...");
            var outcome = await _control.SendFileRequestAsync(
                target.IpAddress, target.ListeningPort, request, cts.Token).ConfigureAwait(false);

            if (!outcome.Accepted)
            {
                string reason = string.IsNullOrWhiteSpace(outcome.RejectReason) ? "no reason given" : outcome.RejectReason;
                _ui.Warn($"{target.Name} declined \"{fi.Name}\": {reason}");
                return false;
            }

            if (outcome.ProtocolVersion < TransferProtocol.Version)
            {
                _ui.Error($"{target.Name} runs an older LAN Transfer Buddy without the v2 transfer engine. Ask them to update to 2.0 or newer.");
                return false;
            }

            _ui.Info($"{target.Name} accepted. Streaming with pull-scheduled 1 MiB blocks...");
            var sendSw = Stopwatch.StartNew();
            await sender.SendAsync(cts.Token).ConfigureAwait(false);
            sendSw.Stop();
            _ui.ClearProgress();

            string? root = sender.RootHash;
            double sendRate = fi.Length / Math.Max(0.0001, sendSw.Elapsed.TotalSeconds);
            _ui.Success($"Finished sending \"{fi.Name}\" - {ChecksumHelper.FormatFileSize(fi.Length)} in {sendSw.Elapsed.TotalSeconds:0.00}s " +
                        $"({ChecksumHelper.FormatFileSize((long)sendRate)}/s) over {sender.StreamsUsed} stream(s).");
            _ui.Info(SpeedDiagnostics.Analyze(fi.Length, sendSw.Elapsed, isReceive: false));

            // The receiver computes its Merkle root while streaming and reports it over the control channel.
            TransferCompletePayload? report = null;
            try
            {
                report = await reportTcs.Task.WaitAsync(TimeSpan.FromSeconds(20), cts.Token).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // handled below
            }

            if (report == null)
            {
                _ui.Warn("The receiver did not send its Merkle report within 20s - delivery unconfirmed.");
                return true;
            }

            string file = string.IsNullOrWhiteSpace(report.Filename) ? fi.Name : report.Filename.Trim();
            if (!report.Success)
            {
                string reason = string.IsNullOrWhiteSpace(report.Reason) ? "unknown reason" : report.Reason.Trim();
                _ui.Warn($"Receiver reported a problem with \"{file}\": {reason}");
                return false;
            }

            bool matches = root != null && string.Equals(report.Checksum, root, StringComparison.OrdinalIgnoreCase);
            if (matches)
            {
                _ui.Success($"Receiver's Merkle hash matches \"{file}\" - verified on both ends.");
            }
            else
            {
                _ui.Warn($"Merkle hash mismatch for \"{file}\": sender {root}, receiver {report.Checksum}");
            }

            if (report.ControlPort > 0 && report.ControlPort <= 65535)
            {
                await ReplyVerificationAsync(target.IpAddress, report.ControlPort, file, matches, root ?? string.Empty)
                    .ConfigureAwait(false);
            }
            return matches;
        }
        catch (OperationCanceledException)
        {
            _ui.Warn($"Send of \"{fi.Name}\" cancelled.");
            return false;
        }
        catch (Exception ex)
        {
            _ui.Error($"Sending failed: {ex.Message}");
            return false;
        }
        finally
        {
            _ui.ClearProgress();
            lock (_stateLock)
            {
                if (_awaitingSendReport != null && ReferenceEquals(_awaitingSendReport.Tcs, reportTcs))
                    _awaitingSendReport = null;
            }
            sender?.Dispose();
            EndOperation();
        }
    }

    private async Task ReplyVerificationAsync(string receiverIp, int receiverPort, string file, bool ok, string root)
    {
        try
        {
            using var ackCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await _control.SendTransferCompleteAsync(receiverIp, receiverPort, new TransferCompletePayload
            {
                Success = ok,
                Checksum = root,
                Filename = file,
                Reason = ok ? string.Empty : "Merkle hash mismatch",
                ControlPort = _control.ListeningPort
            }, ackCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _ui.Warn($"Could not send the verification verdict: {ex.Message}");
        }
    }

    // === Receiving =======================================================

    private async Task<FileRequestDecision> HandleIncomingRequestAsync(string senderIp, FileRequestPayload request)
    {
        if (_acceptMode == AcceptMode.AutoDecline)
        {
            return FileRequestDecision.Reject("This device is not accepting files right now.");
        }

        if (!TryClaimGate())
        {
            return FileRequestDecision.Reject("This device is busy with another transfer.");
        }

        string? invalid = TransferRules.ValidateIncomingRequest(request, out string safeName);
        if (invalid != null)
        {
            _ui.Warn($"Rejected a request from {senderIp}: {invalid}");
            ReleaseGate();
            return FileRequestDecision.Reject(invalid);
        }

        try
        {
            Directory.CreateDirectory(_downloadsDir);
        }
        catch (Exception ex)
        {
            ReleaseGate();
            _ui.Error($"Could not create the save folder {_downloadsDir}: {ex.Message}");
            return FileRequestDecision.Reject("The receiver could not create its save folder.");
        }

        string destPath = TransferRules.GetUniqueDestinationPath(_downloadsDir, safeName);
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(_downloadsDir))!);
            if (drive.AvailableFreeSpace < request.Size + 16L * 1024 * 1024)
            {
                _ui.Warn($"Not enough free disk space to receive \"{safeName}\" ({ChecksumHelper.FormatFileSize(request.Size)}).");
                ReleaseGate();
                return FileRequestDecision.Reject("Not enough free disk space on the receiver.");
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Drive info unavailable - the transfer itself will surface real I/O errors.
        }

        string senderLabel = TransferRules.SanitizeDisplayName(request.SenderName, senderIp);
        var cts = new CancellationTokenSource();
        BeginOperation(cts, $"Incoming \"{safeName}\" from {senderLabel}");

        string? partialPath = FileReceiver.GetPartialPath(destPath, safeName, request.FileId ?? string.Empty);
        long partialBytes = 0;
        if (partialPath != null && File.Exists(partialPath))
        {
            try { partialBytes = new FileInfo(partialPath).Length; } catch { /* best effort */ }
        }
        if (partialBytes > 0)
        {
            _ui.Info($"Found {ChecksumHelper.FormatFileSize(partialBytes)} of \"{safeName}\" from an earlier attempt - will resume and validate each block.");
        }

        bool accepted;
        if (_acceptMode == AcceptMode.AutoAccept)
        {
            _ui.Info($"Auto-accepted \"{safeName}\" from {senderLabel} ({ChecksumHelper.FormatFileSize(request.Size)}).");
            accepted = true;
        }
        else
        {
            var offer = new IncomingOffer
            {
                SenderIp = senderIp,
                SenderLabel = senderLabel,
                SafeName = safeName,
                FileSize = request.Size,
                DestPath = destPath,
                PartialPath = partialPath,
                PartialBytes = partialBytes,
                Decision = new TaskCompletionSource<FileRequestDecision>(TaskCreationOptions.RunContinuationsAsynchronously)
            };
            lock (_offerLock)
            {
                _pendingOffer = offer;
            }

            using var cancelReg = cts.Token.Register(() =>
                offer.Decision.TrySetResult(FileRequestDecision.Reject("Cancelled by the receiver.")));

            FileRequestDecision decision = await offer.Decision.Task.ConfigureAwait(false);
            lock (_offerLock)
            {
                if (ReferenceEquals(_pendingOffer, offer)) _pendingOffer = null;
            }
            accepted = decision.Accepted;
        }

        if (!accepted)
        {
            _ui.Info($"Declined \"{safeName}\" from {senderLabel}.");
            EndOperation();
            return FileRequestDecision.Reject("Declined by the receiver.");
        }

        _ui.Info($"Receiving \"{safeName}\" from {senderLabel} ({ChecksumHelper.FormatFileSize(request.Size)})...");
        _ = ReceiveInBackgroundAsync(cts, senderIp, request, safeName, destPath, senderLabel, partialPath);
        return FileRequestDecision.Accept();
    }

    private async Task ReceiveInBackgroundAsync(
        CancellationTokenSource cts,
        string senderIp,
        FileRequestPayload request,
        string safeName,
        string destPath,
        string senderLabel,
        string? partialPath)
    {
        var ct = cts.Token;
        bool moved = false;
        bool turbo = EffectiveTurbo;
        var options = new ReceiveOptions
        {
            FileId = request.FileId ?? string.Empty,
            OriginalFileName = safeName,
            AllowResume = true,
            AdaptiveStreams = true,
            EnableMultipath = true
        };
        if (turbo) options.EnableTurbo();

        int opId;
        lock (_stateLock) opId = _activeOpId;

        var verdictTcs = new TaskCompletionSource<TransferCompletePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_stateLock)
        {
            _awaitingReceiveVerdict = new PendingReceiveVerdict { FileName = safeName, Tcs = verdictTcs };
        }

        try
        {
            var result = await FileReceiver.ReceiveAsync(
                senderIp, request.TransferPort, destPath, request.Size,
                (done, total) => ReportProgress(opId, $"Receiving \"{safeName}\"", done, total),
                ct, options).ConfigureAwait(false);
            moved = true;
            _ui.ClearProgress();

            string resumeNote = result.ResumedBlocks > 0
                ? $", resumed {result.ResumedBlocks}/{result.BlockCount} validated blocks"
                : string.Empty;
            _ui.Success($"Received \"{safeName}\" from {senderLabel} - {ChecksumHelper.FormatFileSize(request.Size)} in {result.Elapsed.TotalSeconds:0.00}s " +
                        $"({ChecksumHelper.FormatFileSize((long)result.BytesPerSecond)}/s) over {result.StreamsOpened} stream(s)" +
                        $"{(turbo ? " in Turbo mode" : string.Empty)}{resumeNote} - Merkle hash computed inline.");
            _ui.Info(SpeedDiagnostics.Analyze(request.Size, result.Elapsed, isReceive: true));

            // Report our Merkle root to the sender; it compares and replies with its verdict.
            await NotifySenderAsync(senderIp, request.SenderPort, new TransferCompletePayload
            {
                Success = true,
                Checksum = result.RootHash,
                Filename = safeName,
                ControlPort = _control.ListeningPort
            }).ConfigureAwait(false);

            TransferCompletePayload? verdict = null;
            try
            {
                verdict = await verdictTcs.Task.WaitAsync(TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // handled below
            }

            if (verdict == null)
            {
                _ui.Warn($"Sender did not confirm \"{safeName}\" within 20s - the file was kept (Merkle root {ShortRoot(result.RootHash)}).");
            }
            else if (verdict.Success)
            {
                _ui.Success($"Sender confirmed \"{safeName}\" - Merkle hash verified on both devices.");
            }
            else
            {
                string reason = string.IsNullOrWhiteSpace(verdict.Reason) ? "Merkle hash mismatch" : verdict.Reason.Trim();
                _ui.Error($"Sender rejected the integrity of \"{safeName}\": {reason} - the file was discarded.");
                TransferRules.TryDeleteFile(destPath);
            }
        }
        catch (OperationCanceledException)
        {
            _ui.ClearProgress();
            if (moved) TransferRules.TryDeleteFile(destPath);
            _ui.Warn($"Receive of \"{safeName}\" cancelled.");
            await NotifySenderAsync(senderIp, request.SenderPort, new TransferCompletePayload
            {
                Success = false,
                Filename = safeName,
                Reason = "Cancelled by the receiver",
                ControlPort = _control.ListeningPort
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _ui.ClearProgress();
            if (moved) TransferRules.TryDeleteFile(destPath);
            bool keptPartial = partialPath != null && File.Exists(partialPath);
            _ui.Error($"Receiving \"{safeName}\" failed: {ex.Message}" +
                      (keptPartial ? " - partial data kept; send the same file again to resume." : string.Empty));
            await NotifySenderAsync(senderIp, request.SenderPort, new TransferCompletePayload
            {
                Success = false,
                Filename = safeName,
                Reason = "Transfer failed on the receiver",
                ControlPort = _control.ListeningPort
            }).ConfigureAwait(false);
        }
        finally
        {
            lock (_stateLock)
            {
                if (_awaitingReceiveVerdict != null && ReferenceEquals(_awaitingReceiveVerdict.Tcs, verdictTcs))
                    _awaitingReceiveVerdict = null;
            }
            EndOperation();
        }
    }

    private async Task NotifySenderAsync(string senderIp, int senderPort, TransferCompletePayload payload)
    {
        if (senderPort <= 0 || senderPort > 65535) return;
        try
        {
            using var ackCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await _control.SendTransferCompleteAsync(senderIp, senderPort, payload, ackCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _ui.Warn($"Could not notify the sender: {ex.Message}");
        }
    }

    private static string ShortRoot(string? root)
    {
        if (string.IsNullOrEmpty(root)) return "?";
        return root.Length > 12 ? root.Substring(0, 12) + "..." : root;
    }

    // === Completion reports / verdicts ===================================

    private void OnTransferCompleteReceived(string senderIp, TransferCompletePayload ack)
    {
        string file = string.IsNullOrWhiteSpace(ack.Filename) ? "the file" : ack.Filename.Trim();
        lock (_stateLock)
        {
            if (_awaitingSendReport != null &&
                string.Equals(_awaitingSendReport.FileName, file, StringComparison.OrdinalIgnoreCase))
            {
                _awaitingSendReport.Tcs.TrySetResult(ack);
                return;
            }

            if (_awaitingReceiveVerdict != null &&
                string.Equals(_awaitingReceiveVerdict.FileName, file, StringComparison.OrdinalIgnoreCase))
            {
                _awaitingReceiveVerdict.Tcs.TrySetResult(ack);
            }
        }
    }

    // === Shutdown ========================================================

    public void Shutdown()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        lock (_offerLock)
        {
            var offer = _pendingOffer;
            _pendingOffer = null;
            offer?.Decision.TrySetResult(FileRequestDecision.Reject("The receiver is shutting down."));
        }

        CancelActive();
        try { _discovery.PeersChanged -= OnPeersChanged; } catch { /* ignore */ }
        try { _discovery.Dispose(); } catch { /* ignore */ }
        try { _control.Dispose(); } catch { /* ignore */ }
    }

    public void Dispose() => Shutdown();
}
