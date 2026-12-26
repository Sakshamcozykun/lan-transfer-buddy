using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using LanTransfer.Models;
using LanTransfer.Networking;
using LanTransfer.Protocol;
using LanTransfer.Utils;

namespace LanTransfer.App
{
    /// <summary>
    /// Portable UI-agnostic counterpart of the WPF view model. It owns discovery,
    /// control, the single-operation gate, send / receive orchestration and the
    /// Merkle verification handshake. A platform UI only observes properties and
    /// calls the public command methods.
    /// </summary>
    public sealed class TransferCoordinator : INotifyPropertyChanged, IDisposable
    {
        private const int AckTimeoutMs = 20_000;
        private const long DiskHeadroomBytes = 16L * 1024 * 1024;
        private const int MaxLogEntries = 400;

        // === Services =========================================================
        private DiscoveryService _discovery = new();
        private readonly ControlService _control = new();
        private readonly Action<Action>? _dispatch;
        private readonly string _downloadsDir;
        private readonly IReceivedFileStore? _fileStore;
        private readonly Func<string, long?>? _freeSpaceProvider;
        private readonly Func<bool>? _fastLinkProvider;
        private int _disposed;

        // === Operation state ==================================================
        private int _operationGate;
        private int _activeOpId;
        private CancellationTokenSource? _opCts;

        // Progress throttling / speed sampling (UI thread fields + interlocked timestamp)
        private long _lastProgressTicks;
        private long _speedStamp;
        private long _speedBytes;
        private double _lastSpeed;

        // Send verification handshake. The receiver's TransferComplete is matched
        // against this pending request and compared with our Merkle root.
        private TaskCompletionSource<TransferCompletePayload>? _pendingSendAck;
        private string? _awaitingAckFile;
        private string? _awaitingAckRoot;
        private string? _awaitingAckPeerIp;
        private bool _awaitingAckSuccess;

        // Receive verification handshake. After the roots are exchanged both ends
        // independently compute the same Merkle root; the sender's reply is matched
        // against this pending request before the file is published.
        private TaskCompletionSource<TransferCompletePayload>? _receiveVerdictTcs;
        private string? _awaitingReceiveAckFile;
        private string? _pendingReceivePath;

        // Incoming offer waiting for the user's choice.
        private TaskCompletionSource<FileRequestDecision>? _incomingDecisionTcs;
        private IncomingTransferInfo? _incomingRequest;

        // === Observable properties ============================================

        public string DisplayName { get; private set; }

        private string _localAddressText = string.Empty;
        public string LocalAddressText
        {
            get => _localAddressText;
            private set { if (_localAddressText == value) return; _localAddressText = value; OnPropertyChanged(); }
        }

        public string DownloadsFolder => _downloadsDir;

        public string SettingsFilePath => AppSettings.SettingsFilePath;

        /// <summary>TCP control port this device listens on (for tests / direct connections).</summary>
        public int ControlPort => _control.ListeningPort;

        public string? StartupError { get; private set; }

        public ObservableCollection<User> Users { get; } = new();
        public ObservableCollection<string> LogEntries { get; } = new();

        /// <summary>Newest-first slice of the activity log for mobile list cards.</summary>
        public ObservableCollection<string> RecentLogEntries { get; } = new();

