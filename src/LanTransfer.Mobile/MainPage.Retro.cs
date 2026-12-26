using LanTransfer.Mobile.Controls;
using LanTransfer.Mobile.Ui;
using LanTransfer.Models;

namespace LanTransfer.Mobile;

// Retro interface: "Paper LCD" (beige dot-matrix handheld) and Retro "Dot Matrix"
// (Nothing-style black glass, Doto/space mono type, Signal Red accents; persisted
// under the legacy "crt" screen key). Shared composition, different tokens and copy.
public sealed partial class MainPage
{
    private View BuildRetroContent(UiTheme t)
    {
        if (t.IsCrt) return BuildDotMatrixContent(t);

        bool crt = t.Screen == "crt";

        var layer = new Grid();
        layer.Add(new RetroBackgroundView
        {
            Mode = crt ? "crt" : "paper",
            InkColor = t.Text,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
        });

        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(16, 12, 16, 30),
            Spacing = 18,
        };
        stack.Add(BuildRetroHeader(t));
        stack.Add(BuildRetroHero(t));
        stack.Add(BuildRetroDevices(t));
        stack.Add(BuildRetroLastReceived(t));
        stack.Add(BuildRetroActivity(t));
        if (crt)
        {
            stack.Add(UiKit.Text("LTB2 // MERKLE VERIFIED // NO CLOUD", 7.5, t.Muted, t.PixelFont,
                TextAlignment.Center, maxLines: 1, spacing: 0.3));
        }

