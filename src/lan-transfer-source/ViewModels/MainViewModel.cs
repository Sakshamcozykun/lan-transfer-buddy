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
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using LanTransfer.Models;
using LanTransfer.Networking;
using LanTransfer.Protocol;
using LanTransfer.Utils;
using LanTransfer.Views;
using Microsoft.Win32;

namespace LanTransfer.ViewModels
{
    /// <summary>
    /// Main view model implementing MVVM for the transfer application.
    /// Orchestrates Discovery, Control and Transfer services and guarantees that
    /// exactly one transfer is active at a time (send or receive).
    /// </summary>
    public class MainViewModel : INotifyPropertyChanged
    {
        // === Services =========================================================
        private readonly DiscoveryService _discovery = new();
        private readonly ControlService _control = new();
        private readonly Dispatcher _dispatcher;
        private readonly string _downloadsDir;

        // === Operation state ==================================================
        // _operationGate is a cross-thread lock (0 = free, 1 = busy). The incoming
        // request handler claims it on a pool thread; sending claims it on the UI thread.
        private int _operationGate;
        private int _activeOpId;              // 0 = no active operation
        private CancellationTokenSource? _opCts;

        // Progress throttling / speed sampling (UI-thread fields + interlocked timestamp)
        private long _lastProgressTicks;

        // Verification handshake for the file we last sent
        private string? _awaitingAckFile;
        private string? _awaitingAckRoot;
        private string? _awaitingAckPeerIp;
        private TransferCompletePayload? _pendingAckPayload;
        private string? _awaitingReceiveAckFile;
        private string? _pendingReceivePath;
        private bool _ackReceivedForCurrentSend;
        private bool _awaitingAckSuccess;

        // === Observable properties ============================================

        public string DisplayName { get; private set; }

        public string LocalAddressText { get; }

        public string DownloadsFolder => _downloadsDir;

        public ObservableCollection<User> Users { get; } = new();
        public ObservableCollection<string> LogEntries { get; } = new();

        private User? _selectedUser;
        public User? SelectedUser
        {
            get => _selectedUser;
            set
            {
                if (ReferenceEquals(_selectedUser, value)) return;
                _selectedUser = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanSend));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private double _progressPercent;
        public double ProgressPercent
        {
            get => _progressPercent;
            set { _progressPercent = value; OnPropertyChanged(); }
        }

        private string _progressText = string.Empty;
        public string ProgressText
        {
            get => _progressText;
            set { _progressText = value; OnPropertyChanged(); }
        }

