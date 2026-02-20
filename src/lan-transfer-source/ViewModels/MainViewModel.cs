using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using LanTransfer.Models;
using LanTransfer.Networking;
using LanTransfer.Protocol;
using LanTransfer.Utils;
using LanTransfer.Views;
using Microsoft.Win32;

namespace LanTransfer.ViewModels
{
    /// <summary>
    /// Main ViewModel implementing MVVM for the transfer application.
    /// Orchestrates Discovery, Control, and Transfer services.
    /// </summary>
    public class MainViewModel : INotifyPropertyChanged
    {
        // === Services =========================================================
        private readonly DiscoveryService _discovery = new();
        private readonly ControlService   _control   = new();

        // === Observable properties ============================================

        public string DisplayName { get; }

        public ObservableCollection<User>   Users      { get; } = new();
        public ObservableCollection<string> LogEntries { get; } = new();

        private User? _selectedUser;
        public User? SelectedUser
        {
            get => _selectedUser;
            set { _selectedUser = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanSend)); }
        }

        private double _progressPercent;
        public double ProgressPercent
        {
            get => _progressPercent;
            set { _progressPercent = value; OnPropertyChanged(); }
        }

        private string _progressText = "";
        public string ProgressText
        {
            get => _progressText;
            set { _progressText = value; OnPropertyChanged(); }
        }

        private string _statusText = "Ready";
        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; OnPropertyChanged(); }
        }

        private bool _isBusy;
        public bool CanSend => SelectedUser != null && !_isBusy;

        public ICommand SendFileCommand { get; }

        // === Constructor ======================================================

        public MainViewModel(string displayName)
        {
            DisplayName = displayName;
            SendFileCommand = new RelayCommand(async _ => await SendFileAsync());

            // Wire discovery
            _discovery.PeersChanged += () =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    Users.Clear();
                    foreach (var u in _discovery.GetPeers())
                        Users.Add(u);
                });
            };

            // Wire control service: handle incoming file requests
            _control.OnFileRequestReceived = HandleIncomingRequest;
            _control.OnError += msg => Log($"[Error] {msg}");

            // Start services
            _control.Start();
            _discovery.Start(displayName, _control.ListeningPort);

            Log($"Started as \"{displayName}\" on port {_control.ListeningPort}");
        }

        // === Send File ========================================================

        private async Task SendFileAsync()
        {
            if (SelectedUser == null) return;

            var ofd = new OpenFileDialog
            {
                Title  = "Select file to send",
                Filter = "All Files (*.*)|*.*"
            };
            if (ofd.ShowDialog() != true) return;

            string filePath = ofd.FileName;
            var fi = new FileInfo(filePath);
            if (fi.Length > 5L * 1024 * 1024 * 1024)
            {
                MessageBox.Show("File exceeds the 5 GB limit.", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _isBusy = true;
            OnPropertyChanged(nameof(CanSend));
            StatusText = "Computing checksum…";
            ProgressPercent = 0;

            try
            {
                string checksum = await ChecksumHelper.ComputeSha256Async(filePath);

                int transferPort = new Random().Next(50000, 60001);
                var request = new FileRequestPayload
                {
                    Filename     = fi.Name,
                    Size         = fi.Length,
                    Checksum     = checksum,
                    TransferPort = transferPort
                };

                Log($"Requesting to send \"{fi.Name}\" ({ChecksumHelper.FormatFileSize(fi.Length)}) to {SelectedUser.Name}…");
                StatusText = "Waiting for peer to accept…";

                int acceptedPort = await _control.SendFileRequestAsync(
                    SelectedUser.IpAddress, SelectedUser.ListeningPort, request, CancellationToken.None);

                if (acceptedPort < 0)
                {
                    Log("Transfer rejected or failed.");
                    StatusText = "Transfer rejected.";
                    return;
                }

                // Start sending
                Log($"Peer accepted. Sending on port {transferPort}…");
                StatusText = "Sending…";

                var ts = new TransferService();
                ts.OnProgress = (sent, total) =>
                {
                    double pct = total > 0 ? (double)sent / total * 100 : 0;
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        ProgressPercent = pct;
                        ProgressText = $"{ChecksumHelper.FormatFileSize(sent)} / {ChecksumHelper.FormatFileSize(total)} ({pct:F1}%)";
                    });
                };

                await ts.SendFileAsync(filePath, transferPort, CancellationToken.None);

                ProgressPercent = 100;
                StatusText = "Transfer complete ✓";
                Log($"Sent \"{fi.Name}\" successfully.");
            }
            catch (Exception ex)
            {
                Log($"[Error] {ex.Message}");
                StatusText = "Transfer failed.";
                MessageBox.Show($"Transfer failed:\n{ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isBusy = false;
                OnPropertyChanged(nameof(CanSend));
            }
        }

        // === Receive File (incoming request handler) ==========================

        private async Task<bool> HandleIncomingRequest(
            string senderName, FileRequestPayload request)
        {
            bool accepted = false;
            int transferPort = 0;

            // Must show dialog on UI thread
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var dlg = new IncomingTransferDialog(
                    senderName, request.Filename,
                    ChecksumHelper.FormatFileSize(request.Size))
                {
                    Owner = Application.Current.MainWindow
                };
                dlg.ShowDialog();
                accepted = dlg.Accepted;
            });

            if (!accepted) return false;

            // Check disk space
            string downloadsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            var driveInfo = new DriveInfo(Path.GetPathRoot(downloadsDir)!);
            if (driveInfo.AvailableFreeSpace < request.Size)
            {
                Log("[Error] Not enough disk space.");
                return false;
            }

            string destPath = Path.Combine(downloadsDir, request.Filename);
            // Avoid overwriting
            if (File.Exists(destPath))
            {
                string ext  = Path.GetExtension(destPath);
                string name = Path.GetFileNameWithoutExtension(destPath);
                destPath = Path.Combine(downloadsDir, $"{name}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}");
            }

            Log($"Receiving \"{request.Filename}\" from {senderName}…");

            // Start receiving in background
            _ = Task.Run(async () =>
            {
                try
                {
                    var ts = new TransferService();
                    ts.OnProgress = (recv, total) =>
                    {
                        double pct = total > 0 ? (double)recv / total * 100 : 0;
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            ProgressPercent = pct;
                            ProgressText = $"{ChecksumHelper.FormatFileSize(recv)} / {ChecksumHelper.FormatFileSize(total)} ({pct:F1}%)";
                            StatusText = "Receiving…";
                        });
                    };

                    // The sender listens on request.TransferPort; we connect to it
                    await ts.ReceiveFileAsync(
                        senderName, request.TransferPort, destPath, request.Size, CancellationToken.None);

                    // Verify checksum
                    Application.Current.Dispatcher.Invoke(() => StatusText = "Verifying checksum…");
                    string hash = await ChecksumHelper.ComputeSha256Async(destPath);

                    if (hash == request.Checksum)
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            ProgressPercent = 100;
                            StatusText = "Received ✓";
                            Log($"Received \"{request.Filename}\" — checksum verified ✓");
                        });
                    }
                    else
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            StatusText = "Checksum mismatch!";
                            Log($"[Warning] Checksum mismatch for \"{request.Filename}\"!");
                        });
                    }
                }
                catch (Exception ex)
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        StatusText = "Receive failed.";
                        Log($"[Error] Receive failed: {ex.Message}");
                    });
                }
            });

            return true;
        }

        // === Helpers ==========================================================

        private void Log(string message)
        {
            string entry = $"[{DateTime.Now:HH:mm:ss}] {message}";
            if (Application.Current.Dispatcher.CheckAccess())
                LogEntries.Add(entry);
            else
                Application.Current.Dispatcher.Invoke(() => LogEntries.Add(entry));
        }

        public void Shutdown()
        {
            _discovery.Dispose();
            _control.Dispose();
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
        private readonly Func<object?, Task> _execute;
        private readonly Func<object?, bool>? _canExecute;

        public RelayCommand(Func<object?, Task> execute, Func<object?, bool>? canExecute = null)
        {
            _execute    = execute;
            _canExecute = canExecute;
        }

        public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

        public async void Execute(object? parameter) => await _execute(parameter);

        public event EventHandler? CanExecuteChanged
        {
            add    => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }
    }
}