        private User? _selectedUser;
        public User? SelectedUser
        {
            get => _selectedUser;
            set
            {
                if (ReferenceEquals(_selectedUser, value)) return;
                if (_selectedUser != null) _selectedUser.IsSelected = false;
                _selectedUser = value;
                if (_selectedUser != null) _selectedUser.IsSelected = true;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanSend));
            }
        }

        private double _progressPercent;
        public double ProgressPercent
        {
            get => _progressPercent;
            private set { if (Math.Abs(_progressPercent - value) < 0.0001) return; _progressPercent = value; OnPropertyChanged(); }
        }

        private string _progressText = string.Empty;
        public string ProgressText
        {
            get => _progressText;
            private set { if (_progressText == value) return; _progressText = value; OnPropertyChanged(); }
        }

        private string _statusText = "Select a device to send a file";
        public string StatusText
        {
            get => _statusText;
            private set { if (_statusText == value) return; _statusText = value; OnPropertyChanged(); }
        }

        private string _statusKind = "Idle";   // Idle | Working | Success | Error
        public string StatusKind
        {
            get => _statusKind;
            private set { if (_statusKind == value) return; _statusKind = value; OnPropertyChanged(); }
        }

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            private set { if (_isBusy == value) return; _isBusy = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanSend)); OnPropertyChanged(nameof(CanCancel)); }
        }

        public bool CanSend => SelectedUser != null && !IsBusy;
        public bool CanCancel => IsBusy;

        public bool HasPeers => Users.Count > 0;
        public bool HasNoPeers => Users.Count == 0;
        public string PeerCountText => Users.Count == 0 ? "SEARCHING" : $"{Users.Count} NEARBY";

        public string DisplayInitials
        {
            get
            {
                var parts = (DisplayName ?? string.Empty).Split(
                    new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) return "?";
                if (parts.Length == 1)
                    return parts[0].Length >= 2 ? parts[0].Substring(0, 2).ToUpperInvariant() : parts[0].ToUpperInvariant();
                return char.ToUpperInvariant(parts[0][0]).ToString() + char.ToUpperInvariant(parts[1][0]);
            }
        }

        private bool _turboEnabled;
        public string TurboText => _turboEnabled ? "TURBO ON" : "TURBO OFF";
        public bool TurboEnabled
        {
            get => _turboEnabled;
            set
            {
                if (_turboEnabled == value) return;
                _turboEnabled = value;
                AppSettings.SaveTurboMode(value);
                Log(value
                    ? "Turbo mode enabled — 8 to 16 streams, pipeline 4, OS socket buffers. Applies to every incoming transfer."
                    : "Turbo mode set to auto — Turbo engages on fast 5/6 GHz or wired links; 2.4 GHz stays on Standard.");
                OnPropertyChanged();
                OnPropertyChanged(nameof(TurboText));
            }
        }

        public IncomingTransferInfo? IncomingRequest
        {
            get => _incomingRequest;
            private set
            {
                if (ReferenceEquals(_incomingRequest, value)) return;
                _incomingRequest = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasIncomingRequest));
            }
        }

        public bool HasIncomingRequest => _incomingRequest != null;

        private SavedTransfer? _lastSavedFile;
        public SavedTransfer? LastSavedFile
        {
            get => _lastSavedFile;
            private set
            {
                if (ReferenceEquals(_lastSavedFile, value)) return;
                _lastSavedFile = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasLastSavedFile));
                OnPropertyChanged(nameof(LastSavedSummary));
            }
        }

        public bool HasLastSavedFile => _lastSavedFile != null;
        public string LastSavedSummary => _lastSavedFile?.FileName ?? "Nothing yet";

        // === Constructor ======================================================

        /// <param name="displayName">Name advertised to nearby devices.</param>
        /// <param name="downloadsDir">
        /// Persistent working folder for received files (including .ltbpart / .ltbmeta).
        /// On mobile this is app-private storage, not the public Downloads folder.
        /// </param>
        /// <param name="dispatch">Marshals UI updates; null runs inline (tests / console).</param>
        /// <param name="fileStore">Publishes a verified file to user-visible storage.</param>
        /// <param name="freeSpaceProvider">Available bytes for the working folder; null probes DriveInfo.</param>
        /// <param name="fastLinkProvider">
        /// Optional probe that reports whether the current link is fast (5 GHz / 6 GHz / wired).
        /// When Turbo is not forced on, incoming receives use the Turbo preset automatically on
        /// fast links and the lighter Standard preset on slow 2.4 GHz links.
        /// </param>
        public TransferCoordinator(
            string displayName,
            string downloadsDir,
            Action<Action>? dispatch = null,
            IReceivedFileStore? fileStore = null,
            Func<string, long?>? freeSpaceProvider = null,
            Func<bool>? fastLinkProvider = null)
        {
            if (string.IsNullOrWhiteSpace(downloadsDir)) throw new ArgumentException("A downloads directory is required.", nameof(downloadsDir));

            _dispatch = dispatch;
            _downloadsDir = Path.GetFullPath(downloadsDir);
            _fileStore = fileStore;
            _freeSpaceProvider = freeSpaceProvider;
            _fastLinkProvider = fastLinkProvider;
            DisplayName = TransferRules.NormalizeOwnDisplayName(displayName);
            _turboEnabled = AppSettings.LoadTurboMode();

            try { Directory.CreateDirectory(_downloadsDir); } catch { /* surfaced on first receive */ }

            _discovery.PeersChanged += OnPeersChanged;
            _control.OnFileRequestReceived = HandleIncomingRequestAsync;
            _control.OnTransferCompleteReceived += HandleTransferComplete;

            try
            {
                _control.Start();
                _discovery.Start(DisplayName, _control.ListeningPort);
            }
            catch (Exception ex)
            {
                StartupError = ex.Message;
                StatusText = "Networking could not start";
                StatusKind = "Error";
                Log($"[Error] {ex.Message}");
            }

            LocalAddressText = $"{_discovery.LocalIpAddress}:{_control.ListeningPort}";
            if (StartupError == null)
                Log($"Ready as \"{DisplayName}\" — listening on {LocalAddressText}");
        }

        // === Public commands ==================================================

        /// <summary>
        /// Offers a local file to <see cref="SelectedUser"/> and waits for accept,
        /// transfer completion and the receiver's Merkle verdict. The caller should
        /// invoke this on the UI thread.
        /// </summary>
        public async Task SendFileAsync(string filePath)
        {
            var target = SelectedUser;
            if (target == null)
            {
                Log("Select a nearby device first.");
                return;
            }
            if (!TryClaimGate())
            {
                Log("Another transfer is already in progress.");
                return;
            }

            var cts = new CancellationTokenSource();
            BeginOperation(cts);
            int opId = Volatile.Read(ref _activeOpId);
            FileSender? sender = null;
            bool accepted = false;
            string? sendingFileName = null;

            try
            {
                if (string.IsNullOrWhiteSpace(filePath))
                    throw new ArgumentException("No file was selected.", nameof(filePath));

                var fi = new FileInfo(filePath);
                sendingFileName = fi.Name;
                if (!fi.Exists) throw new FileNotFoundException("The selected file no longer exists.", filePath);
                if (fi.Length > ProtocolLimits.MaxFileSizeBytes)
                {
                    StatusText = "File is too large";
                    StatusKind = "Error";
                    Log($"[Warning] \"{fi.Name}\" is larger than the {ChecksumHelper.FormatFileSize(ProtocolLimits.MaxFileSizeBytes)} limit.");
                    return;
                }
                _pendingSendAck = new TaskCompletionSource<TransferCompletePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
                _lastSendSize = fi.Length;
                _awaitingAckFile = null;
                _awaitingAckRoot = null;
                _awaitingAckPeerIp = null;
                _awaitingAckSuccess = false;

                // Bind the data listener BEFORE asking the peer so it is already
                // listening when the receiver accepts and connects. No pre-hash pass:
                // every 1 MiB block is hashed while it streams.
                sender = new FileSender(filePath);
                sender.OnProgress = (done, total) => ReportProgress(opId, done, total);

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

                Log($"Offering \"{fi.Name}\" ({ChecksumHelper.FormatFileSize(fi.Length)}) to {target.Name}…");
                StatusText = $"Waiting for {target.Name} to accept…";
                StatusKind = "Working";
                ProgressPercent = 0;
                ProgressText = "Waiting for the receiver to accept the file…";

                var outcome = await _control.SendFileRequestAsync(
                    target.IpAddress, target.ListeningPort, request, cts.Token);

                if (!outcome.Accepted)
                {
                    string reason = string.IsNullOrWhiteSpace(outcome.RejectReason) ? "no reason given" : outcome.RejectReason;
                    Log($"{target.Name} declined \"{fi.Name}\": {reason}");
                    StatusText = "Declined by the receiver";
                    StatusKind = "Error";
                    ProgressText = reason;
                    return;
                }

                if (outcome.ProtocolVersion < TransferProtocol.Version)
                {
                    Log($"[Error] {target.Name} runs an older LAN Transfer Buddy without the v2 transfer engine.");
                    StatusText = "Receiver needs LAN Transfer Buddy 2.0";
                    StatusKind = "Error";
                    ProgressText = "Update the app on the other device to send with the v2 engine.";
                    return;
                }

                accepted = true;
                _awaitingAckFile = fi.Name;
                _awaitingAckPeerIp = target.IpAddress;

                Log($"{target.Name} accepted. Streaming with pull-scheduled 1 MiB blocks…");
                StatusText = $"Sending \"{fi.Name}\" to {target.Name}…";
                StatusKind = "Working";
                ProgressPercent = 0;
                ProgressText = string.Empty;

                var sendSw = Stopwatch.StartNew();
                await sender.SendAsync(cts.Token);
                sendSw.Stop();
                _awaitingAckRoot = sender.RootHash;

                double sendRate = fi.Length / Math.Max(0.0001, sendSw.Elapsed.TotalSeconds);
                Log($"Finished sending \"{fi.Name}\" — {ChecksumHelper.FormatFileSize(fi.Length)} in {sendSw.Elapsed.TotalSeconds:0.00}s " +
                    $"({ChecksumHelper.FormatFileSize((long)sendRate)}/s) over {sender.StreamsUsed} stream(s).");
                Log(SpeedDiagnostics.Analyze(fi.Length, sendSw.Elapsed, isReceive: false));

                ProgressPercent = 100;
                ProgressText = $"{ChecksumHelper.FormatFileSize(fi.Length)} of {ChecksumHelper.FormatFileSize(fi.Length)}  •  100%";
                StatusText = "Sent — waiting for the receiver's Merkle hash…";
                StatusKind = "Working";

                TransferCompletePayload ack;
                try
                {
                    ack = await _pendingSendAck.Task.WaitAsync(TimeSpan.FromSeconds(AckTimeoutMs / 1000.0), cts.Token);
                }
                catch (TimeoutException)
                {
                    Log($"[Warning] Receiver did not confirm \"{fi.Name}\" within {AckTimeoutMs / 1000} seconds.");
                    StatusText = "Delivery unconfirmed";
                    StatusKind = "Error";
                    ProgressText = "All bytes were sent, but the receiver did not report a verified copy.";
                    return;
                }

                ProcessSendAck(target.IpAddress, ack, cts.Token);
            }
            catch (OperationCanceledException)
            {
                Log(sendingFileName != null ? $"Send of \"{sendingFileName}\" cancelled." : "Send cancelled.");
                StatusText = "Transfer cancelled";
                StatusKind = "Idle";
                ProgressText = "Cancelled.";
            }
            catch (Exception ex)
            {
                Log($"[Error] Sending failed: {ex.Message}");
                StatusText = "Transfer failed";
                StatusKind = "Error";
                ProgressText = ex.Message;
            }
            finally
            {
                sender?.Dispose();
                _pendingSendAck = null;
                _awaitingAckFile = null;
                _awaitingAckRoot = null;
                _awaitingAckPeerIp = null;
                _awaitingAckSuccess = false;
                if (!accepted) ProgressPercent = 0;
                EndOperation();
            }
        }

        /// <summary>Cancels the active send / receive, or declines a pending offer.</summary>
        public void CancelActiveTransfer()
        {
            if (_incomingDecisionTcs != null)
            {
                RespondToIncoming(false);
                return;
            }

            var cts = _opCts;
            if (cts == null) return;
            try
            {
                cts.Cancel();
                Log("Cancelling transfer…");
            }
            catch (ObjectDisposedException) { /* already finished */ }
        }

        /// <summary>Accepts or declines the offer currently shown in the incoming sheet.</summary>
        public void RespondToIncoming(bool accept)
        {
            var tcs = _incomingDecisionTcs;
            if (tcs == null) return;
            IncomingRequest = null;
            if (accept) tcs.TrySetResult(FileRequestDecision.Accept());
            else tcs.TrySetResult(FileRequestDecision.Reject("Declined by the receiver."));
        }

        public void ChangeDisplayName(string? newName)
        {
            string normalized = TransferRules.NormalizeOwnDisplayName(newName);
            if (string.Equals(normalized, DisplayName, StringComparison.Ordinal)) return;
            DisplayName = normalized;
            _discovery.UpdateDisplayName(normalized);
            AppSettings.SaveDisplayName(normalized);
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(DisplayInitials));
            Log($"Display name changed to \"{normalized}\".");
        }

        public void ClearLog()
        {
            RunOnUi(() =>
            {
                LogEntries.Clear();
                RecentLogEntries.Clear();
            });
        }

        /// <summary>
        /// Re-opens UDP discovery after a Wi-Fi / hotspot change. The control socket
        /// stays bound to the same port, so peers that still know our address can
        /// still reach us while discovery re-announces the new local IP.
        /// </summary>
        public void RefreshNetwork()
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            RunOnUi(() =>
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                try
                {
                    _discovery.PeersChanged -= OnPeersChanged;
                    _discovery.Dispose();
                    _discovery = new DiscoveryService();
                    _discovery.PeersChanged += OnPeersChanged;
                    Users.Clear();
                    SelectedUser = null;
                    OnPropertyChanged(nameof(HasPeers));
                    OnPropertyChanged(nameof(HasNoPeers));
                    OnPropertyChanged(nameof(PeerCountText));
                    _discovery.Start(DisplayName, _control.ListeningPort);
                    LocalAddressText = $"{_discovery.LocalIpAddress}:{_control.ListeningPort}";
                    Log($"Network changed — refreshed discovery on {LocalAddressText}.");
                }
                catch (Exception ex)
                {
                    Log($"[Warning] Could not refresh discovery: {ex.Message}");
                }
            });
        }

        // === Peer list ========================================================

        private void OnPeersChanged() => RunOnUi(SyncPeers);

        private void SyncPeers()
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            var peers = _discovery.GetPeers();
            var seen = new HashSet<Guid>();

            foreach (var peer in peers)
            {
                seen.Add(peer.UniqueSessionId);
                var existing = Users.FirstOrDefault(u => u.UniqueSessionId == peer.UniqueSessionId);
                if (existing == null)
                {
                    Users.Add(peer);
                    Log($"Discovered {peer.Name} ({peer.IpAddress})");
                }
                else
                {
                    existing.Name = peer.Name;
                    existing.IpAddress = peer.IpAddress;
                    existing.ListeningPort = peer.ListeningPort;
                    existing.LastSeen = peer.LastSeen;
                }
            }

            for (int i = Users.Count - 1; i >= 0; i--)
            {
                var user = Users[i];
                if (seen.Contains(user.UniqueSessionId)) continue;
                Users.RemoveAt(i);
                Log($"{user.Name} went offline");
                if (ReferenceEquals(SelectedUser, user)) SelectedUser = null;
            }

            OnPropertyChanged(nameof(HasPeers));
            OnPropertyChanged(nameof(HasNoPeers));
            OnPropertyChanged(nameof(PeerCountText));
        }

        // === Operation lifecycle (UI thread only) ==============================

        private bool TryClaimGate() => Interlocked.CompareExchange(ref _operationGate, 1, 0) == 0;

        private void ReleaseGate() => Interlocked.Exchange(ref _operationGate, 0);

        private void BeginOperation(CancellationTokenSource cts)
        {
            Interlocked.Increment(ref _activeOpId);
            _opCts = cts;
            Volatile.Write(ref _lastProgressTicks, 0);
            _speedStamp = 0;
            _speedBytes = 0;
            _lastSpeed = 0;
            _isBusy = true;
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(CanSend));
            OnPropertyChanged(nameof(CanCancel));
            ProgressPercent = 0;
            ProgressText = string.Empty;
        }

        private void EndOperation()
        {
            Interlocked.Exchange(ref _activeOpId, 0);
            var cts = _opCts;
            _opCts = null;
            if (cts != null)
            {
                try { cts.Dispose(); } catch { /* ignore */ }
            }

            _isBusy = false;
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(CanSend));
            OnPropertyChanged(nameof(CanCancel));
            ReleaseGate();
        }

        private void SetStatus(string text, string kind = "Idle")
        {
            if (_dispatch == null)
            {
                StatusText = text;
                StatusKind = kind;
            }
            else
            {
                RunOnUi(() => { StatusText = text; StatusKind = kind; });
            }
        }

        // === Progress reporting (thread-safe) ==================================

        private void ReportProgress(int opId, long done, long total)
        {
            if (opId != Volatile.Read(ref _activeOpId)) return;

            // Throttle to ~20 UI updates per second, but always let the final value through.
            long now = Stopwatch.GetTimestamp();
            long last = Volatile.Read(ref _lastProgressTicks);
            bool isFinal = total == 0 || done >= total;
            double elapsedMs = (now - last) * 1000.0 / Stopwatch.Frequency;
            if (!isFinal && elapsedMs < 50) return;
            if (Interlocked.CompareExchange(ref _lastProgressTicks, now, last) != last) return;

            RunOnUi(() =>
            {
                if (opId != Volatile.Read(ref _activeOpId)) return; // operation ended meanwhile

                double pct = total > 0 ? Math.Clamp((double)done / total * 100.0, 0, 100) : 100;
                ProgressPercent = pct;

                long ts = Stopwatch.GetTimestamp();
                double dt = _speedStamp == 0 ? 0 : (ts - _speedStamp) / (double)Stopwatch.Frequency;
                double speed;
                if (dt >= 0.25)
                {
                    speed = Math.Max(0, (done - _speedBytes) / dt);
                    _speedBytes = done;
                    _speedStamp = ts;
                    _lastSpeed = speed;
                }
                else
                {
                    speed = _lastSpeed;
                }

                string text;
                if (total <= 0)
                {
                    text = string.Empty;
                }
                else
                {
                    text = $"{ChecksumHelper.FormatFileSize(done)} of {ChecksumHelper.FormatFileSize(total)}  •  {pct:0}%";
                    if (speed > 0 && !isFinal)
                    {
                        text += $"  •  {ChecksumHelper.FormatFileSize((long)speed)}/s";
                        double eta = (total - done) / speed;
                        if (eta > 0 && eta < 86_400) text += $"  •  ETA {FormatEta(eta)}";
                    }
                }
                ProgressText = text;
            });
        }

        private static string FormatEta(double seconds)
        {
            if (seconds < 60) return $"{Math.Max(1, (int)Math.Ceiling(seconds))}s";
            if (seconds < 3600) return $"{(int)(seconds / 60)}m {(int)(seconds % 60):00}s";
            return $"{(int)(seconds / 3600)}h {(int)(seconds % 3600 / 60):00}m";
        }

        // === Completion acknowledgement (from receiver or sender) =============

        private void HandleTransferComplete(string senderIp, TransferCompletePayload ack)
        {
            RunOnUi(() =>
            {
                string file = string.IsNullOrWhiteSpace(ack.Filename) ? "the file" : ack.Filename.Trim();

                // A receiver reporting back on the file we are currently sending.
                var sendTcs = _pendingSendAck;
                bool isCurrentSend = sendTcs != null &&
                                     _awaitingAckFile != null &&
                                     string.Equals(_awaitingAckFile, file, StringComparison.OrdinalIgnoreCase) &&
                                     (_awaitingAckPeerIp == null ||
                                      string.Equals(_awaitingAckPeerIp, senderIp, StringComparison.OrdinalIgnoreCase));
                if (isCurrentSend)
                {
                    // May arrive before SendAsync has returned; the send flow compares it
                    // with sender.RootHash as soon as its own root is known.
                    sendTcs!.TrySetResult(ack);
                    return;
                }

                // The sender's verdict on a file we received.
                var verdictTcs = _receiveVerdictTcs;
                if (verdictTcs != null &&
                    _awaitingReceiveAckFile != null &&
                    string.Equals(_awaitingReceiveAckFile, file, StringComparison.OrdinalIgnoreCase))
                {
                    verdictTcs.TrySetResult(ack);
                }
            });
        }

        /// <summary>Compares the receiver's Merkle root with ours, then sends it our verdict. UI thread.</summary>
        private void ProcessSendAck(string receiverIp, TransferCompletePayload ack, CancellationToken ct)
        {
            string file = string.IsNullOrWhiteSpace(ack.Filename) ? "the file" : ack.Filename.Trim();
            string reason = string.IsNullOrWhiteSpace(ack.Reason) ? "unknown reason" : ack.Reason.Trim();

            if (!ack.Success)
            {
                _awaitingAckSuccess = false;
                Log($"[Warning] Receiver reported a problem with \"{file}\": {reason}");
                StatusText = $"Delivery problem: {reason}";
                StatusKind = "Error";
                ProgressText = reason;
                return;
            }

            bool matches = _awaitingAckRoot != null &&
                           string.Equals(ack.Checksum, _awaitingAckRoot, StringComparison.OrdinalIgnoreCase);
            _awaitingAckSuccess = matches;
            if (matches)
            {
                Log($"Receiver's Merkle hash matches \"{file}\" ✓ — verified on both devices");
                StatusText = "Delivered ✓ — Merkle hash verified on both devices";
                StatusKind = "Success";
                ProgressText = $"{ChecksumHelper.FormatFileSize(_lastSendSize)}  •  100%  •  Delivered";
            }
            else
            {
                Log($"[Warning] Merkle hash mismatch for \"{file}\": sender {_awaitingAckRoot}, receiver {ack.Checksum}");
                StatusText = "Delivery problem — Merkle hash mismatch";
                StatusKind = "Error";
            }

            if (ack.ControlPort > 0 && ack.ControlPort <= 65535)
                _ = ReplyVerificationAsync(receiverIp, ack.ControlPort, file, matches, _awaitingAckRoot ?? string.Empty, ct);
        }

        // Size of the file currently being offered, kept for the delivered summary
        // instead of re-stat'ing a picker cache path that may already be gone.
        private long _lastSendSize;

        private async Task ReplyVerificationAsync(string receiverIp, int receiverPort, string file, bool ok, string root, CancellationToken ct)
        {
            try
            {
                using var ackCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                ackCts.CancelAfter(TimeSpan.FromSeconds(8));
                await _control.SendTransferCompleteAsync(receiverIp, receiverPort, new TransferCompletePayload
                {
                    Success = ok,
                    Checksum = root,
                    Filename = file,
                    Reason = ok ? string.Empty : "Merkle hash mismatch",
                    ControlPort = _control.ListeningPort
                }, ackCts.Token);
            }
            catch (Exception ex)
            {
                Log($"[Info] Could not send the verification verdict: {ex.Message}");
            }
        }

        // === Receive File (incoming request handler) ============================

        /// <summary>
        /// Called on a pool thread by <see cref="ControlService"/> for every file request.
        /// Returns the accept / reject decision; the actual download runs in the background.
        /// </summary>
        private async Task<FileRequestDecision> HandleIncomingRequestAsync(string senderIp, FileRequestPayload request)
        {
            if (!TryClaimGate())
                return FileRequestDecision.Reject("This device is busy with another transfer.");

            // ---- Validate the untrusted request before touching the UI ----
            string? invalid = TransferRules.ValidateIncomingRequest(request, out string safeName);
            if (invalid != null)
            {
                Log($"[Warning] Rejected a request from {senderIp}: {invalid}");
                ReleaseGate();
                return FileRequestDecision.Reject(invalid);
            }

            if (!HasEnoughSpace(request.Size + DiskHeadroomBytes))
            {
                Log($"[Warning] Not enough free disk space to receive \"{safeName}\" ({ChecksumHelper.FormatFileSize(request.Size)}).");
                ReleaseGate();
                return FileRequestDecision.Reject("Not enough free disk space on the receiver.");
            }

            string destPath = TransferRules.GetUniqueDestinationPath(_downloadsDir, safeName);
            string senderLabel = TransferRules.SanitizeDisplayName(request.SenderName, senderIp);
            var cts = new CancellationTokenSource();

            string? partialPath = FileReceiver.GetPartialPath(destPath, safeName, request.FileId);
            long partialBytes = 0;
            if (partialPath != null && File.Exists(partialPath))
            {
                try { partialBytes = new FileInfo(partialPath).Length; } catch { /* best effort */ }
            }
            if (partialBytes > 0)
                Log($"Found {ChecksumHelper.FormatFileSize(partialBytes)} of \"{safeName}\" from an earlier attempt — will resume and validate each block.");

            var info = new IncomingTransferInfo(
                senderLabel, safeName, request.Size, ChecksumHelper.FormatFileSize(request.Size),
                destPath, partialBytes, partialBytes > 0);
            var decisionTcs = new TaskCompletionSource<FileRequestDecision>(TaskCreationOptions.RunContinuationsAsynchronously);

            await OnUiAsync(() =>
            {
                _incomingDecisionTcs = decisionTcs;
                BeginOperation(cts);
                StatusText = $"Incoming file from {senderLabel}…";
                StatusKind = "Working";
                ProgressText = partialBytes > 0
                    ? $"Resuming from {ChecksumHelper.FormatFileSize(partialBytes)} — waiting for you to accept…"
                    : "Waiting for you to accept or decline the file…";
                IncomingRequest = info;
            });
            int opId = Volatile.Read(ref _activeOpId);

            // ---- Ask the user (UI sheet); a cancel / decline also completes this ----
            FileRequestDecision decision;
            try
            {
                decision = await decisionTcs.Task.WaitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                decision = FileRequestDecision.Reject("Declined by the receiver.");
            }

            if (!decision.Accepted)
            {
                Log($"Declined \"{safeName}\" from {senderLabel}.");
                await OnUiAsync(() =>
                {
                    _incomingDecisionTcs = null;
                    IncomingRequest = null;
                    EndOperation();
                    StatusText = "Ready";
                    StatusKind = "Idle";
                    ProgressText = string.Empty;
                });
                return decision;
            }

            Log($"Receiving \"{safeName}\" from {senderLabel} ({ChecksumHelper.FormatFileSize(request.Size)})…");
            await OnUiAsync(() =>
            {
                _incomingDecisionTcs = null;
                IncomingRequest = null;
                StatusText = $"Receiving \"{safeName}\"…";
                StatusKind = "Working";
                ProgressPercent = 0;
                ProgressText = partialBytes > 0
                    ? $"Resuming from {ChecksumHelper.FormatFileSize(partialBytes)}…"
                    : string.Empty;
            });

            // Hand the gate over to the background receive task (it calls EndOperation).
            _ = ReceiveInBackgroundAsync(opId, cts, senderIp, request, safeName, destPath, senderLabel);
            return FileRequestDecision.Accept();
        }

        private async Task ReceiveInBackgroundAsync(
            int opId, CancellationTokenSource cts, string senderIp, FileRequestPayload request,
            string safeName, string destPath, string senderLabel)
        {
            var ct = cts.Token;
            bool moved = false;
            bool turboForced = AppSettings.LoadTurboMode();
            bool autoTurbo = false;
            if (!turboForced && _fastLinkProvider != null)
            {
                try { autoTurbo = _fastLinkProvider(); }
                catch { autoTurbo = false; }
            }
            bool turbo = turboForced || autoTurbo;
            var options = new ReceiveOptions
            {
                FileId = request.FileId ?? string.Empty,
                OriginalFileName = safeName,
                AllowResume = true,
                AdaptiveStreams = true,
                EnableMultipath = true
            };
            if (turbo) options.EnableTurbo();
            string? partialPath = FileReceiver.GetPartialPath(destPath, safeName, options.FileId);

            try
            {
                var result = await FileReceiver.ReceiveAsync(
                    senderIp, request.TransferPort, destPath, request.Size,
                    (done, total) => ReportProgress(opId, done, total), ct, options);
                moved = true;
                _pendingReceivePath = destPath;
                _awaitingReceiveAckFile = safeName;
                var verdictTcs = new TaskCompletionSource<TransferCompletePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
                _receiveVerdictTcs = verdictTcs;

                string resumeNote = result.ResumedBlocks > 0
                    ? $", resumed {result.ResumedBlocks}/{result.BlockCount} validated blocks"
                    : string.Empty;
                string turboNote = turbo
                    ? (autoTurbo ? " in Turbo mode (auto: fast link)" : " in Turbo mode")
                    : string.Empty;
                Log($"Received \"{safeName}\" from {senderLabel} — {ChecksumHelper.FormatFileSize(request.Size)} in {result.Elapsed.TotalSeconds:0.00}s " +
                    $"({ChecksumHelper.FormatFileSize((long)result.BytesPerSecond)}/s) over {result.StreamsOpened} stream(s){turboNote}{resumeNote} — Merkle hash computed inline ✓");
                Log(SpeedDiagnostics.Analyze(request.Size, result.Elapsed, isReceive: true));

                await OnUiAsync(() =>
                {
                    ProgressPercent = 100;
                    ProgressText = $"{ChecksumHelper.FormatFileSize(request.Size)}  •  100%  •  Awaiting sender confirmation…";
                    StatusText = "Verifying Merkle hash with sender…";
                    StatusKind = "Working";
                });

                // Tell the sender our independently computed root. The sender compares
                // it with its own root and replies with the verdict before we publish.
                await NotifySenderAsync(senderIp, request.SenderPort, new TransferCompletePayload
                {
                    Success = true,
                    Checksum = result.RootHash,
                    Filename = safeName,
                    ControlPort = _control.ListeningPort
                });

                TransferCompletePayload verdict;
                try
                {
                    verdict = await verdictTcs.Task.WaitAsync(TimeSpan.FromSeconds(AckTimeoutMs / 1000.0), ct);
                }
                catch (TimeoutException)
                {
                    _awaitingReceiveAckFile = null;
                    DiscardReceived(destPath, partialPath);
                    Log($"[Warning] Sender did not confirm \"{safeName}\" in time — discarded.");
                    await OnUiAsync(() =>
                    {
                        ProgressText = "Sender did not confirm verification — file discarded.";
                        StatusText = "Verification timed out — file discarded";
                        StatusKind = "Error";
                    });
                    return;
                }

                _awaitingReceiveAckFile = null;
                bool matches = verdict.Success &&
                               string.Equals(verdict.Checksum, result.RootHash, StringComparison.OrdinalIgnoreCase);
                if (!matches)
                {
                    string reason = string.IsNullOrWhiteSpace(verdict.Reason) ? "Merkle hash mismatch" : verdict.Reason.Trim();
                    DiscardReceived(destPath, partialPath);
                    Log($"[Warning] Sender rejected \"{safeName}\": {reason} — file discarded.");
                    await OnUiAsync(() =>
                    {
                        ProgressText = "Integrity check failed — file discarded.";
                        StatusText = "Integrity check failed — file discarded";
                        StatusKind = "Error";
                    });
                    return;
                }

                Log($"Sender confirmed \"{safeName}\" ✓ — Merkle hash verified on both devices.");
                await OnUiAsync(() =>
                {
                    StatusText = "Verified — saving file…";
                    StatusKind = "Working";
                    ProgressText = "Integrity verified on both devices — saving…";
                });

                // Publish the verified file. This is deliberately not cancellable: the
                // sender has already confirmed the transfer, so leaving early could lose it.
                SavedTransfer saved;
                try
                {
                    if (_fileStore != null)
                    {
                        ReceivedFileExport export = await _fileStore.ExportAsync(destPath, safeName, CancellationToken.None);
                        saved = new SavedTransfer(safeName, export.DisplayPath, export.LocalPath, export.PlatformUri, request.Size);
                        if (export.DeleteSource) TransferRules.TryDeleteFile(destPath);
                    }
                    else
                    {
                        saved = new SavedTransfer(safeName, destPath, destPath, null, request.Size);
                    }
                }
                catch (Exception ex)
                {
                    Log($"[Warning] Could not copy \"{safeName}\" to Downloads: {ex.Message}. The verified file is kept at {destPath}.");
                    saved = new SavedTransfer(safeName, destPath, destPath, null, request.Size);
                    await OnUiAsync(() =>
                    {
                        LastSavedFile = saved;
                        ProgressText = $"{ChecksumHelper.FormatFileSize(request.Size)}  •  100%  •  Kept in app storage";
                        StatusText = "Received ✓ — verified, but could not copy to Downloads";
                        StatusKind = "Success";
                    });
                    return;
                }

                _pendingReceivePath = null;
                Log($"Saved \"{safeName}\" to {saved.DisplayPath}.");

                await OnUiAsync(() =>
                {
                    LastSavedFile = saved;
                    ProgressPercent = 100;
                    ProgressText = $"{ChecksumHelper.FormatFileSize(request.Size)}  •  100%  •  {saved.DisplayPath}";
                    StatusText = "Received ✓ — verified on both devices";
                    StatusKind = "Success";
                });
            }
            catch (OperationCanceledException)
            {
                _awaitingReceiveAckFile = null;
                _receiveVerdictTcs = null;
                if (moved) TransferRules.TryDeleteFile(destPath);
                Log($"Receive of \"{safeName}\" cancelled.");
                await OnUiAsync(() =>
                {
                    ProgressText = "Transfer cancelled — no file was saved.";
                    StatusText = "Transfer cancelled";
                    StatusKind = "Idle";
                });
                await NotifySenderAsync(senderIp, request.SenderPort, new TransferCompletePayload
                {
                    Success = false,
                    Filename = safeName,
                    Reason = "Cancelled by the receiver",
                    ControlPort = _control.ListeningPort
                });
            }
            catch (Exception ex)
            {
                _awaitingReceiveAckFile = null;
                _receiveVerdictTcs = null;
                if (moved) TransferRules.TryDeleteFile(destPath);
                bool keptPartial = partialPath != null && File.Exists(partialPath);
                Log($"[Error] Receiving \"{safeName}\" failed: {ex.Message}" +
                    (keptPartial ? " — partial data kept for resume; send the same file again to continue." : string.Empty));
                await OnUiAsync(() =>
                {
                    ProgressText = keptPartial
                        ? "Transfer interrupted — partial data kept. Send the same file again to resume."
                        : "No file was saved.";
                    StatusText = "Transfer failed";
                    StatusKind = "Error";
                });
                await NotifySenderAsync(senderIp, request.SenderPort, new TransferCompletePayload
                {
                    Success = false,
                    Filename = safeName,
                    Reason = "Transfer failed on the receiver",
                    ControlPort = _control.ListeningPort
                });
            }
            finally
            {
                _pendingReceivePath = null;
                _receiveVerdictTcs = null;
                await OnUiAsync(EndOperation);
            }
        }

        private static void DiscardReceived(string destPath, string? partialPath)
        {
            TransferRules.TryDeleteFile(destPath);
            if (string.IsNullOrEmpty(partialPath)) return;
            string? meta = Path.ChangeExtension(partialPath, ".ltbmeta");
            TransferRules.TryDeleteFile(partialPath!);
            if (!string.IsNullOrEmpty(meta)) TransferRules.TryDeleteFile(meta);
        }

        private async Task NotifySenderAsync(string senderIp, int senderPort, TransferCompletePayload payload)
        {
            if (senderPort <= 0 || senderPort > 65535) return;
            try
            {
                using var ackCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                await _control.SendTransferCompleteAsync(senderIp, senderPort, payload, ackCts.Token);
            }
            catch (Exception ex)
            {
                Log($"[Info] Could not notify the sender: {ex.Message}");
            }
        }

        private bool HasEnoughSpace(long requiredBytes)
        {
            long? free = null;
            try
            {
                if (_freeSpaceProvider != null)
                {
                    free = _freeSpaceProvider(_downloadsDir);
                }
                else
                {
                    string? root = Path.GetPathRoot(_downloadsDir);
                    if (!string.IsNullOrEmpty(root))
                        free = new DriveInfo(root).AvailableFreeSpace;
                }
            }
            catch
            {
                // Free-space probing is unavailable on some platforms; the transfer
                // itself will surface any real I/O failure.
            }
            return !free.HasValue || free.Value >= requiredBytes;
        }

        // === UI thread helpers =================================================

        private void RunOnUi(Action action)
        {
            if (_dispatch == null)
            {
                action();
                return;
            }
            try { _dispatch(action); }
            catch { /* app is tearing down */ }
        }

        private Task OnUiAsync(Action action)
        {
            if (_dispatch == null)
            {
                action();
                return Task.CompletedTask;
            }
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                _dispatch(() =>
                {
                    try { action(); tcs.TrySetResult(); }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                });
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            return tcs.Task;
        }

        private void Log(string message)
        {
            string line = $"{DateTime.Now:HH:mm:ss}  {message}";
            RunOnUi(() =>
            {
                LogEntries.Add(line);
                while (LogEntries.Count > MaxLogEntries) LogEntries.RemoveAt(0);
                RecentLogEntries.Insert(0, line);
                while (RecentLogEntries.Count > 30) RecentLogEntries.RemoveAt(RecentLogEntries.Count - 1);
            });
        }

        // === INotifyPropertyChanged / shutdown =================================

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { _opCts?.Cancel(); } catch (ObjectDisposedException) { }
            _incomingDecisionTcs?.TrySetCanceled();
            _pendingSendAck?.TrySetCanceled();
            _receiveVerdictTcs?.TrySetCanceled();
            _discovery.PeersChanged -= OnPeersChanged;
            _discovery.Dispose();
            _control.OnFileRequestReceived = null;
            _control.OnTransferCompleteReceived -= HandleTransferComplete;
            _control.Dispose();
        }
    }
}