        private string _statusText = "Select a device to send a file";
        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; OnPropertyChanged(); }
        }

        private string _statusKind = "Idle";   // Idle | Working | Success | Error
        public string StatusKind
        {
            get => _statusKind;
            set { _statusKind = value; OnPropertyChanged(); }
        }

        private bool _isBusy;
        public bool IsBusy => _isBusy;

        public bool CanSend => SelectedUser != null && !IsBusy;
        public bool CanCancel => IsBusy;

        /// <summary>Label for the header's theme toggle button (shows the mode it switches to).</summary>
        public string ThemeActionText => ThemeManager.IsDark ? "Light mode" : "Dark mode";

        public ICommand SendFileCommand { get; }
        public ICommand CancelTransferCommand { get; }
        public ICommand ChangeNameCommand { get; }
        public ICommand OpenSettingsCommand { get; }
        public ICommand ToggleThemeCommand { get; }
        public ICommand OpenDownloadsCommand { get; }
        public ICommand ClearLogCommand { get; }

        // === Constructor ======================================================

        public MainViewModel(string displayName)
        {
            DisplayName = displayName;
            _dispatcher = Application.Current.Dispatcher;
            _downloadsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            try { Directory.CreateDirectory(_downloadsDir); } catch { /* created lazily elsewhere */ }

            SendFileCommand = new RelayCommand(_ => _ = SendFileAsync(), _ => CanSend);
            CancelTransferCommand = new RelayCommand(_ => CancelActiveTransfer(), _ => CanCancel);
            ChangeNameCommand = new RelayCommand(_ => ChangeDisplayName());
            OpenSettingsCommand = new RelayCommand(_ => OpenSettings());
            ToggleThemeCommand = new RelayCommand(_ => ToggleTheme());
            OpenDownloadsCommand = new RelayCommand(_ => OpenDownloads());
            ClearLogCommand = new RelayCommand(_ => LogEntries.Clear());

            // Wire services
            _discovery.PeersChanged += OnPeersChanged;
            _control.OnFileRequestReceived = HandleIncomingRequestAsync;
            _control.OnTransferCompleteReceived += OnTransferCompleteReceived;

            try
            {
                _control.Start();
                _discovery.Start(displayName, _control.ListeningPort);
            }
            catch (Exception ex)
            {
                StatusText = "Networking could not start";
                StatusKind = "Error";
                Log($"[Error] {ex.Message}");
                MessageBox.Show(
                    $"LAN Transfer Buddy could not start networking:\n\n{ex.Message}\n\n" +
                    "Close the program using the same port and try again.",
                    "LAN Transfer Buddy", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            LocalAddressText = $"{_discovery.LocalIpAddress}:{_control.ListeningPort}";
            Log($"Ready as \"{displayName}\" — listening on {LocalAddressText}");
        }

        // === Peer list ========================================================

        private void OnPeersChanged()
        {
            PostToUi(SyncPeers);
        }

        /// <summary>
        /// Updates the observable list in place so the current selection survives
        /// heartbeats. (Clearing and re-adding dropped the selection every few seconds.)
        /// </summary>
        private void SyncPeers()
        {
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

            OnPropertyChanged(nameof(Users));
        }

        // === Operation lifecycle (UI thread only) =============================

        private bool TryClaimGate() => Interlocked.CompareExchange(ref _operationGate, 1, 0) == 0;

        private void ReleaseGate() => Interlocked.Exchange(ref _operationGate, 0);

        /// <summary>Marks the start of an operation. Caller must already hold the gate.</summary>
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
            CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>Marks the end of an operation and releases the gate. Safe to call once per BeginOperation.</summary>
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
            CommandManager.InvalidateRequerySuggested();
        }

        private void CancelActiveTransfer()
        {
            var cts = _opCts;
            if (cts == null) return;
            try
            {
                cts.Cancel();
                Log("Cancelling transfer…");
            }
            catch (ObjectDisposedException) { /* already finished */ }
        }

        private void SetStatus(string text, string kind = "Idle")
        {
            if (_dispatcher.CheckAccess())
            {
                StatusText = text;
                StatusKind = kind;
            }
            else
            {
                PostToUi(() => { StatusText = text; StatusKind = kind; });
            }
        }

        // === Progress reporting (thread-safe) =================================

        private long _speedStamp;   // Stopwatch timestamp of last speed sample (UI thread)
        private long _speedBytes;   // bytes at last speed sample (UI thread)
        private double _lastSpeed;  // bytes per second (UI thread)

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

            PostToUi(() =>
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
                    text = $"{ChecksumHelper.FormatFileSize(done)} of {ChecksumHelper.FormatFileSize(total)}  ·  {pct:0}%";
                    if (speed > 0 && !isFinal)
                    {
                        text += $"  ·  {ChecksumHelper.FormatFileSize((long)speed)}/s";
                        double eta = (total - done) / speed;
                        if (eta > 0 && eta < 86_400) text += $"  ·  ETA {FormatEta(eta)}";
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

        // === Send File ========================================================

        private async Task SendFileAsync()
        {
            var target = SelectedUser;
            if (target == null) return;
            if (!TryClaimGate()) return; // an incoming transfer or another send is in progress

            var cts = new CancellationTokenSource();
            BeginOperation(cts);
            int opId = Volatile.Read(ref _activeOpId);
            FileSender? sender = null;
            bool accepted = false;
            string? sendingFileName = null;

            try
            {
                var ofd = new OpenFileDialog
                {
                    Title = "Select a file to send",
                    Filter = "All files (*.*)|*.*",
                    CheckFileExists = true,
                    Multiselect = false
                };
                if (ofd.ShowDialog() != true)
                {
                    StatusText = "Select a device to send a file";
                    StatusKind = "Idle";
                    return;
                }

                string filePath = ofd.FileName;
                var fi = new FileInfo(filePath);
                sendingFileName = fi.Name;
                if (!fi.Exists)
                    throw new FileNotFoundException("The selected file no longer exists.", filePath);
                if (fi.Length > ProtocolLimits.MaxFileSizeBytes)
                {
                    StatusText = "File is too large";
                    StatusKind = "Error";
                    Log($"[Warning] \"{fi.Name}\" is larger than the {ChecksumHelper.FormatFileSize(ProtocolLimits.MaxFileSizeBytes)} limit.");
                    return;
                }

                // Reset verification tracking for this send.
                _awaitingAckFile = null;
                _awaitingAckRoot = null;
                _awaitingAckPeerIp = null;
                _pendingAckPayload = null;
                _ackReceivedForCurrentSend = false;

                // Bind the data listener BEFORE asking the peer, so it is already
                // listening by the time the peer accepts and connects. V2 has NO
                // pre-hash pass: every 1 MiB block is hashed while it streams.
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
                SetStatus($"Waiting for {target.Name} to accept…", "Working");
                ProgressPercent = 0;
                ProgressText = "Waiting for the receiver to accept the file…";

                var outcome = await _control.SendFileRequestAsync(
                    target.IpAddress, target.ListeningPort, request, cts.Token);

                if (!outcome.Accepted)
                {
                    string reason = string.IsNullOrWhiteSpace(outcome.RejectReason) ? "no reason given" : outcome.RejectReason;
                    Log($"{target.Name} declined \"{fi.Name}\": {reason}");
                    SetStatus("Declined by the receiver", "Error");
                    ProgressText = reason;
                    return;
                }

                if (outcome.ProtocolVersion < TransferProtocol.Version)
                {
                    Log($"[Error] {target.Name} runs an older LAN Transfer Buddy without the v2 transfer engine.");
                    SetStatus("Receiver needs LAN Transfer Buddy 2.0", "Error");
                    ProgressText = "Update the app on the other device to send with the v2 engine.";
                    return;
                }

                accepted = true;
                _awaitingAckFile = fi.Name;
                _awaitingAckPeerIp = target.IpAddress;

                Log($"{target.Name} accepted. Streaming with pull-scheduled 1 MiB blocks (adaptive streams)…");
                SetStatus($"Sending \"{fi.Name}\" to {target.Name}…", "Working");
                ProgressPercent = 0;

                var sendSw = Stopwatch.StartNew();
                await sender.SendAsync(cts.Token);
                sendSw.Stop();
                _awaitingAckRoot = sender.RootHash;

                double sendRate = fi.Length / Math.Max(0.0001, sendSw.Elapsed.TotalSeconds);
                Log($"Finished sending \"{fi.Name}\" — {ChecksumHelper.FormatFileSize(fi.Length)} in {sendSw.Elapsed.TotalSeconds:0.00}s " +
                    $"({ChecksumHelper.FormatFileSize((long)sendRate)}/s) over {sender.StreamsUsed} stream(s).");
                Log(SpeedDiagnostics.Analyze(fi.Length, sendSw.Elapsed, isReceive: false));

                // All bytes are on the wire. The receiver computed its Merkle root while
                // streaming and reports it asynchronously via OnTransferCompleteReceived.
                ProgressPercent = 100;
                ProgressText = $"{ChecksumHelper.FormatFileSize(fi.Length)} of {ChecksumHelper.FormatFileSize(fi.Length)}  ·  100%";

                TransferCompletePayload? earlyAck = _pendingAckPayload;
                if (earlyAck != null)
                {
                    _pendingAckPayload = null;
                    ProcessSendAck(target.IpAddress, earlyAck);
                }
                else if (!_ackReceivedForCurrentSend)
                {
                    SetStatus("Sent — waiting for the receiver's Merkle hash…", "Working");
                }
            }
            catch (OperationCanceledException)
            {
                _awaitingAckFile = null;
                _awaitingAckRoot = null;
                Log(sendingFileName != null ? $"Send of \"{sendingFileName}\" cancelled." : "Send cancelled.");
                SetStatus("Transfer cancelled", "Idle");
                ProgressText = "Cancelled.";
            }
            catch (Exception ex)
            {
                _awaitingAckFile = null;
                _awaitingAckRoot = null;
                Log($"[Error] Sending failed: {ex.Message}");
                SetStatus("Transfer failed", "Error");
                ProgressText = ex.Message;
            }
            finally
            {
                if (sender != null) sender.Dispose();
                if (!accepted) _awaitingAckFile = null;
                EndOperation();
            }
        }

        // === Completion acknowledgement (from receiver) =======================

        private void OnTransferCompleteReceived(string senderIp, TransferCompletePayload ack)
        {
            PostToUi(() =>
            {
                string file = string.IsNullOrWhiteSpace(ack.Filename) ? "the file" : ack.Filename.Trim();
                bool isCurrentSend = _awaitingAckFile != null &&
                                     string.Equals(_awaitingAckFile, file, StringComparison.OrdinalIgnoreCase) &&
                                     (_awaitingAckPeerIp == null ||
                                      string.Equals(_awaitingAckPeerIp, senderIp, StringComparison.OrdinalIgnoreCase));

                if (isCurrentSend)
                {
                    // The receiver can finish hashing before SendAsync returns: stash its report
                    // and compare it against RootHash as soon as the sender knows its own root.
                    if (_awaitingAckRoot == null) _pendingAckPayload = ack;
                    else ProcessSendAck(senderIp, ack);
                    return;
                }

                // Otherwise this is the receiver-side verdict from the sender of a file we received.
                if (_awaitingReceiveAckFile != null &&
                    string.Equals(_awaitingReceiveAckFile, file, StringComparison.OrdinalIgnoreCase))
                {
                    _awaitingReceiveAckFile = null;
                    if (ack.Success)
                    {
                        Log($"Sender confirmed \"{file}\" — Merkle hash verified on both devices ✓");
                        SetStatus("Received ✓ — integrity verified", "Success");
                        if (IsBusy) ProgressText += "  ·  integrity verified ✓";
                    }
                    else
                    {
                        string reason = string.IsNullOrWhiteSpace(ack.Reason) ? "Merkle hash mismatch" : ack.Reason.Trim();
                        Log($"[Warning] Sender rejected the integrity of \"{file}\": {reason} — the file was discarded.");
                        if (!string.IsNullOrEmpty(_pendingReceivePath)) TryDeleteFile(_pendingReceivePath);
                        _pendingReceivePath = null;
                        SetStatus("Integrity check failed — file discarded", "Error");
                        ProgressText = "Integrity check failed. The corrupted download was removed.";
                    }
                }
            });
        }

        /// <summary>Compares the receiver's Merkle root with ours, then sends it our verdict. UI thread.</summary>
        private void ProcessSendAck(string senderIp, TransferCompletePayload ack)
        {
            string file = string.IsNullOrWhiteSpace(ack.Filename) ? "the file" : ack.Filename.Trim();
            string reason = string.IsNullOrWhiteSpace(ack.Reason) ? "unknown reason" : ack.Reason.Trim();
            _ackReceivedForCurrentSend = true;

            if (!ack.Success)
            {
                _awaitingAckSuccess = false;
                Log($"[Warning] Receiver reported a problem with \"{file}\": {reason}");
                SetStatus($"Delivery problem: {reason}", "Error");
                return;
            }

            bool matches = _awaitingAckRoot != null &&
                           string.Equals(ack.Checksum, _awaitingAckRoot, StringComparison.OrdinalIgnoreCase);
            _awaitingAckSuccess = matches;
            if (matches)
            {
                Log($"Receiver's Merkle hash matches \"{file}\" ✓");
                SetStatus("Delivered ✓ — Merkle hash verified on both devices", "Success");
            }
            else
            {
                Log($"[Warning] Merkle hash mismatch for \"{file}\": sender {_awaitingAckRoot}, receiver {ack.Checksum}");
                SetStatus("Delivery problem — Merkle hash mismatch", "Error");
            }

            if (ack.ControlPort > 0 && ack.ControlPort <= 65535)
                _ = ReplyVerificationAsync(senderIp, ack.ControlPort, file, matches, _awaitingAckRoot ?? string.Empty);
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
                }, ackCts.Token);
            }
            catch (Exception ex)
            {
                Log($"[Info] Could not send the verification verdict: {ex.Message}");
            }
        }

        // === Receive File (incoming request handler) ==========================

        /// <summary>
        /// Called on a pool thread by <see cref="ControlService"/> for every file request.
        /// Returns the accept/reject decision; the actual download runs in the background.
        /// </summary>
        private async Task<FileRequestDecision> HandleIncomingRequestAsync(string senderIp, FileRequestPayload request)
        {
            if (!TryClaimGate())
                return FileRequestDecision.Reject("This device is busy with another transfer.");

            // ---- Validate the untrusted request before touching the UI ----
            string? invalid = ValidateIncomingRequest(request, out string safeName);
            if (invalid != null)
            {
                Log($"[Warning] Rejected a request from {senderIp}: {invalid}");
                ReleaseGate();
                return FileRequestDecision.Reject(invalid);
            }

            string destPath = GetUniqueDestinationPath(_downloadsDir, safeName);
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(_downloadsDir)!);
                if (drive.AvailableFreeSpace < request.Size + 16L * 1024 * 1024)
                {
                    Log($"[Warning] Not enough free disk space to receive \"{safeName}\" ({ChecksumHelper.FormatFileSize(request.Size)}).");
                    ReleaseGate();
                    return FileRequestDecision.Reject("Not enough free disk space on the receiver.");
                }
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                // Drive info unavailable — the transfer attempt itself will surface real I/O errors.
            }

            string senderLabel = SanitizeDisplayName(request.SenderName, senderIp);
            var cts = new CancellationTokenSource();

            string? partialPath = FileReceiver.GetPartialPath(destPath, safeName, request.FileId);
            long partialBytes = 0;
            if (partialPath != null && File.Exists(partialPath))
            {
                try { partialBytes = new FileInfo(partialPath).Length; } catch { /* best effort */ }
            }
            if (partialBytes > 0)
                Log($"Found {ChecksumHelper.FormatFileSize(partialBytes)} of \"{safeName}\" from an earlier attempt — will resume and validate each block.");

            await OnUiAsync(() =>
            {
                BeginOperation(cts);
                SetStatus($"Incoming file from {senderLabel}…", "Working");
                ProgressText = partialBytes > 0
                    ? $"Resuming from {ChecksumHelper.FormatFileSize(partialBytes)} — waiting for you to accept…"
                    : "Waiting for you to accept or decline the file…";
            });
            int opId = Volatile.Read(ref _activeOpId);

            // ---- Ask the user (modal dialog on the UI thread) ----
            bool accepted;
            try
            {
                accepted = await _dispatcher.InvokeAsync(() =>
                {
                    var owner = Application.Current?.MainWindow;
                    if (owner != null && owner.WindowState == WindowState.Minimized)
                        owner.WindowState = WindowState.Normal;

                    var dlg = new IncomingTransferDialog(
                        senderLabel, safeName, ChecksumHelper.FormatFileSize(request.Size), destPath)
                    {
                        Owner = owner
                    };
                    dlg.ShowDialog();
                    return dlg.Accepted;
                });
            }
            catch (Exception ex) when (ex is TaskCanceledException or InvalidOperationException)
            {
                accepted = false;
            }

            if (!accepted)
            {
                Log($"Declined \"{safeName}\" from {senderLabel}.");
                await OnUiAsync(() =>
                {
                    EndOperation();
                    SetStatus("Ready", "Idle");
                    ProgressText = string.Empty;
                });
                return FileRequestDecision.Reject("Declined by the receiver.");
            }

            Log($"Receiving \"{safeName}\" from {senderLabel} ({ChecksumHelper.FormatFileSize(request.Size)})…");
            await OnUiAsync(() =>
            {
                SetStatus($"Receiving \"{safeName}\"…", "Working");
                ProgressPercent = 0;
                ProgressText = string.Empty;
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
            bool turbo = AppSettings.LoadTurboMode();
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

                string resumeNote = result.ResumedBlocks > 0
                    ? $", resumed {result.ResumedBlocks}/{result.BlockCount} validated blocks"
                    : string.Empty;
                Log($"Received \"{safeName}\" from {senderLabel} — {ChecksumHelper.FormatFileSize(request.Size)} in {result.Elapsed.TotalSeconds:0.00}s " +
                    $"({ChecksumHelper.FormatFileSize((long)result.BytesPerSecond)}/s) over {result.StreamsOpened} stream(s){(turbo ? " in Turbo mode" : string.Empty)}{resumeNote} — Merkle hash computed inline ✓");
                Log(SpeedDiagnostics.Analyze(request.Size, result.Elapsed, isReceive: true));

                _awaitingReceiveAckFile = safeName;
                await OnUiAsync(() =>
                {
                    ProgressPercent = 100;
                    ProgressText = $"{ChecksumHelper.FormatFileSize(request.Size)}  ·  100%  ·  Saved to Downloads";
                    SetStatus("Received ✓ — verifying Merkle hash with sender…", "Working");
                });

                // No post-transfer hashing pass: RootHash was folded from the per-block
                // hashes computed while the bytes streamed in. The sender compares it with
                // its own independently computed root and replies with the verdict.
                await NotifySenderAsync(senderIp, request.SenderPort, new TransferCompletePayload
                {
                    Success = true,
                    Checksum = result.RootHash,
                    Filename = safeName,
                    ControlPort = _control.ListeningPort
                });
            }
            catch (OperationCanceledException)
            {
                if (moved) TryDeleteFile(destPath);
                _awaitingReceiveAckFile = null;
                Log($"Receive of \"{safeName}\" cancelled.");
                await OnUiAsync(() =>
                {
                    ProgressText = "Transfer cancelled — no file was saved.";
                    SetStatus("Transfer cancelled", "Idle");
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
                if (moved) TryDeleteFile(destPath);
                _awaitingReceiveAckFile = null;
                bool keptPartial = partialPath != null && File.Exists(partialPath);
                Log($"[Error] Receiving \"{safeName}\" failed: {ex.Message}" +
                    (keptPartial ? " — partial data kept for resume; send the same file again to continue." : string.Empty));
                await OnUiAsync(() =>
                {
                    ProgressText = keptPartial
                        ? "Transfer interrupted — partial data kept. Send the same file again to resume."
                        : "No file was saved.";
                    SetStatus("Transfer failed", "Error");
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
                await OnUiAsync(EndOperation);
            }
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

        // === Validation & file naming =========================================

        private static string? ValidateIncomingRequest(FileRequestPayload request, out string safeName)
        {
            safeName = string.Empty;
            if (request == null) return "Invalid request.";
            if (request.ProtocolVersion < TransferProtocol.Version)
                return "This device runs LAN Transfer Buddy 2.0 — update the sender to transfer to it.";
            if (request.Size < 0 || request.Size > ProtocolLimits.MaxFileSizeBytes) return "Invalid file size.";
            if (request.TransferPort <= 0 || request.TransferPort > 65535) return "Invalid transfer port.";
            if (request.SenderPort < 0 || request.SenderPort > 65535) return "Invalid sender port.";
            if (!string.IsNullOrEmpty(request.Checksum) && !ChecksumHelper.IsValidSha256(request.Checksum))
                return "Invalid checksum.";

            safeName = SanitizeFileName(request.Filename);
            if (safeName.Length == 0) return "Invalid filename.";
            return null;
        }

        /// <summary>Reduces an untrusted filename to a safe leaf name for the Downloads folder.</summary>
        private static string SanitizeFileName(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            // Drop any directory components (both separators, even on non-Windows path styles).
            string name = raw.Replace('/', '\\');
            int slash = name.LastIndexOf('\\');
            if (slash >= 0) name = name.Substring(slash + 1);

            name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
            foreach (char invalid in Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');
            name = name.TrimEnd('.', ' ');
            if (name.Length == 0 || name == "." || name == "..") return string.Empty;

            string ext = Path.GetExtension(name);
            string stem = Path.GetFileNameWithoutExtension(name);
            if (ext.Length > 24) ext = ext.Substring(0, 24);
            if (stem.Length == 0) stem = "file";

            if (IsReservedDeviceName(stem)) stem = "_" + stem;

            // Keep well below MAX_PATH for the final destination.
            int maxStem = Math.Max(1, 140 - ext.Length);
            if (stem.Length > maxStem) stem = stem.Substring(0, maxStem);

            return stem + ext;
        }

        private static bool IsReservedDeviceName(string stem)
        {
            string upper = stem.TrimEnd().ToUpperInvariant();
            if (upper is "CON" or "PRN" or "AUX" or "NUL") return true;
            if (upper.Length == 4 && (upper.StartsWith("COM") || upper.StartsWith("LPT")) && upper[3] >= '1' && upper[3] <= '9')
                return true;
            return false;
        }

        private static string SanitizeDisplayName(string? name, string fallbackIp)
        {
            string cleaned = new string((name ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (cleaned.Length == 0) cleaned = fallbackIp;
            if (cleaned.Length > 48) cleaned = cleaned.Substring(0, 48) + "…";
            return cleaned;
        }

        private static string GetUniqueDestinationPath(string directory, string fileName)
        {
            string candidate = Path.Combine(directory, fileName);
            if (!File.Exists(candidate)) return candidate;

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            for (int i = 1; i < 100000; i++)
            {
                candidate = Path.Combine(directory, $"{stem} ({i}){ext}");
                if (!File.Exists(candidate)) return candidate;
            }
            return Path.Combine(directory, $"{stem}_{Guid.NewGuid():N}{ext}");
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
        }

        // === Commands =========================================================

        private void ChangeDisplayName()
        {
            var owner = Application.Current?.MainWindow;
            var dlg = new NameDialog(DisplayName, isStartup: false) { Owner = owner };
            if (dlg.ShowDialog() != true) return;

            string newName = dlg.DisplayName;
            if (string.Equals(newName, DisplayName, StringComparison.Ordinal)) return;

            DisplayName = newName;
            OnPropertyChanged(nameof(DisplayName));
            _discovery.UpdateDisplayName(newName);
            AppSettings.SaveDisplayName(newName);
            Log($"Display name changed to \"{newName}\".");
        }

        private void OpenSettings()
        {
            var owner = Application.Current?.MainWindow;
            var dlg = new SettingsDialog(DisplayName, ThemeManager.IsDark, AppSettings.LoadTurboMode()) { Owner = owner };
            if (dlg.ShowDialog() != true) return;

            string newName = dlg.DisplayName;
            if (!string.Equals(newName, DisplayName, StringComparison.Ordinal))
            {
                DisplayName = newName;
                OnPropertyChanged(nameof(DisplayName));
                _discovery.UpdateDisplayName(newName);
                AppSettings.SaveDisplayName(newName);
                Log($"Display name changed to \"{newName}\".");
            }

            bool dark = dlg.DarkTheme;
            if (dark != ThemeManager.IsDark) ThemeManager.Apply(dark);
            AppSettings.SaveDarkTheme(dark);
            OnPropertyChanged(nameof(ThemeActionText));
            if (dark != dlg.OriginalDarkTheme)
                Log($"Switched to {(dark ? "dark" : "light")} theme.");

            bool turbo = dlg.TurboMode;
            AppSettings.SaveTurboMode(turbo);
            if (turbo != dlg.OriginalTurboMode)
                Log($"Turbo mode {(turbo ? "enabled — 8 to 16 streams, pipeline 4, OS socket buffers" : "disabled")}. Applies to incoming transfers.");
        }

        private void ToggleTheme()
        {
            bool dark = ThemeManager.Toggle();
            AppSettings.SaveDarkTheme(dark);
            OnPropertyChanged(nameof(ThemeActionText));
            Log($"Switched to {(dark ? "dark" : "light")} theme.");
        }

        private void OpenDownloads()
        {
            try
            {
                Directory.CreateDirectory(_downloadsDir);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_downloadsDir}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log($"[Error] Could not open Downloads: {ex.Message}");
            }
        }

        // === Shutdown =========================================================

        public void Shutdown()
        {
            try { _opCts?.Cancel(); } catch (ObjectDisposedException) { }
            _discovery.PeersChanged -= OnPeersChanged;
            _discovery.Dispose();
            _control.Dispose();
        }

        // === UI thread helpers ===============================================

        private void PostToUi(Action action)
        {
            if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished) return;
            try { _dispatcher.BeginInvoke(action); }
            catch (TaskCanceledException) { }
            catch (InvalidOperationException) { }
        }

        private Task OnUiAsync(Action action)
        {
            if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished) return Task.CompletedTask;
            try
            {
                if (_dispatcher.CheckAccess())
                {
                    action();
                    return Task.CompletedTask;
                }
                return _dispatcher.InvokeAsync(action).Task;
            }
            catch (TaskCanceledException) { return Task.CompletedTask; }
            catch (InvalidOperationException) { return Task.CompletedTask; }
        }

        private void Log(string message)
        {
            string entry = $"[{DateTime.Now:HH:mm:ss}] {message}";
            if (_dispatcher.CheckAccess())
            {
                if (!_dispatcher.HasShutdownStarted) LogEntries.Add(entry);
            }
            else
            {
                PostToUi(() => { if (!_dispatcher.HasShutdownStarted) LogEntries.Add(entry); });
            }
        }

        // === INotifyPropertyChanged ===========================================

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    // =========================================================================
    // Simple ICommand implementation
    // =========================================================================

    public class RelayCommand : ICommand
    {
        private readonly Action<object?> _execute;
        private readonly Func<object?, bool>? _canExecute;

        public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

        public void Execute(object? parameter)
        {
            if (CanExecute(parameter)) _execute(parameter);
        }

        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }
    }
}
