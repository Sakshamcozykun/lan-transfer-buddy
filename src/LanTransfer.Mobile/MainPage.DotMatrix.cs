using LanTransfer.Mobile.Controls;
using LanTransfer.Mobile.Ui;
using LanTransfer.Models;

namespace LanTransfer.Mobile;

// Retro "Dot Matrix" screen (persisted under the legacy "crt" key): pure-black glass,
// off-white Doto dot-matrix display type, Space Mono labels and Signal Red accents.
// Nothing-phone inspired: sparse dot grid, rounded outlines, pill controls and red
// "live" dots instead of phosphor green, brackets and scanlines.
public sealed partial class MainPage
{
    private View BuildDotMatrixContent(UiTheme t)
    {
        var layer = new Grid();
        layer.Add(new RetroBackgroundView
        {
            Mode = "crt",
            InkColor = t.Text,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
        });

        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(18, 14, 18, 32),
            Spacing = 22,
        };
        stack.Add(BuildDotHeader(t));
        stack.Add(BuildDotHero(t));
        stack.Add(BuildDotDevices(t));
        stack.Add(BuildDotLastReceived(t));
        stack.Add(BuildDotActivity(t));
        stack.Add(UiKit.Text("LTB2  ·  MERKLE VERIFIED  ·  NO CLOUD", 8.5, t.Muted, t.MonoFont,
            TextAlignment.Center, maxLines: 1, spacing: 1.0));

