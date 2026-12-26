using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using LanTransfer.App;
using LanTransfer.Mobile.Controls;
using LanTransfer.Mobile.Services;
using LanTransfer.Mobile.Ui;
using LanTransfer.Utils;

namespace LanTransfer.Mobile;

/// <summary>
/// Single-screen mobile UI. The functional chrome is rebuilt in C# whenever the
/// interface style changes; refresh methods only push text / visibility updates so
/// progress ticks stay cheap. See MainPage.Clean.cs, MainPage.Retro.cs and
/// MainPage.Overlays.cs for the visuals.
/// </summary>
public sealed partial class MainPage : ContentPage
{
    private readonly TransferCoordinator _coordinator;
    private readonly Grid _root;
    private readonly Grid _mainHost;
    private readonly Grid _overlayHost;

    private UiTheme _theme;

    // Overlay state
    private bool _settingsOpen;
    private bool _namePromptOpen;
    private string _nameDraft = string.Empty;
    private string? _nameError;
    private string _settingsNameText;
    private bool _nameSaved;
    private double _settingsScrollY;
    private ScrollView? _settingsScroll;

    // Platform lifecycle state
    private bool _serviceStarted;
    private bool _notificationPrompted;
    private (double Top, double Bottom) _appliedInsets;

    // ---- Views rebuilt for every theme -------------------------------------
    private Label _chipNameLabel = null!;
    private Label _chipAddressLabel = null!;
    private Label _chipInitialsLabel = null!;

    private Label _statusTitleLabel = null!;
    private Label _statusSubLabel = null!;
    private SegmentedMeter _meter = null!;
    private Label? _percentLabel;
    private Border? _stateDot;
    private Label? _stateBadgeLabel;
    private Label? _retroBadgeLabel;
    private Border _turboBadge = null!;
    private Label _turboBadgeLabel = null!;
    private View _sendButton = null!;
    private View _cancelButton = null!;
    private Label _sendHintLabel = null!;

    private Label _deviceCountLabel = null!;
    private VerticalStackLayout _devicesStack = null!;
    private View _emptyDevicesCard = null!;

    private VerticalStackLayout _lastReceivedHost = null!;
    private Label _lastNameLabel = null!;
    private Label _lastPathLabel = null!;

    private VerticalStackLayout _logStack = null!;

    // Link status chip (Wi-Fi band / negotiated rate) + periodic refresh
    private Border? _linkPanel;
    private Border? _linkDot;
    private Label? _linkSummaryLabel;
    private Label? _linkHintLabel;
    private LinkInfo? _linkInfo;
    private IDispatcherTimer? _linkTimer;

    public MainPage()
    {
        string workspace = Path.Combine(FileSystem.AppDataDirectory, "LanTransferBuddy", "workspace");
        string? savedName = AppSettings.LoadDisplayName();
        _namePromptOpen = savedName == null;
        _settingsNameText = savedName ?? string.Empty;

        _coordinator = new TransferCoordinator(
            savedName ?? "User",
            workspace,
            dispatch: action => MainThread.BeginInvokeOnMainThread(action),
            fileStore: new MobileFileStore(),
            freeSpaceProvider: path => PlatformActions.GetAvailableBytes(path),
            fastLinkProvider: () => PlatformActions.GetLinkInfo()?.Fast == true);

        _settingsNameText = _coordinator.DisplayName;
        _theme = UiTheme.Resolve(AppSettings.LoadUiStyle(), AppSettings.LoadRetroScreen());

        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = _theme.Bg;

        _root = new Grid { BackgroundColor = _theme.Bg };
        _mainHost = new Grid();
        _overlayHost = new Grid { IsVisible = false };
        _root.Add(_mainHost);
        _root.Add(_overlayHost);
        Content = _root;

        _coordinator.PropertyChanged += OnCoordinatorPropertyChanged;
        _coordinator.Users.CollectionChanged += OnUsersChanged;
        _coordinator.RecentLogEntries.CollectionChanged += OnLogChanged;

        BuildMainContent();
        RefreshOverlay();
    }