        layer.Add(new ScrollView
        {
            BackgroundColor = Colors.Transparent,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = stack,
        });
        return layer;
    }

    private View BuildRetroHeader(UiTheme t)
    {
        bool crt = t.Screen == "crt";

        var title = UiKit.Text("LAN TRANSFER", 10.5, t.Text, t.PixelFont, maxLines: 1, spacing: 0.2);
        var tagline = UiKit.Text(
            crt ? "> LTB//BUDDY v2.3 :: FILE COURIER" : "HANDHELD FILE COURIER ~ v2.3",
            10, t.Muted, t.MonoBoldFont, maxLines: 1, lineBreak: LineBreakMode.TailTruncation);

        _chipInitialsLabel = UiKit.Text(_coordinator.DisplayInitials, 17, t.Text, t.MonoBoldFont, TextAlignment.Center, maxLines: 1);
        var avatar = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            BackgroundColor = t.PanelAlt,
            Stroke = UiKit.Brush(t.Text),
            StrokeThickness = 2,
            StrokeShape = UiKit.Square(),
            Content = _chipInitialsLabel,
            VerticalOptions = LayoutOptions.Center,
        };
        _chipNameLabel = UiKit.Text(_coordinator.DisplayName, 12.5, t.Text, t.MonoBoldFont, maxLines: 1, lineBreak: LineBreakMode.TailTruncation);
        _chipAddressLabel = UiKit.Text(_coordinator.LocalAddressText, 9.5, t.Muted, t.MonoFont, maxLines: 1, lineBreak: LineBreakMode.TailTruncation);
        var edit = UiKit.Text(crt ? "> EDIT" : "EDIT >>", 9.5, t.Accent, t.MonoBoldFont, maxLines: 1, spacing: 0.4);
        var chipText = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            MaximumWidthRequest = 116,
            Children = { _chipNameLabel, _chipAddressLabel, edit },
        };
        var chip = new Border
        {
            BackgroundColor = t.Panel,
            Stroke = UiKit.Brush(t.Text),
            StrokeThickness = 2,
            StrokeShape = UiKit.Square(),
            Padding = new Thickness(5),
            Content = new HorizontalStackLayout { Spacing = 7, Children = { avatar, chipText } },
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
        top.Add(new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { title, tagline } }, 0, 0);
        top.Add(chip, 1, 0);

        var rule = new VerticalStackLayout
        {
            Spacing = 3,
            Margin = new Thickness(0, 12, 0, 0),
            Children =
            {
                new BoxView { HeightRequest = 2, Color = t.Text },
                new BoxView { HeightRequest = 1, Color = t.Muted, Opacity = 0.7 },
            },
        };

        var wrap = new VerticalStackLayout { Spacing = 0 };
        wrap.Add(top);
        wrap.Add(rule);
        return wrap;
    }

    private View BuildRetroHero(UiTheme t)
    {
        bool crt = t.Screen == "crt";

        _retroBadgeLabel = UiKit.Text("[ IDLE ]", 10.5, t.Muted, t.MonoBoldFont, TextAlignment.End, maxLines: 1);
        _turboBadgeLabel = UiKit.Text("TURBO:ON", 9.5, t.Accent, t.MonoBoldFont, TextAlignment.Center, maxLines: 1, spacing: 0.3);
        _turboBadge = new Border
        {
            BackgroundColor = Colors.Transparent,
            Stroke = UiKit.Brush(t.Accent),
            StrokeThickness = 1.5,
            StrokeShape = UiKit.Square(),
            Padding = new Thickness(6, 2),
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
        topRow.Add(UiKit.Text(crt ? ":: SYSTEM STATUS" : "SYSTEM STATUS", 8, t.Muted, t.PixelFont, maxLines: 1, spacing: 0.3), 0, 0);
        topRow.Add(_turboBadge, 1, 0);
        topRow.Add(_retroBadgeLabel, 2, 0);

        _statusTitleLabel = UiKit.Text(_coordinator.StatusText, 38, t.Text, t.PixelDisplayFont, lineHeight: 0.92);
        _statusSubLabel = UiKit.Text(string.Empty, 11.5, t.Muted, t.MonoFont);

        _meter = new SegmentedMeter
        {
            HeightRequest = 18,
            Value = _coordinator.ProgressPercent,
            TrackColor = t.Track,
            FillColorStart = t.Text,
            FillColorEnd = t.Accent2,
            SegmentCount = 24,
            SegmentGap = 2,
            SegmentCornerRadius = 0,
        };
        _percentLabel = UiKit.Text("0%", 13, t.Text, t.MonoBoldFont, TextAlignment.End, maxLines: 1, spacing: 0.5);
        var meterRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 10,
        };
        meterRow.Add(_meter, 0, 0);
        meterRow.Add(_percentLabel, 1, 0);

        _sendButton = MakeRetroButton(t, crt ? "> SEND A FILE" : "SEND A FILE >>", OnSendTapped, primary: true);
        _cancelButton = MakeRetroButton(t, crt ? "> ABORT TRANSFER" : "CANCEL TRANSFER", () => _coordinator.CancelActiveTransfer(), primary: false);
        _sendHintLabel = UiKit.Text(
            crt ? "> select a target below to begin_" : "SELECT A TARGET BELOW TO SEND_",
            10.5, t.Muted, t.MonoBoldFont, TextAlignment.Center, maxLines: 1);

        var content = new VerticalStackLayout { Spacing = 9 };
        content.Add(topRow);
        content.Add(_statusTitleLabel);
        content.Add(_statusSubLabel);
        content.Add(meterRow);
        content.Add(BuildLinkPanel(t));
        content.Add(_sendHintLabel);
        content.Add(_sendButton);
        content.Add(_cancelButton);

        return UiKit.BlockPanel(t, content, t.Panel, new Thickness(16));
    }

    private View BuildRetroDevices(UiTheme t)
    {
        _deviceCountLabel = UiKit.Text("[ SCANNING... ]", 10, t.Muted, t.MonoBoldFont, TextAlignment.End, maxLines: 1);

        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
        };
        header.Add(UiKit.Text("NEARBY DEVICES", 9.5, t.Text, t.PixelFont, maxLines: 1, spacing: 0.2), 0, 0);
        header.Add(_deviceCountLabel, 1, 0);

        _devicesStack = new VerticalStackLayout { Spacing = 10 };
        _emptyDevicesCard = BuildRetroEmptyDevices(t);

        var container = new VerticalStackLayout { Spacing = 10 };
        container.Add(header);
        container.Add(_devicesStack);
        container.Add(_emptyDevicesCard);
        return container;
    }

    private static View BuildRetroEmptyDevices(UiTheme t)
    {
        bool crt = t.Screen == "crt";
        var content = new VerticalStackLayout { Spacing = 6 };
        content.Add(UiKit.Text(crt ? "> SCANNING FOR DEVICES_" : "SCANNING FOR DEVICES_", 12, t.Accent, t.MonoBoldFont, maxLines: 1));
        content.Add(UiKit.Text(
            crt
                ? "> listening on UDP broadcast ... waiting for another device on this Wi-Fi"
                : "Listening for nearby devices on this Wi-Fi. Open LAN Transfer Buddy on the other device.",
            10.5, t.Muted, t.MonoFont));

        return new Border
        {
            BackgroundColor = t.PanelAlt,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 2,
            StrokeShape = UiKit.Square(),
            Padding = new Thickness(14),
            Content = content,
        };
    }

    private View BuildRetroDeviceRow(UiTheme t, User user)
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
            ColumnSpacing = 11,
        };
        row.Add(UiKit.Avatar(t, UiKit.Initials(user.Name), selected, 40, 15), 0, 0);

        var text = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
        text.Add(UiKit.Text(user.Name, 14.5, selected ? t.SelText : t.Text, t.MonoBoldFont, maxLines: 1, lineBreak: LineBreakMode.TailTruncation));
        text.Add(UiKit.Text($"{user.IpAddress}:{user.ListeningPort}", 10.5, t.Muted, t.MonoFont, maxLines: 1));
        row.Add(text, 1, 0);

        row.Add(UiKit.Text(selected ? "[x]" : "[ ]", 16, selected ? t.Accent : t.Muted, t.MonoBoldFont, TextAlignment.End, maxLines: 1), 2, 0);

        var card = new Border
        {
            BackgroundColor = selected ? t.SelBg : t.Panel,
            Stroke = UiKit.Brush(selected ? t.SelStroke : t.Stroke),
            StrokeThickness = selected ? 3 : 1.5,
            StrokeShape = UiKit.Square(),
            Padding = new Thickness(11, 10),
            Content = row,
        };
        var target = user;
        UiKit.OnTap(card, () => ToggleDevice(target));
        return card;
    }

    private View BuildRetroLastReceived(UiTheme t)
    {
        bool crt = t.Screen == "crt";

        _lastNameLabel = UiKit.Text(string.Empty, 31, t.Text, t.PixelDisplayFont, maxLines: 2, lineHeight: 0.92, lineBreak: LineBreakMode.TailTruncation);
        _lastPathLabel = UiKit.Text(string.Empty, 10.5, t.Muted, t.MonoFont, maxLines: 1, lineBreak: LineBreakMode.MiddleTruncation);

        var buttons = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 10,
        };
        buttons.Add(MakeRetroButton(t, crt ? "> SHARE" : "SHARE >>", OnShareLastTapped, primary: true), 0, 0);
        buttons.Add(MakeRetroButton(t, crt ? "> OPEN" : "OPEN", OnOpenLastTapped, primary: false), 1, 0);

        var content = new VerticalStackLayout { Spacing = 8 };
        content.Add(UiKit.Text(crt ? "RECEIVED // VERIFIED" : "RECEIVED + VERIFIED", 9, t.Muted, t.PixelFont, maxLines: 1));
        content.Add(_lastNameLabel);
        content.Add(_lastPathLabel);
        content.Add(new VerticalStackLayout { Spacing = 0, Margin = new Thickness(0, 5, 0, 0), Children = { buttons } });

        _lastReceivedHost = new VerticalStackLayout { Spacing = 0, IsVisible = false };
        _lastReceivedHost.Add(UiKit.BlockPanel(t, content, t.Panel, new Thickness(14)));
        return _lastReceivedHost;
    }

    private View BuildRetroActivity(UiTheme t)
    {
        _logStack = new VerticalStackLayout { Spacing = 5 };

        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        header.Add(UiKit.Text("ACTIVITY LOG", 9.5, t.Text, t.PixelFont, maxLines: 1), 0, 0);

        var clearHit = new Grid { Padding = new Thickness(10, 4), VerticalOptions = LayoutOptions.Center };
        clearHit.Add(UiKit.Text("[ CLEAR ]", 10.5, t.Accent, t.MonoBoldFont, TextAlignment.End, maxLines: 1));
        UiKit.OnTap(clearHit, OnClearLogTapped);
        header.Add(clearHit, 1, 0);

        var card = new Border
        {
            BackgroundColor = t.LogBg,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = 2,
            StrokeShape = UiKit.Square(),
            Padding = new Thickness(13),
            Content = _logStack,
        };

        var stack = new VerticalStackLayout { Spacing = 10 };
        stack.Add(header);
        stack.Add(card);
        return stack;
    }

    private static View MakeRetroButton(UiTheme t, string text, Action onTap, bool primary)
    {
        var label = UiKit.Text(text, 13, primary ? t.ButtonText : t.Text, t.MonoBoldFont,
            TextAlignment.Center, maxLines: 1, spacing: 0.7);
        var button = new Border
        {
            BackgroundColor = primary ? t.ButtonBg : Colors.Transparent,
            Stroke = UiKit.Brush(primary ? t.Stroke : t.Text),
            StrokeThickness = 2,
            StrokeShape = UiKit.Square(),
            Padding = new Thickness(10, 13),
            Content = label,
            MinimumHeightRequest = 46,
            HorizontalOptions = LayoutOptions.Fill,
        };
        UiKit.OnTap(button, onTap);
        SemanticProperties.SetDescription(button, text);
        return button;
    }
}