        layer.Add(new ScrollView
        {
            BackgroundColor = Colors.Transparent,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = stack,
        });
        return layer;
    }

    // === Header ==============================================================

    private View BuildDotHeader(UiTheme t)
    {
        var mark = new Border
        {
            WidthRequest = 9,
            HeightRequest = 9,
            BackgroundColor = t.Accent,
            StrokeThickness = 0,
            StrokeShape = UiKit.Rounded(5),
            VerticalOptions = LayoutOptions.Center,
        };
        var titleRow = new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                mark,
                UiKit.Text("LAN TRANSFER", 18, t.Text, t.PixelFont, maxLines: 1, spacing: 0.2),
            },
        };
        var tagline = UiKit.Text("PRIVATE · LOCAL · VERIFIED", 8, t.Muted, t.MonoFont, maxLines: 1, spacing: 0.8);
        var brand = new VerticalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children = { titleRow, tagline },
        };

        _chipInitialsLabel = UiKit.Text(_coordinator.DisplayInitials, 16, t.AccentText, t.PixelFont, TextAlignment.Center, maxLines: 1);
        var avatar = new Border
        {
            WidthRequest = 34,
            HeightRequest = 34,
            BackgroundColor = t.Text,
            StrokeThickness = 0,
            StrokeShape = UiKit.Rounded(17),
            Content = _chipInitialsLabel,
            VerticalOptions = LayoutOptions.Center,
        };
        _chipNameLabel = UiKit.Text(_coordinator.DisplayName, 11.5, t.Text, t.MonoBoldFont, maxLines: 1, lineBreak: LineBreakMode.TailTruncation);
        _chipAddressLabel = UiKit.Text(_coordinator.LocalAddressText, 8.5, t.Muted, t.MonoFont, maxLines: 1, lineBreak: LineBreakMode.TailTruncation);
        var chipText = new VerticalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
            MaximumWidthRequest = 94,
            Children = { _chipNameLabel, _chipAddressLabel },
        };
        var chip = new Border
        {
            BackgroundColor = t.Panel,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(22),
            Padding = new Thickness(4, 4, 10, 4),
            Content = new HorizontalStackLayout { Spacing = 7, Children = { avatar, chipText } },
            VerticalOptions = LayoutOptions.Center,
        };
        SemanticProperties.SetDescription(chip, "Profile and settings");
        UiKit.OnTap(chip, OpenSettings);

        var top = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
        };
        top.Add(brand, 0, 0);
        top.Add(chip, 1, 0);

        var rule = new BoxView { HeightRequest = 1, Color = t.Stroke, Margin = new Thickness(0, 14, 0, 0) };
        var wrap = new VerticalStackLayout { Spacing = 0 };
        wrap.Add(top);
        wrap.Add(rule);
        return wrap;
    }

    // === Hero: status, dot-matrix title, dot meter, link chip, actions =======

    private View BuildDotHero(UiTheme t)
    {
        _retroBadgeLabel = UiKit.Text("READY", 9, t.Muted, t.MonoBoldFont, TextAlignment.End, maxLines: 1, spacing: 1.2);
        _turboBadgeLabel = UiKit.Text("TURBO ON", 8.5, t.Accent, t.MonoBoldFont, TextAlignment.Center, maxLines: 1, spacing: 0.8);
        _turboBadge = new Border
        {
            BackgroundColor = Colors.Transparent,
            Stroke = UiKit.Brush(t.Accent),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(999),
            Padding = new Thickness(8, 3),
            Content = _turboBadgeLabel,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.End,
            IsVisible = false,
        };

        var topRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
        };
        topRow.Add(UiKit.Text("STATUS", 9, t.Muted, t.MonoBoldFont, maxLines: 1, spacing: 1.6), 0, 0);
        topRow.Add(_turboBadge, 1, 0);
        topRow.Add(_retroBadgeLabel, 2, 0);

        _statusTitleLabel = UiKit.Text((_coordinator.StatusText ?? string.Empty).ToUpperInvariant(), 46, t.Text, t.PixelDisplayFont,
            maxLines: 3, lineHeight: 0.98);
        _statusSubLabel = UiKit.Text(string.Empty, 11, t.Muted, t.MonoFont, maxLines: 3);

        _meter = new SegmentedMeter
        {
            HeightRequest = 12,
            Value = _coordinator.ProgressPercent,
            TrackColor = t.Track,
            FillColorStart = t.Text,
            FillColorEnd = t.Text,
            SegmentCount = 20,
            SegmentGap = 5,
            SegmentCornerRadius = 6,
        };
        _percentLabel = UiKit.Text("0%", 22, t.Text, t.PixelDisplayFont, TextAlignment.End, maxLines: 1);
        var meterRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
        };
        meterRow.Add(_meter, 0, 0);
        meterRow.Add(_percentLabel, 1, 0);

        // Link chip: filled in by RefreshLink() from the live Android Wi-Fi link.
        _linkDot = new Border
        {
            WidthRequest = 7,
            HeightRequest = 7,
            BackgroundColor = t.Muted,
            StrokeThickness = 0,
            StrokeShape = UiKit.Rounded(4),
            VerticalOptions = LayoutOptions.Center,
        };
        _linkSummaryLabel = UiKit.Text(string.Empty, 9.5, t.Text, t.MonoBoldFont, maxLines: 1, spacing: 0.4, lineBreak: LineBreakMode.TailTruncation);
        _linkHintLabel = UiKit.Text(string.Empty, 9, t.Muted, t.MonoFont, maxLines: 3);
        var linkContent = new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                new HorizontalStackLayout { Spacing = 7, Children = { _linkDot, _linkSummaryLabel } },
                _linkHintLabel,
            },
        };
        var linkPanel = new Border
        {
            BackgroundColor = t.PanelAlt,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(14),
            Padding = new Thickness(11, 9),
            Content = linkContent,
            IsVisible = false,
        };
        _linkPanel = linkPanel;
        UiKit.OnTap(linkPanel, () => { if (_linkInfo?.Slow == true) OpenHotspotSettings(); });

        _sendButton = MakeDotButton(t, "SEND A FILE", OnSendTapped, primary: true);
        _cancelButton = MakeDotButton(t, "CANCEL TRANSFER", () => _coordinator.CancelActiveTransfer(), primary: false);
        _sendHintLabel = UiKit.Text("Select a nearby device to begin", 10, t.Muted, t.MonoFont, TextAlignment.Center, maxLines: 2);

        var content = new VerticalStackLayout { Spacing = 12 };
        content.Add(topRow);
        content.Add(_statusTitleLabel);
        content.Add(_statusSubLabel);
        content.Add(meterRow);
        content.Add(linkPanel);
        content.Add(_sendHintLabel);
        content.Add(_sendButton);
        content.Add(_cancelButton);

        return new Border
        {
            BackgroundColor = t.Panel,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(28),
            Padding = new Thickness(18, 16, 18, 18),
            Content = content,
        };
    }

    private static View MakeDotButton(UiTheme t, string text, Action onTap, bool primary)
    {
        var label = UiKit.Text(text, 13.5, primary ? t.ButtonText : t.Text, t.MonoBoldFont,
            TextAlignment.Center, maxLines: 1, spacing: 1.1);
        var button = new Border
        {
            BackgroundColor = primary ? t.ButtonBg : Colors.Transparent,
            Stroke = primary ? null : UiKit.Brush(t.Stroke),
            StrokeThickness = primary ? 0 : 1,
            StrokeShape = UiKit.Rounded(999),
            Padding = new Thickness(18, 14),
            Content = label,
            MinimumHeightRequest = 52,
            HorizontalOptions = LayoutOptions.Fill,
        };
        UiKit.OnTap(button, onTap);
        SemanticProperties.SetDescription(button, text);
        return button;
    }

    // === Nearby devices ======================================================

    private View BuildDotDevices(UiTheme t)
    {
        _deviceCountLabel = UiKit.Text("SCANNING", 9, t.Muted, t.MonoBoldFont, TextAlignment.End, maxLines: 1, spacing: 1.2);
        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
        };
        header.Add(UiKit.Text("NEARBY", 19, t.Text, t.PixelFont, maxLines: 1), 0, 0);
        header.Add(_deviceCountLabel, 1, 0);

        _devicesStack = new VerticalStackLayout { Spacing = 10 };
        _emptyDevicesCard = BuildDotEmptyDevices(t);

        var container = new VerticalStackLayout { Spacing = 12 };
        container.Add(header);
        container.Add(_devicesStack);
        container.Add(_emptyDevicesCard);
        return container;
    }

    private static View BuildDotEmptyDevices(UiTheme t)
    {
        var glyph = new PixelGlyphView
        {
            Pattern = "globe",
            RoundDots = true,
            PixelColor = t.Text,
            WidthRequest = 54,
            HeightRequest = 54,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
        };
        var text = new VerticalStackLayout { Spacing = 5, VerticalOptions = LayoutOptions.Center };
        text.Add(UiKit.Text("SCANNING FOR DEVICES", 12.5, t.Text, t.MonoBoldFont, maxLines: 1, spacing: 0.5));
        text.Add(UiKit.Text("Keep this app open on the other device. Both need the same Wi-Fi or hotspot.", 10.5, t.Muted, t.MonoFont));

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 14,
        };
        row.Add(glyph, 0, 0);
        row.Add(text, 1, 0);

        return new Border
        {
            BackgroundColor = t.Panel,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(24),
            Padding = new Thickness(16),
            Content = row,
        };
    }

    private View BuildDotMatrixDeviceRow(UiTheme t, User user)
    {
        bool selected = ReferenceEquals(_coordinator.SelectedUser, user);

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
        };
        row.Add(UiKit.Avatar(t, UiKit.Initials(user.Name), selected, 44, 18), 0, 0);

        var text = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
        text.Add(UiKit.Text(user.Name, 15, selected ? t.SelText : t.Text, t.MonoBoldFont, maxLines: 1, lineBreak: LineBreakMode.TailTruncation));
        text.Add(UiKit.Text($"{user.IpAddress}:{user.ListeningPort}", 10, t.Muted, t.MonoFont, maxLines: 1));
        row.Add(text, 1, 0);

        var ring = new Border
        {
            WidthRequest = 24,
            HeightRequest = 24,
            BackgroundColor = Colors.Transparent,
            Stroke = UiKit.Brush(selected ? t.Text : t.Stroke),
            StrokeThickness = selected ? 2 : 1,
            StrokeShape = UiKit.Rounded(12),
            VerticalOptions = LayoutOptions.Center,
        };
        if (selected)
        {
            ring.Content = new Border
            {
                WidthRequest = 10,
                HeightRequest = 10,
                BackgroundColor = t.Accent,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(5),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            };
        }
        row.Add(ring, 2, 0);

        var card = new Border
        {
            BackgroundColor = selected ? t.SelBg : t.Panel,
            Stroke = UiKit.Brush(selected ? t.SelStroke : t.Stroke),
            StrokeThickness = selected ? 1.5 : 1,
            StrokeShape = UiKit.Rounded(24),
            Padding = new Thickness(14, 12),
            Content = row,
        };
        var target = user;
        UiKit.OnTap(card, () => ToggleDevice(target));
        return card;
    }

    // === Last received =======================================================

    private View BuildDotLastReceived(UiTheme t)
    {
        _lastNameLabel = UiKit.Text(string.Empty, 23, t.Text, t.PixelFont, maxLines: 2, lineHeight: 1.0, lineBreak: LineBreakMode.TailTruncation);
        _lastPathLabel = UiKit.Text(string.Empty, 10, t.Muted, t.MonoFont, maxLines: 1, lineBreak: LineBreakMode.MiddleTruncation);

        var verifiedPill = new Border
        {
            BackgroundColor = Colors.Transparent,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(999),
            Padding = new Thickness(9, 4, 10, 4),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                Children =
                {
                    new Border
                    {
                        WidthRequest = 5,
                        HeightRequest = 5,
                        BackgroundColor = t.Accent,
                        StrokeThickness = 0,
                        StrokeShape = UiKit.Rounded(3),
                        VerticalOptions = LayoutOptions.Center,
                    },
                    UiKit.Text("VERIFIED", 8.5, t.Text, t.MonoBoldFont, maxLines: 1, spacing: 1.0),
                },
            },
        };
        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
        };
        header.Add(UiKit.Text("RECEIVED", 19, t.Text, t.PixelFont, maxLines: 1), 0, 0);
        header.Add(verifiedPill, 1, 0);

        var buttons = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 10,
        };
        buttons.Add(MakeDotButton(t, "SHARE", OnShareLastTapped, primary: true), 0, 0);
        buttons.Add(MakeDotButton(t, "OPEN", OnOpenLastTapped, primary: false), 1, 0);

        var cardContent = new VerticalStackLayout { Spacing = 10 };
        cardContent.Add(_lastNameLabel);
        cardContent.Add(_lastPathLabel);
        cardContent.Add(new VerticalStackLayout { Spacing = 0, Margin = new Thickness(0, 4, 0, 0), Children = { buttons } });

        var card = new Border
        {
            BackgroundColor = t.Panel,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(26),
            Padding = new Thickness(16),
            Content = cardContent,
        };

        _lastReceivedHost = new VerticalStackLayout { Spacing = 12, IsVisible = false };
        _lastReceivedHost.Add(header);
        _lastReceivedHost.Add(card);
        return _lastReceivedHost;
    }

    // === Activity log ========================================================

    private View BuildDotActivity(UiTheme t)
    {
        _logStack = new VerticalStackLayout { Spacing = 7 };

        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        header.Add(UiKit.Text("ACTIVITY", 19, t.Text, t.PixelFont, maxLines: 1), 0, 0);

        var clearHit = new Grid { Padding = new Thickness(10, 6), VerticalOptions = LayoutOptions.Center };
        clearHit.Add(UiKit.Text("CLEAR", 9.5, t.Muted, t.MonoBoldFont, TextAlignment.End, maxLines: 1, spacing: 1.1));
        UiKit.OnTap(clearHit, OnClearLogTapped);
        header.Add(clearHit, 1, 0);

        var card = new Border
        {
            BackgroundColor = t.LogBg,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(24),
            Padding = new Thickness(14),
            Content = _logStack,
        };

        var stack = new VerticalStackLayout { Spacing = 12 };
        stack.Add(header);
        stack.Add(card);
        return stack;
    }
}