    // === Lifecycle ==========================================================

    protected override void OnAppearing()
    {
        base.OnAppearing();

        // On Android 15+ edge-to-edge the window insets are only known once the decor
        // view is attached and laid out; retry shortly after and re-apply padding when
        // the numbers change (first frame, rotation, display cutout changes).
        TryApplyInsets();
        foreach (int delay in new[] { 150, 500, 1100 })
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(delay), TryApplyInsets);

        if (!_serviceStarted)
        {
            _serviceStarted = true;
            PlatformActions.StartTransferService();
        }
        PlatformActions.SetTransferActive(_coordinator.IsBusy || _coordinator.HasIncomingRequest);
        PlatformActions.RegisterNetworkMonitor(() =>
        {
            _coordinator.RefreshNetwork();
            RefreshLink();
        });
        _coordinator.RefreshNetwork();
        RefreshLink();
        StartLinkTimer();

        if (!_notificationPrompted)
        {
            _notificationPrompted = true;
            _ = PromptForNotificationsAsync();
        }
    }

    private static async Task PromptForNotificationsAsync()
    {
        try { await PlatformActions.EnsureNotificationPermissionAsync(); }
        catch (Exception ex) { Debug.WriteLine($"[MainPage] Notification permission: {ex.Message}"); }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _linkTimer?.Stop();
        // Discovery re-opens automatically when the page returns; an active transfer
        // keeps the foreground service (and its Wi-Fi / CPU locks) running.
        PlatformActions.UnregisterNetworkMonitor();
    }

    private void StartLinkTimer()
    {
        if (_linkTimer == null)
        {
            _linkTimer = Dispatcher.CreateTimer();
            _linkTimer.Interval = TimeSpan.FromSeconds(3);
            _linkTimer.Tick += (_, _) => RefreshLink();
        }
        if (!_linkTimer.IsRunning) _linkTimer.Start();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width > 0 && height > 0)
            Dispatcher.Dispatch(TryApplyInsets);
    }

    private void TryApplyInsets()
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(TryApplyInsets);
            return;
        }

        var insets = PlatformActions.GetSafeAreaInsets();
        if (Math.Abs(insets.Top - _appliedInsets.Top) > 0.5 || Math.Abs(insets.Bottom - _appliedInsets.Bottom) > 0.5)
            BuildMainContent();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_coordinator.HasIncomingRequest) return true; // offer requires Accept or Decline
        if (_settingsOpen)
        {
            CloseSettings();
            return true;
        }
        if (_namePromptOpen) return true;
        return base.OnBackButtonPressed();
    }

    // === Coordinator events =================================================

    private void OnCoordinatorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => OnCoordinatorPropertyChanged(sender, e));
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(TransferCoordinator.StatusText):
            case nameof(TransferCoordinator.StatusKind):
            case nameof(TransferCoordinator.ProgressText):
            case nameof(TransferCoordinator.ProgressPercent):
            case nameof(TransferCoordinator.IsBusy):
            case nameof(TransferCoordinator.CanSend):
            case nameof(TransferCoordinator.TurboEnabled):
            case nameof(TransferCoordinator.TurboText):
                RefreshState();
                break;

            case nameof(TransferCoordinator.IncomingRequest):
            case nameof(TransferCoordinator.HasIncomingRequest):
                RefreshState();
                RefreshOverlay();
                break;

            case nameof(TransferCoordinator.SelectedUser):
                RefreshLists();
                RefreshState();
                break;

            case nameof(TransferCoordinator.HasPeers):
            case nameof(TransferCoordinator.HasNoPeers):
            case nameof(TransferCoordinator.PeerCountText):
                RefreshLists();
                break;

            case nameof(TransferCoordinator.HasLastSavedFile):
            case nameof(TransferCoordinator.LastSavedFile):
            case nameof(TransferCoordinator.LastSavedSummary):
                RefreshState();
                break;

            case nameof(TransferCoordinator.DisplayName):
            case nameof(TransferCoordinator.DisplayInitials):
            case nameof(TransferCoordinator.LocalAddressText):
                RefreshHeader();
                break;
        }
    }

    private void OnUsersChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!MainThread.IsMainThread) { MainThread.BeginInvokeOnMainThread(RefreshLists); return; }
        RefreshLists();
    }

    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!MainThread.IsMainThread) { MainThread.BeginInvokeOnMainThread(RefreshLog); return; }
        RefreshLog();
    }

    // === Theme rebuild ======================================================

    private void BuildMainContent()
    {
        _theme = UiTheme.Resolve(AppSettings.LoadUiStyle(), AppSettings.LoadRetroScreen());
        var (top, bottom) = PlatformActions.GetSafeAreaInsets();
        _appliedInsets = (top, bottom);

        _stateDot = null;
        _stateBadgeLabel = null;
        _retroBadgeLabel = null;
        _percentLabel = null;

        BackgroundColor = _theme.Bg;
        _root.BackgroundColor = _theme.Bg;
        _root.Padding = new Thickness(0, top, 0, bottom);
        PlatformActions.SetSystemBarIcons(darkIcons: _theme.Screen == "paper");

        View content = _theme.Retro ? BuildRetroContent(_theme) : BuildCleanContent(_theme);
        _mainHost.Children.Clear();
        _mainHost.Add(content);

        RefreshHeader();
        RefreshState();
        RefreshLists();
        RefreshLog();
        RefreshLink();
    }

    private void RebuildTheme()
    {
        BuildMainContent();
        RefreshOverlay();
    }

    private void SetStyle(string style)
    {
        AppSettings.SaveUiStyle(style);
        RebuildTheme();
    }

    private void SetRetroScreen(string screen)
    {
        AppSettings.SaveRetroScreen(screen);
        RebuildTheme();
    }

    // === Refresh helpers (cheap, no rebuild) ================================

    private void RefreshHeader()
    {
        if (_chipNameLabel == null) return;
        _chipNameLabel.Text = _coordinator.DisplayName;
        _chipAddressLabel.Text = _coordinator.LocalAddressText;
        _chipInitialsLabel.Text = _coordinator.DisplayInitials;
    }

    private void RefreshState()
    {
        if (_statusTitleLabel == null) return;

        var c = _coordinator;
        var t = _theme;
        bool busy = c.IsBusy;

        _statusTitleLabel.Text = t.IsCrt ? (c.StatusText ?? string.Empty).ToUpperInvariant() : c.StatusText;
        _statusTitleLabel.TextColor = c.StatusKind switch
        {
            "Error" => t.Danger,
            "Success" => t.Retro ? t.Text : t.Success,
            _ => t.Text,
        };

        _statusSubLabel.Text = c.ProgressText ?? string.Empty;
        _statusSubLabel.IsVisible = !string.IsNullOrWhiteSpace(c.ProgressText);

        double progress = Math.Clamp(c.ProgressPercent, 0, 100);
        _meter.Value = progress;
        if (_percentLabel != null) _percentLabel.Text = $"{progress:0}%";

        _sendButton.IsVisible = !busy;
        _cancelButton.IsVisible = busy;
        _sendButton.Opacity = c.CanSend ? 1 : 0.5;
        _sendHintLabel.IsVisible = !busy && !c.CanSend;

        _turboBadge.IsVisible = c.TurboEnabled;
        _turboBadgeLabel.Text = t.IsCrt ? "TURBO ON" : t.Retro ? "TURBO:ON" : "TURBO";

        Color stateColor = c.StatusKind switch
        {
            "Working" => t.Accent,
            "Success" => t.Success,
            "Error" => t.Danger,
            _ => t.Muted,
        };

        if (_stateDot != null) _stateDot.BackgroundColor = stateColor;
        if (_stateBadgeLabel != null)
        {
            _stateBadgeLabel.Text = c.StatusKind switch
            {
                "Working" => "IN PROGRESS",
                "Success" => "COMPLETE",
                "Error" => "ATTENTION",
                _ => "READY",
            };
            _stateBadgeLabel.TextColor = stateColor;
        }
        if (_retroBadgeLabel != null)
        {
            _retroBadgeLabel.Text = t.IsCrt
                ? c.StatusKind switch
                {
                    "Working" => "LIVE",
                    "Success" => "DONE",
                    "Error" => "ERROR",
                    _ => "READY",
                }
                : c.StatusKind switch
                {
                    "Working" => "[ BUSY ]",
                    "Success" => "[ OK ]",
                    "Error" => "[ ERR ]",
                    _ => "[ IDLE ]",
                };
            _retroBadgeLabel.TextColor = stateColor;
        }

        var last = c.LastSavedFile;
        bool showLast = last != null;
        _lastReceivedHost.IsVisible = showLast;
        if (showLast && last != null)
        {
            _lastNameLabel.Text = last.FileName;
            _lastPathLabel.Text = last.DisplayPath;
        }

        PlatformActions.SetTransferActive(busy || c.HasIncomingRequest);
    }

    private void RefreshLists()
    {
        if (_devicesStack == null) return;

        var t = _theme;
        var c = _coordinator;

        _deviceCountLabel.Text = t.IsCrt
            ? (c.Users.Count == 0 ? "SCANNING" : $"{c.Users.Count} FOUND")
            : t.Retro
                ? (c.Users.Count == 0 ? "[ SCANNING... ]" : $"[ {c.Users.Count} FOUND ]")
                : (c.Users.Count == 0 ? "SEARCHING" : $"{c.Users.Count} NEARBY");

        _devicesStack.Children.Clear();
        foreach (var user in c.Users.ToList())
        {
            View row = t.Retro ? BuildRetroDeviceRow(t, user) : BuildCleanDeviceRow(t, user);
            _devicesStack.Add(row);
        }

        bool hasPeers = c.Users.Count > 0;
        _devicesStack.IsVisible = hasPeers;
        _emptyDevicesCard.IsVisible = !hasPeers;
    }

    private void RefreshLog()
    {
        if (_logStack == null) return;

        var t = _theme;
        _logStack.Children.Clear();
        int max = t.Retro ? 9 : 8;
        var items = _coordinator.RecentLogEntries.Take(max).ToList();

        if (items.Count == 0)
        {
            _logStack.Add(UiKit.Text(
                t.IsCrt ? "No activity yet." : t.Retro ? "> no activity yet_" : "Nothing yet. Transfers and discoveries will appear here.",
                t.IsCrt ? 10.5 : t.Retro ? 11.5 : 12, t.Muted, t.MonoFont));
            return;
        }

        foreach (string line in items)
        {
            bool error = line.Contains("[Error]", StringComparison.OrdinalIgnoreCase);
            bool warning = line.Contains("[Warning]", StringComparison.OrdinalIgnoreCase);

            if (t.Retro)
            {
                _logStack.Add(UiKit.Text(
                    t.IsCrt ? line : (t.Screen == "crt" ? "> " : "» ") + line,
                    t.IsCrt ? 10.5 : 11.5,
                    error ? t.Danger : warning ? t.Accent : t.LogText,
                    t.MonoFont,
                    maxLines: t.IsCrt ? 3 : 2,
                    lineBreak: LineBreakMode.TailTruncation));
            }
            else
            {
                var row = new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition(new GridLength(9)),
                        new ColumnDefinition(GridLength.Star),
                    },
                    ColumnSpacing = 2,
                };
                row.Add(new Border
                {
                    WidthRequest = 5,
                    HeightRequest = 5,
                    BackgroundColor = error ? t.Danger : warning ? t.Accent : t.Muted,
                    StrokeThickness = 0,
                    StrokeShape = UiKit.Rounded(3),
                    HorizontalOptions = LayoutOptions.Start,
                    VerticalOptions = LayoutOptions.Start,
                    Margin = new Thickness(0, 5, 0, 0),
                }, 0, 0);
                row.Add(UiKit.Text(line, 11.5, error ? t.Danger : t.LogText, t.MonoFont,
                    maxLines: 2, lineBreak: LineBreakMode.TailTruncation), 1, 0);
                _logStack.Add(row);
            }
        }
    }

    // === Link status chip ====================================================

    /// <summary>
    /// Builds the live Wi-Fi link chip inside the hero card (Clean and Paper LCD;
    /// Dot Matrix composes its own with the same fields). The chip is filled by
    /// <see cref="RefreshLink"/> and becomes a shortcut to hotspot settings on 2.4 GHz.
    /// </summary>
    private View BuildLinkPanel(UiTheme t)
    {
        _linkDot = new Border
        {
            WidthRequest = 7,
            HeightRequest = 7,
            BackgroundColor = t.Muted,
            StrokeThickness = 0,
            StrokeShape = UiKit.Rounded(4),
            VerticalOptions = LayoutOptions.Center,
        };
        _linkSummaryLabel = UiKit.Text(string.Empty, 10.5, t.Text, t.Retro ? t.MonoBoldFont : t.SemiFont,
            maxLines: 1, spacing: t.Retro ? 0.2 : 0.1, lineBreak: LineBreakMode.TailTruncation);
        _linkHintLabel = UiKit.Text(string.Empty, t.Retro ? 10 : 10.5, t.Muted, t.Retro ? t.MonoFont : t.BodyFont, maxLines: 3);
        var content = new VerticalStackLayout
        {
            Spacing = t.Retro ? 4 : 5,
            Children =
            {
                new HorizontalStackLayout { Spacing = 7, Children = { _linkDot, _linkSummaryLabel } },
                _linkHintLabel,
            },
        };
        var panel = new Border
        {
            BackgroundColor = t.PanelAlt,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = t.Retro ? 2 : 1,
            StrokeShape = t.Retro ? UiKit.Square() : UiKit.Rounded(14),
            Padding = t.Retro ? new Thickness(10, 8) : new Thickness(11, 9),
            Content = content,
            IsVisible = false,
        };
        _linkPanel = panel;
        UiKit.OnTap(panel, () => { if (_linkInfo?.Slow == true) OpenHotspotSettings(); });
        SemanticProperties.SetDescription(panel, "Link status");
        return panel;
    }

    /// <summary>Pushes the live link band / rate into the link chip. Cheap; safe to call often.</summary>
    private void RefreshLink()
    {
        if (_linkPanel == null) return;

        var info = PlatformActions.GetLinkInfo();
        _linkInfo = info;
        if (info == null)
        {
            _linkPanel.IsVisible = false;
            return;
        }

        var t = _theme;
        bool slow = info.Slow;
        Color statusColor = slow
            ? (t.IsCrt ? t.Accent : t.Danger)
            : info.Fast ? (t.IsCrt ? t.Text : t.Success) : t.Muted;

        _linkPanel.IsVisible = true;
        _linkPanel.Stroke = UiKit.Brush(slow ? statusColor : t.Stroke);
        if (_linkDot != null) _linkDot.BackgroundColor = statusColor;
        if (_linkSummaryLabel != null)
        {
            _linkSummaryLabel.Text = t.IsCrt ? info.Summary.ToUpperInvariant() : info.Summary;
            _linkSummaryLabel.TextColor = t.Text;
        }
        if (_linkHintLabel != null)
        {
            string hint = t.IsCrt ? info.Hint.ToUpperInvariant() : info.Hint;
            if (slow)
                hint += t.IsCrt ? "\nTAP TO OPEN HOTSPOT SETTINGS >" : t.Retro ? "\nTAP TO OPEN HOTSPOT SETTINGS >>" : "\nTap to open hotspot settings";
            _linkHintLabel.Text = hint;
            _linkHintLabel.TextColor = slow ? statusColor : t.Muted;
        }
    }

    private void OpenHotspotSettings() => PlatformActions.OpenHotspotSettings();

    private void ToggleDevice(LanTransfer.Models.User user)
    {
        _coordinator.SelectedUser = ReferenceEquals(_coordinator.SelectedUser, user) ? null : user;
    }

    // === Actions ============================================================

    private async void OnSendTapped()
    {
        if (_coordinator.IsBusy) return;
        if (_coordinator.SelectedUser == null)
        {
            await FlashHintAsync();
            return;
        }

        try
        {
            var picked = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Choose a file to send",
            });
            if (picked == null) return;

            string? path = await EnsureLocalFileAsync(picked);
            if (string.IsNullOrEmpty(path)) return;

            await _coordinator.SendFileAsync(path);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainPage] Send failed to start: {ex}");
        }
    }

    private static async Task<string?> EnsureLocalFileAsync(FileResult result)
    {
        // Android's FilePicker hands back a cached copy with a readable path; keep a
        // stream fallback for providers that only expose content URIs.
        if (!string.IsNullOrWhiteSpace(result.FullPath) && File.Exists(result.FullPath))
            return result.FullPath;

        string folder = Path.Combine(FileSystem.CacheDirectory, "outgoing");
        Directory.CreateDirectory(folder);
        string dest = Path.Combine(folder, Path.GetFileName(result.FileName));
        await using (var source = await result.OpenReadAsync())
        await using (var target = File.Create(dest))
        {
            await source.CopyToAsync(target, 1024 * 1024);
        }
        return dest;
    }

    private async Task FlashHintAsync()
    {
        try
        {
            _sendHintLabel.TextColor = _theme.Danger;
            await Task.Delay(900);
            _sendHintLabel.TextColor = _theme.Muted;
        }
        catch { /* page went away */ }
    }

    private void OnClearLogTapped() => _coordinator.ClearLog();

    private async void OnShareLastTapped()
    {
        var file = _coordinator.LastSavedFile;
        if (file == null) return;
        await PlatformActions.ShareFileAsync(file);
    }

    private async void OnOpenLastTapped()
    {
        var file = _coordinator.LastSavedFile;
        if (file == null) return;
        await PlatformActions.OpenFileAsync(file);
    }

    private void OnAcceptIncoming() => _coordinator.RespondToIncoming(true);

    private void OnDeclineIncoming() => _coordinator.RespondToIncoming(false);

    // === Settings ===========================================================

    private void OpenSettings()
    {
        _settingsNameText = _coordinator.DisplayName;
        _settingsScrollY = 0;
        _nameSaved = false;
        _settingsOpen = true;
        RefreshOverlay();
    }

    private void CloseSettings()
    {
        ApplySettingsName();
        _settingsOpen = false;
        RefreshOverlay();
    }

    private void ApplySettingsName()
    {
        if (_nameSaved) return;
        string candidate = (_settingsNameText ?? string.Empty).Trim();
        if (candidate.Length == 0) return;
        string normalized = TransferRules.NormalizeOwnDisplayName(candidate);
        if (!string.Equals(normalized, _coordinator.DisplayName, StringComparison.Ordinal))
            _coordinator.ChangeDisplayName(normalized);
        else
            AppSettings.SaveDisplayName(normalized);
        _settingsNameText = normalized;
        _nameSaved = true;
    }

    private void SaveSettingsName()
    {
        _nameSaved = false;
        ApplySettingsName();
        RefreshOverlay();
    }

    private void OnSettingsNameChanged(string? text)
    {
        _settingsNameText = text ?? string.Empty;
        _nameSaved = false;
    }

    private void ToggleTurboFromSettings()
    {
        _coordinator.TurboEnabled = !_coordinator.TurboEnabled;
        RefreshOverlay();
    }

    // === First-run name prompt =============================================

    private void SubmitNamePrompt()
    {
        string raw = (_nameDraft ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            _nameError = _theme.IsCrt ? "NAME CANNOT BE EMPTY" : _theme.Retro ? "! NAME CANNOT BE EMPTY" : "Enter a name first.";
            RefreshOverlay();
            return;
        }

        string normalized = TransferRules.NormalizeOwnDisplayName(raw);
        _coordinator.ChangeDisplayName(normalized);
        AppSettings.SaveDisplayName(normalized);
        _settingsNameText = normalized;
        _namePromptOpen = false;
        _nameError = null;
        RefreshHeader();
        RefreshOverlay();
    }
}
