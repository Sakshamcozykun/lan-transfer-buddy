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
                    if (speed > 0 && !isFinal) text += $"  ·  {ChecksumHelper.FormatFileSize((long)speed)}/s";
                }
                ProgressText = text;
            });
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
                _ackReceivedForCurrentSend = false;

                SetStatus("Computing SHA-256 checksum…", "Working");
                ProgressText = $"Hashing {fi.Name}…";
                var hashProgress = new Progress<long>(hashed => ReportProgress(opId, hashed, fi.Length));
                string checksum = await ChecksumHelper.ComputeSha256Async(filePath, hashProgress, cts.Token);

                // Bind the data listener BEFORE asking the peer, so it is already
                // listening by the time the peer accepts and connects.
                sender = new FileSender(filePath);
                sender.OnProgress = (done, total) => ReportProgress(opId, done, total);

                var request = new FileRequestPayload
                {
                    Filename = fi.Name,
                    Size = fi.Length,
                    Checksum = checksum,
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

                accepted = true;
                _awaitingAckFile = fi.Name;

                Log($"{target.Name} accepted. Sending over {sender.ChunkCount} stream{(sender.ChunkCount == 1 ? "" : "s")}…");
                SetStatus($"Sending \"{fi.Name}\" to {target.Name}…", "Working");
                ProgressPercent = 0;

                await sender.SendAsync(cts.Token);

                // All bytes are on the wire. The receiver verifies the checksum and
                // reports back asynchronously via OnTransferCompleteReceived.
                ProgressPercent = 100;
                ProgressText = $"{ChecksumHelper.FormatFileSize(fi.Length)} of {ChecksumHelper.FormatFileSize(fi.Length)}  ·  100%";
                if (_ackReceivedForCurrentSend)
                {
                    if (_awaitingAckSuccess)
                    {
                        SetStatus("Delivered ✓ — checksum verified by receiver", "Success");
                    }
                    else
                    {
                        SetStatus("Delivery problem — receiver could not verify the file", "Error");
                    }
                }
                else
                {
                    SetStatus("Sent — waiting for the receiver to verify…", "Working");
                }
                Log($"Finished sending \"{fi.Name}\" ({ChecksumHelper.FormatFileSize(fi.Length)}).");
            }
            catch (OperationCanceledException)
            {
                Log(sendingFileName != null ? $"Send of \"{sendingFileName}\" cancelled." : "Send cancelled.");
                SetStatus("Transfer cancelled", "Idle");
                ProgressText = "Cancelled.";
            }
            catch (Exception ex)
            {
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
            string file = string.IsNullOrWhiteSpace(ack.Filename) ? "the file" : ack.Filename.Trim();
            string reason = string.IsNullOrWhiteSpace(ack.Reason) ? "unknown reason" : ack.Reason.Trim();

            PostToUi(() =>
            {
                bool isCurrent = _awaitingAckFile != null &&
                                 string.Equals(_awaitingAckFile, file, StringComparison.OrdinalIgnoreCase);

                if (ack.Success)
                {
                    Log($"Receiver verified \"{file}\" ✓");
                    if (isCurrent)
                    {
                        _ackReceivedForCurrentSend = true;
                        _awaitingAckSuccess = true;
                        SetStatus("Delivered ✓ — checksum verified by receiver", "Success");
                    }
                }
                else
                {
                    Log($"[Warning] Receiver reported a problem with \"{file}\": {reason}");
                    if (isCurrent)
                    {
                        _ackReceivedForCurrentSend = true;
                        _awaitingAckSuccess = false;
                        SetStatus($"Delivery problem: {reason}", "Error");
                    }
                }
            });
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
                Log($"[Warning] Ignored an invalid request from {senderIp}: {invalid}");
                ReleaseGate();
                return FileRequestDecision.Reject("Invalid request.");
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

            await OnUiAsync(() =>
            {
                BeginOperation(cts);
                SetStatus($"Incoming file from {senderLabel}…", "Working");
                ProgressText = "Waiting for you to accept or decline the file…";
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

            try
            {
                await FileReceiver.ReceiveAsync(
                    senderIp, request.TransferPort, destPath, request.Size,
                    (done, total) => ReportProgress(opId, done, total), ct);
                moved = true;

                await OnUiAsync(() =>
                {
                    SetStatus($"Verifying checksum of \"{safeName}\"…", "Working");
                    ProgressText = "Verifying SHA-256 checksum…";
                });

                string actualHash = await ChecksumHelper.ComputeSha256Async(destPath, ct);
                bool verified = string.Equals(actualHash, request.Checksum, StringComparison.OrdinalIgnoreCase);

                if (verified)
                {
                    Log($"Received \"{safeName}\" from {senderLabel} — checksum verified ✓");
                    await OnUiAsync(() =>
                    {
                        ProgressPercent = 100;
                        ProgressText = $"{ChecksumHelper.FormatFileSize(request.Size)}  ·  100%  ·  Saved to Downloads";
                        SetStatus("Received ✓ — checksum verified", "Success");
                    });
                    await NotifySenderAsync(senderIp, request.SenderPort, new TransferCompletePayload
                    {
                        Success = true,
                        Checksum = actualHash,
                        Filename = safeName
                    });
                }
                else
                {
                    TryDeleteFile(destPath);
                    moved = false;
                    Log($"[Warning] Checksum mismatch for \"{safeName}\" from {senderLabel} — the corrupted file was discarded.");
                    await OnUiAsync(() =>
                    {
                        ProgressText = "Integrity check failed. The corrupted download was removed.";
                        SetStatus("Checksum mismatch — file discarded", "Error");
                    });
                    await NotifySenderAsync(senderIp, request.SenderPort, new TransferCompletePayload
                    {
                        Success = false,
                        Checksum = actualHash,
                        Filename = safeName,
                        Reason = "Checksum mismatch"
                    });
                }
            }
            catch (OperationCanceledException)
            {
                if (moved) TryDeleteFile(destPath); // cancelled during verification: do not keep an unverified file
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
                    Reason = "Cancelled by the receiver"
                });
            }
            catch (Exception ex)
            {
                if (moved) TryDeleteFile(destPath);
                Log($"[Error] Receiving \"{safeName}\" failed: {ex.Message}");
                await OnUiAsync(() =>
                {
                    ProgressText = "No file was saved.";
                    SetStatus("Transfer failed", "Error");
                });
                await NotifySenderAsync(senderIp, request.SenderPort, new TransferCompletePayload
                {
                    Success = false,
                    Filename = safeName,
                    Reason = "Transfer failed on the receiver"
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
            if (request == null) return "empty payload";
            if (request.Size < 0 || request.Size > ProtocolLimits.MaxFileSizeBytes) return "invalid file size";
            if (request.TransferPort <= 0 || request.TransferPort > 65535) return "invalid transfer port";
            if (request.SenderPort < 0 || request.SenderPort > 65535) return "invalid sender port";
            if (!ChecksumHelper.IsValidSha256(request.Checksum)) return "invalid checksum";

            safeName = SanitizeFileName(request.Filename);
            if (safeName.Length == 0) return "invalid filename";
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
            var dlg = new SettingsDialog(DisplayName, ThemeManager.IsDark) { Owner = owner };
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
