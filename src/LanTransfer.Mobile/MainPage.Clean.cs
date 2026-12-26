using LanTransfer.Mobile.Controls;
using LanTransfer.Mobile.Ui;
using LanTransfer.Models;

namespace LanTransfer.Mobile;

// Clean interface: plain dark surface, soft rounded cards, quiet accent.
public sealed partial class MainPage
{
    private View BuildCleanContent(UiTheme t)
    {
        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(20, 14, 20, 30),
            Spacing = 18,
        };

        stack.Add(BuildCleanHeader(t));
        stack.Add(BuildCleanHero(t));
        stack.Add(BuildCleanDevices(t));
        stack.Add(BuildCleanLastReceived(t));
        stack.Add(BuildCleanActivity(t));

        return new ScrollView
        {
            BackgroundColor = t.Bg,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = stack,
        };
    }

    private View BuildCleanHeader(UiTheme t)
    {
        _chipNameLabel = UiKit.Text(_coordinator.DisplayName, 14.5, t.Text, t.SemiFont, maxLines: 1, lineBreak: LineBreakMode.TailTruncation);
        _chipAddressLabel = UiKit.Text(_coordinator.LocalAddressText, 10.5, t.Muted, t.MonoFont, maxLines: 1);
        _chipInitialsLabel = UiKit.Text(_coordinator.DisplayInitials, 13, t.AccentText, t.LabelFont, TextAlignment.Center, maxLines: 1);

        var avatar = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            BackgroundColor = t.Accent,
            StrokeThickness = 0,
            StrokeShape = UiKit.Rounded(19),
            Content = _chipInitialsLabel,
            VerticalOptions = LayoutOptions.Center,
        };
        var chipText = new VerticalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
            MaximumWidthRequest = 132,
            Children = { _chipNameLabel, _chipAddressLabel },
        };
        var chip = new Border
        {
            BackgroundColor = t.Panel,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(23),
            Padding = new Thickness(6, 6, 14, 6),
            Content = new HorizontalStackLayout { Spacing = 9, Children = { avatar, chipText } },
        };
        SemanticProperties.SetDescription(chip, "Profile and settings");
        UiKit.OnTap(chip, OpenSettings);

        var brand = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                UiKit.Text("LAN TRANSFER BUDDY", 10.5, t.Muted, t.LabelFont, spacing: 2.0, maxLines: 1),
                UiKit.Text("Private transfers on Wi-Fi", 12.5, t.Text, t.BodyMediumFont, maxLines: 1, lineBreak: LineBreakMode.TailTruncation),
            },
        };

        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 10,
        };
        header.Add(brand, 0, 0);
        header.Add(chip, 1, 0);
        return header;
    }

    private View BuildCleanHero(UiTheme t)
    {
        _stateDot = new Border
        {
            WidthRequest = 8,
            HeightRequest = 8,
            BackgroundColor = t.Muted,
            StrokeThickness = 0,
            StrokeShape = UiKit.Rounded(4),
            VerticalOptions = LayoutOptions.Center,
        };
        _stateBadgeLabel = UiKit.Text("READY", 10, t.Muted, t.LabelFont, spacing: 1.5, maxLines: 1);

        _turboBadgeLabel = UiKit.Text("TURBO", 9.5, t.AccentText, t.LabelFont, TextAlignment.Center, maxLines: 1, spacing: 1.2);
        _turboBadge = new Border
        {
            BackgroundColor = t.Accent,
            StrokeThickness = 0,
            StrokeShape = UiKit.Rounded(10),
            Padding = new Thickness(9, 4),
            Content = _turboBadgeLabel,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.End,
            IsVisible = false,
        };

        var statusRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 7,
        };
        statusRow.Add(_stateDot, 0, 0);
        statusRow.Add(_stateBadgeLabel, 1, 0);
        statusRow.Add(_turboBadge, 2, 0);

        _statusTitleLabel = UiKit.Text(_coordinator.StatusText, 24, t.Text, t.DisplayFont, lineHeight: 1.12);
        _statusSubLabel = UiKit.Text(string.Empty, 13, t.Muted, t.BodyFont);

        _meter = new SegmentedMeter
        {
            HeightRequest = 12,
            Value = _coordinator.ProgressPercent,
            TrackColor = t.Track,
            FillColorStart = t.Accent,
            FillColorEnd = t.Accent2,
            SegmentCount = 26,
            SegmentGap = 3,
            SegmentCornerRadius = 6,
        };

        _sendButton = UiKit.PrimaryButton(t, "Send a file", OnSendTapped);
        _cancelButton = UiKit.SecondaryButton(t, "Cancel transfer", () => _coordinator.CancelActiveTransfer(), danger: true);
        _sendHintLabel = UiKit.Text("Pick a nearby device below to enable sending.", 12, t.Muted, t.BodyFont, TextAlignment.Center);

        var actions = new VerticalStackLayout
        {
            Spacing = 11,
            Margin = new Thickness(0, 4, 0, 0),
            Children = { _sendHintLabel, _sendButton, _cancelButton },
        };

        var content = new VerticalStackLayout { Spacing = 10 };
        content.Add(statusRow);
        content.Add(_statusTitleLabel);
        content.Add(_statusSubLabel);
        content.Add(new VerticalStackLayout { Spacing = 0, Margin = new Thickness(0, 4, 0, 0), Children = { _meter } });
        content.Add(BuildLinkPanel(t));
        content.Add(actions);

        return new Border
        {
            BackgroundColor = t.Panel,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(28),
            Padding = new Thickness(20, 18, 20, 20),
            Content = content,
        };
    }

    private View BuildCleanDevices(UiTheme t)
    {
        _deviceCountLabel = UiKit.Text("SEARCHING", 9.5, t.Muted, t.LabelFont, spacing: 1.3, maxLines: 1);

        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        header.Add(UiKit.Text("Nearby devices", 18, t.Text, t.TitleFont), 0, 0);
        header.Add(new Border
        {
            BackgroundColor = t.PanelAlt,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(10),
            Padding = new Thickness(9, 4),
            Content = _deviceCountLabel,
            VerticalOptions = LayoutOptions.Center,
        }, 1, 0);

        _devicesStack = new VerticalStackLayout { Spacing = 10 };
        _emptyDevicesCard = BuildCleanEmptyDevices(t);

        var container = new VerticalStackLayout { Spacing = 10 };
        container.Add(header);
        container.Add(_devicesStack);
        container.Add(_emptyDevicesCard);
        return container;
    }

    private static View BuildCleanEmptyDevices(UiTheme t)
    {
        var content = new VerticalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.Center };
        content.Add(new ActivityIndicator
        {
            IsRunning = true,
            Color = t.Accent,
            WidthRequest = 26,
            HeightRequest = 26,
            HorizontalOptions = LayoutOptions.Center,
        });
        content.Add(UiKit.Text("Looking for devices...", 15, t.Text, t.SemiFont, TextAlignment.Center));
        content.Add(UiKit.Text(
            "Keep LAN Transfer Buddy open on the other device and make sure both are on the same Wi-Fi.",
            12.5, t.Muted, t.BodyFont, TextAlignment.Center));

        return new Border
        {
            BackgroundColor = t.PanelAlt,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(22),
            Padding = new Thickness(20, 22),
            Content = content,
        };
    }

    private View BuildCleanDeviceRow(UiTheme t, User user)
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
        row.Add(UiKit.Avatar(t, UiKit.Initials(user.Name), selected, 44, 14), 0, 0);

        var text = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
        text.Add(UiKit.Text(user.Name, 15.5, t.Text, t.SemiFont, maxLines: 1, lineBreak: LineBreakMode.TailTruncation));
        text.Add(UiKit.Text($"{user.IpAddress}:{user.ListeningPort}", 11.5, t.Muted, t.MonoFont, maxLines: 1));
        row.Add(text, 1, 0);

        var radio = new Grid { WidthRequest = 22, HeightRequest = 22, VerticalOptions = LayoutOptions.Center };
        radio.Add(new Border
        {
            WidthRequest = 22,
            HeightRequest = 22,
            BackgroundColor = Colors.Transparent,
            Stroke = UiKit.Brush(selected ? t.Accent : t.Stroke),
            StrokeThickness = selected ? 2 : 1.5,
            StrokeShape = UiKit.Rounded(11),
        });
        if (selected)
        {
            radio.Add(new Border
            {
                WidthRequest = 10,
                HeightRequest = 10,
                BackgroundColor = t.Accent,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(5),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            });
        }
        row.Add(radio, 2, 0);

        var card = new Border
        {
            BackgroundColor = selected ? t.SelBg : t.Panel,
            Stroke = UiKit.Brush(selected ? t.SelStroke : t.Stroke),
            StrokeThickness = selected ? 1.5 : 1,
            StrokeShape = UiKit.Rounded(20),
            Padding = new Thickness(14, 12),
            Content = row,
        };
        var target = user;
        UiKit.OnTap(card, () => ToggleDevice(target));
        return card;
    }

    private View BuildCleanLastReceived(UiTheme t)
    {
        _lastNameLabel = UiKit.Text(string.Empty, 15, t.Text, t.SemiFont, maxLines: 1, lineBreak: LineBreakMode.MiddleTruncation);
        _lastPathLabel = UiKit.Text(string.Empty, 11.5, t.Muted, t.MonoFont, maxLines: 1, lineBreak: LineBreakMode.MiddleTruncation);

        var icon = new Border
        {
            WidthRequest = 44,
            HeightRequest = 44,
            BackgroundColor = t.PanelAlt,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(14),
            VerticalOptions = LayoutOptions.Center,
            Content = UiKit.Text("↓", 20, t.Accent, t.TitleFont, TextAlignment.Center),
        };
        var fileRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 12,
        };
        fileRow.Add(icon, 0, 0);
        fileRow.Add(new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { _lastNameLabel, _lastPathLabel },
        }, 1, 0);

        var buttons = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 10,
        };
        buttons.Add(UiKit.PrimaryButton(t, "Share", OnShareLastTapped, compact: true), 0, 0);
        buttons.Add(UiKit.SecondaryButton(t, "Open", OnOpenLastTapped, compact: true), 1, 0);

        var content = new VerticalStackLayout { Spacing = 12 };
        content.Add(fileRow);
        content.Add(buttons);

        _lastReceivedHost = new VerticalStackLayout { Spacing = 10, IsVisible = false };
        _lastReceivedHost.Add(UiKit.Text("Just received", 18, t.Text, t.TitleFont));
        _lastReceivedHost.Add(UiKit.Card(t, content, t.Panel, new Thickness(14), t.Stroke, 1));
        return _lastReceivedHost;
    }

    private View BuildCleanActivity(UiTheme t)
    {
        _logStack = new VerticalStackLayout { Spacing = 8 };

        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        header.Add(UiKit.Text("Activity", 18, t.Text, t.TitleFont), 0, 0);

        var clearHit = new Grid { Padding = new Thickness(10, 6), VerticalOptions = LayoutOptions.Center };
        clearHit.Add(UiKit.Text("Clear", 13.5, t.Accent, t.SemiFont, TextAlignment.End));
        UiKit.OnTap(clearHit, OnClearLogTapped);
        header.Add(clearHit, 1, 0);

        var card = new Border
        {
            BackgroundColor = t.LogBg,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 1,
            StrokeShape = UiKit.Rounded(22),
            Padding = new Thickness(16),
            Content = _logStack,
        };

        var stack = new VerticalStackLayout { Spacing = 10 };
        stack.Add(header);
        stack.Add(card);
        return stack;
    }
}
