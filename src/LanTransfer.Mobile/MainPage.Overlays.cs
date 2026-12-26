using LanTransfer.App;
using LanTransfer.Mobile.Controls;
using LanTransfer.Mobile.Services;
using LanTransfer.Mobile.Ui;
using LanTransfer.Utils;
using Microsoft.Maui.Controls.Shapes;

namespace LanTransfer.Mobile;

// Bottom sheet for incoming offers, full-screen settings, and the first-run name prompt.
// Clean keeps its soft rounded sheets; Retro "Paper LCD" keeps the beige block-shadow
// panels; Retro "Dot Matrix" (persisted as the "crt" screen) gets black glass, Doto
// display type, pill controls and Signal-red live accents.
public sealed partial class MainPage
{
    private void RefreshOverlay()
    {
        _overlayHost.Children.Clear();
        _settingsScroll = null;

        View? overlay = null;
        if (_coordinator.IncomingRequest is { } offer)
            overlay = BuildIncomingSheet(_theme, offer);
        else if (_settingsOpen)
            overlay = BuildSettingsSheet(_theme);
        else if (_namePromptOpen)
            overlay = BuildNamePrompt(_theme);

        if (overlay == null)
        {
            _overlayHost.IsVisible = false;
            return;
        }

        _overlayHost.IsVisible = true;
        _overlayHost.Add(overlay);

        // Keep the settings sheet where the user was after a toggle rebuild.
        if (_settingsOpen && _settingsScroll != null && _settingsScrollY > 0)
        {
            var scroll = _settingsScroll;
            double y = _settingsScrollY;
            Dispatcher.Dispatch(() =>
            {
                try { _ = scroll.ScrollToAsync(0, y, false); }
                catch { /* layout not ready */ }
            });
        }
    }

    // === Incoming offer sheet ==============================================

    private View BuildIncomingSheet(UiTheme t, IncomingTransferInfo offer)
    {
        var root = new Grid { BackgroundColor = t.Scrim };
        root.GestureRecognizers.Add(new TapGestureRecognizer()); // swallow taps behind the sheet

        string declineText = t.IsCrt ? "DECLINE" : t.Retro ? "DECLINE" : "Decline";
        string acceptText = t.IsCrt ? "ACCEPT" : t.Retro ? "ACCEPT >>" : "Accept";

        var buttons = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 10,
        };
        buttons.Add(UiKit.SecondaryButton(t, declineText, OnDeclineIncoming), 0, 0);
        buttons.Add(UiKit.PrimaryButton(t, acceptText, OnAcceptIncoming), 1, 0);

        var content = new VerticalStackLayout { Spacing = 12 };

        if (t.IsCrt)
        {
            content.Add(new Border
            {
                WidthRequest = 40,
                HeightRequest = 4,
                BackgroundColor = t.Stroke,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(2),
                HorizontalOptions = LayoutOptions.Center,
            });
            content.Add(UiKit.Text("INCOMING FILE", 10, t.Muted, t.MonoBoldFont, TextAlignment.Center, maxLines: 1, spacing: 1.8));
            content.Add(UiKit.Text(offer.FileName, 34, t.Text, t.PixelDisplayFont, TextAlignment.Center,
                maxLines: 3, lineHeight: 0.95, lineBreak: LineBreakMode.CharacterWrap));
            content.Add(UiKit.Text($"{offer.SenderName} wants to send this file to you.", 11.5, t.Muted, t.MonoFont, TextAlignment.Center));

            var info = new VerticalStackLayout { Spacing = 10 };
            info.Add(RetroKeyValue(t, "SIZE", offer.FileSizeText));
            info.Add(RetroKeyValue(t, "SAVES TO", MobileReceivedFileStore.DisplayLocationText));
            if (offer.IsResume && !string.IsNullOrEmpty(offer.ResumeText))
                info.Add(UiKit.Text(offer.ResumeText, 10.5, t.Accent, t.MonoFont));

            content.Add(new Border
            {
                BackgroundColor = t.PanelAlt,
                Stroke = UiKit.Brush(t.Stroke),
                StrokeThickness = 1,
                StrokeShape = UiKit.Rounded(18),
                Padding = new Thickness(14, 12),
                Content = info,
            });
        }
        else if (t.Retro)
        {
            content.Add(new BoxView { HeightRequest = 2, WidthRequest = 44, Color = t.Stroke, HorizontalOptions = LayoutOptions.Center });
            content.Add(UiKit.Text("** INCOMING FILE **", 10.5, t.Accent, t.MonoBoldFont,
                TextAlignment.Center, maxLines: 1, spacing: 0.5));
            content.Add(UiKit.Text(offer.FileName, 36, t.Text, t.PixelDisplayFont, TextAlignment.Center,
                maxLines: 3, lineHeight: 0.92, lineBreak: LineBreakMode.CharacterWrap));
            content.Add(UiKit.Text(
                $"{offer.SenderName} wants to send you a file",
                12, t.Muted, t.MonoFont, TextAlignment.Center));
            content.Add(UiKit.Text(new string('-', 26), 10, t.Stroke, t.MonoFont, TextAlignment.Center, maxLines: 1));
            content.Add(RetroKeyValue(t, "SIZE", offer.FileSizeText));
            content.Add(RetroKeyValue(t, "SAVES TO", MobileReceivedFileStore.DisplayLocationText));
            if (offer.IsResume && !string.IsNullOrEmpty(offer.ResumeText))
                content.Add(UiKit.Text("» " + offer.ResumeText, 10.5, t.Accent, t.MonoFont));
        }
        else
        {
            content.Add(new Border
            {
                WidthRequest = 40,
                HeightRequest = 4,
                BackgroundColor = t.Stroke,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(2),
                HorizontalOptions = LayoutOptions.Center,
            });
            content.Add(UiKit.Text("INCOMING FILE", 10.5, t.Accent, t.LabelFont, maxLines: 1, spacing: 2.0));
            content.Add(UiKit.Text(offer.FileName, 23, t.Text, t.TitleFont, maxLines: 3, lineHeight: 1.1, lineBreak: LineBreakMode.CharacterWrap));
            content.Add(UiKit.Text($"{offer.SenderName} wants to send this file to you.", 13.5, t.Muted, t.BodyFont));

            var info = new VerticalStackLayout { Spacing = 8 };
            info.Add(CleanKeyValue(t, "Size", offer.FileSizeText));
            info.Add(CleanKeyValue(t, "Saves to", MobileReceivedFileStore.DisplayLocationText));
            if (offer.IsResume && !string.IsNullOrEmpty(offer.ResumeText))
                info.Add(UiKit.Text(offer.ResumeText, 12, t.Accent, t.BodyFont));

            content.Add(new Border
            {
                BackgroundColor = t.PanelAlt,
                Stroke = UiKit.Brush(t.Stroke),
                StrokeThickness = 1,
                StrokeShape = UiKit.Rounded(16),
                Padding = new Thickness(14, 12),
                Content = info,
            });
        }

        content.Add(new VerticalStackLayout { Spacing = 0, Margin = new Thickness(0, 4, 0, 0), Children = { buttons } });

        View sheet;
        if (t.IsCrt)
        {
            sheet = new Border
            {
                BackgroundColor = t.Panel,
                Stroke = UiKit.Brush(t.Stroke),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(30, 30, 0, 0) },
                Padding = new Thickness(22, 12, 22, 26),
                Content = content,
            };
        }
        else if (t.Retro)
        {
            sheet = UiKit.BlockPanel(t, content, t.Panel, new Thickness(16, 14, 16, 18), 2);
        }
        else
        {
            sheet = new Border
            {
                BackgroundColor = t.Panel,
                Stroke = UiKit.Brush(t.Stroke),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(30, 30, 0, 0) },
                Padding = new Thickness(22, 12, 22, 26),
                Content = content,
            };
        }

        var holder = new Grid
        {
            VerticalOptions = LayoutOptions.End,
            HorizontalOptions = LayoutOptions.Fill,
            MaximumWidthRequest = 600,
            Padding = t.IsCrt ? new Thickness(0) : t.Retro ? new Thickness(12, 0, 12, 14) : new Thickness(0),
        };
        holder.Add(sheet);
        root.Add(holder);
        return root;
    }

    private static View RetroKeyValue(UiTheme t, string key, string value)
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(t.IsCrt ? 86 : 78)),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = t.IsCrt ? 10 : 8,
        };
        if (t.IsCrt)
        {
            grid.Add(UiKit.Text(key, 9.5, t.Muted, t.MonoBoldFont, maxLines: 1, spacing: 0.6), 0, 0);
            grid.Add(UiKit.Text(value, 11, t.Text, t.MonoFont, maxLines: 2, lineBreak: LineBreakMode.CharacterWrap), 1, 0);
        }
        else
        {
            grid.Add(UiKit.Text(key, 10.5, t.Muted, t.MonoBoldFont, maxLines: 1), 0, 0);
            grid.Add(UiKit.Text(value, 11, t.Text, t.MonoFont, maxLines: 2, lineBreak: LineBreakMode.CharacterWrap), 1, 0);
        }
        return grid;
    }

    private static View CleanKeyValue(UiTheme t, string key, string value)
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 14,
        };
        grid.Add(UiKit.Text(key, 12.5, t.Muted, t.MediumFont, maxLines: 1), 0, 0);
        grid.Add(UiKit.Text(value, 12.5, t.Text, t.SemiFont, TextAlignment.End, maxLines: 2, lineBreak: LineBreakMode.TailTruncation), 1, 0);
        return grid;
    }

    // === Settings sheet ====================================================

    private View BuildSettingsSheet(UiTheme t)
    {
        double horizontal = t.Retro ? (t.IsCrt ? 20 : 16) : 20;
        var content = new VerticalStackLayout
        {
            Spacing = 18,
            Padding = new Thickness(horizontal, 16, horizontal, 30),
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
        header.Add(UiKit.Text(
            t.Retro ? "SETTINGS" : "Settings",
            t.IsCrt ? 26 : t.Retro ? 14 : 26,
            t.Text,
            t.IsCrt ? t.PixelDisplayFont : t.Retro ? t.PixelFont : t.TitleFont,
            maxLines: 1), 0, 0);
        header.Add(UiKit.SecondaryButton(t, t.Retro ? "CLOSE" : "Done", CloseSettings, compact: true), 1, 0);
        content.Add(header);

        content.Add(BuildSettingsNameSection(t));
        content.Add(BuildSettingsInterfaceSection(t));
        content.Add(BuildSettingsTurboSection(t));
        content.Add(BuildSettingsConnectionSection(t));
        content.Add(BuildSettingsStorageSection(t));

        content.Add(UiKit.PrimaryButton(t, t.IsCrt ? "DONE" : t.Retro ? "DONE >>" : "Done", CloseSettings));

        content.Add(UiKit.Text(
            t.IsCrt
                ? "LAN TRANSFER BUDDY 2.3  /  LTB2 PROTOCOL"
                : t.Retro ? "LTB//BUDDY MOBILE 2.3 :: LTB2 PROTOCOL" : "LAN Transfer Buddy 2.3  ·  LTB2 protocol",
            t.IsCrt ? 8.5 : t.Retro ? 8 : 11.5,
            t.Muted,
            t.Retro ? (t.IsCrt ? t.MonoFont : t.PixelFont) : t.MediumFont,
            TextAlignment.Center,
            maxLines: 1,
            spacing: t.IsCrt ? 1.0 : 0.2));

        var scroll = new ScrollView
        {
            BackgroundColor = t.Bg,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = content,
        };
        scroll.Scrolled += (_, e) => _settingsScrollY = e.ScrollY;
        _settingsScroll = scroll;
        return scroll;
    }

    private static Label SectionLabel(UiTheme t, string retro, string clean)
        => t.IsCrt
            ? UiKit.Text(clean.ToUpperInvariant(), 9.5, t.Muted, t.LabelFont, maxLines: 1, spacing: 1.5)
            : t.Retro
                ? UiKit.Text("> " + retro, 9.5, t.Muted, t.PixelFont, maxLines: 1, spacing: 0.2)
                : UiKit.Text(clean, 13, t.Muted, t.SemiFont, maxLines: 1, spacing: 0.2);

    private View BuildSettingsNameSection(UiTheme t)
    {
        var stack = new VerticalStackLayout { Spacing = 10 };
        stack.Add(SectionLabel(t, "DEVICE NAME", "Device name"));

        var entry = new Entry
        {
            Text = _settingsNameText,
            Placeholder = t.Retro ? "type name_" : "Your name",
            MaxLength = 24,
            TextColor = t.InputText,
            PlaceholderColor = t.Placeholder,
            BackgroundColor = Colors.Transparent,
            FontFamily = t.IsCrt ? t.MonoFont : t.Retro ? t.MonoBoldFont : t.MediumFont,
            FontSize = t.Retro ? 15 : 16,
            ReturnType = ReturnType.Done,
            ClearButtonVisibility = ClearButtonVisibility.Never,
            VerticalOptions = LayoutOptions.Center,
        };
        entry.TextChanged += (_, e) => OnSettingsNameChanged(e.NewTextValue);
        entry.Completed += (_, _) => SaveSettingsName();

        var inputBox = new Border
        {
            BackgroundColor = t.InputBg,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = t.IsCrt ? 1 : t.Retro ? 2 : 1,
            StrokeShape = t.IsCrt ? UiKit.Rounded(16) : t.Retro ? UiKit.Square() : UiKit.Rounded(14),
            Padding = new Thickness(t.IsCrt ? 14 : t.Retro ? 8 : 6, 0),
            HeightRequest = 48,
            Content = entry,
        };

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
        };
        row.Add(inputBox, 0, 0);
        row.Add(UiKit.PrimaryButton(t, t.Retro ? "SAVE" : "Save", SaveSettingsName, compact: true), 1, 0);

        var cardContent = new VerticalStackLayout { Spacing = 8 };
        if (t.Retro)
            cardContent.Add(UiKit.Text(
                "NAME SHOWN TO NEARBY DEVICES" + (t.IsCrt ? string.Empty : ":"),
                9.5, t.Muted, t.IsCrt ? t.MonoBoldFont : t.MonoFont, maxLines: 1, spacing: t.IsCrt ? 0.8 : 0));
        cardContent.Add(row);
        if (_nameSaved)
        {
            cardContent.Add(UiKit.Text(
                t.IsCrt ? "Name saved." : t.Retro ? "name saved_" : "Name saved",
                11.5, t.Success, t.Retro ? t.MonoBoldFont : t.SemiFont, maxLines: 1));
        }

        stack.Add(UiKit.Card(t, cardContent, t.Panel, new Thickness(t.IsCrt ? 14 : t.Retro ? 12 : 14), t.Stroke, t.IsCrt ? 1 : t.Retro ? 2 : 1));
        return stack;
    }

    private View BuildSettingsInterfaceSection(UiTheme t)
    {
        var stack = new VerticalStackLayout { Spacing = 10 };
        stack.Add(SectionLabel(t, "INTERFACE", "Interface"));

        string savedRetro = AppSettings.LoadRetroScreen();
        stack.Add(BuildThemeOption(
            t,
            "Clean",
            "Dark, calm and rounded. Built for quick sends.",
            BuildThemePreview(t, "clean"),
            selected: !t.Retro,
            onTap: () => SetStyle("clean")));

        string retroDesc = t.IsCrt
            ? "Dot-matrix type, black glass and Signal Red."
            : t.Retro ? "Pixel fonts, hard edges and dot-matrix charm." : "Dot-matrix on black, or a beige paper LCD.";
        stack.Add(BuildThemeOption(
            t,
            "Retro",
            retroDesc,
            BuildThemePreview(t, t.Retro ? t.Screen : savedRetro),
            selected: t.Retro,
            onTap: () => SetStyle("retro")));

        if (t.Retro)
        {
            var sub = new VerticalStackLayout { Spacing = 9, Margin = new Thickness(t.IsCrt ? 0 : 8, 2, 0, 0) };
            sub.Add(UiKit.Text(t.IsCrt ? "RETRO SCREEN" : "RETRO SCREEN:", 9.5, t.Muted, t.MonoBoldFont, maxLines: 1, spacing: t.IsCrt ? 1.4 : 0));

            var grid = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 10,
            };
            grid.Add(BuildRetroScreenOption(t, "paper", "Paper LCD", "Beige dot-matrix handheld"), 0, 0);
            grid.Add(BuildRetroScreenOption(t, "crt", "Dot Matrix", "Black glass, dot-matrix type, red dots"), 1, 0);
            sub.Add(grid);
            stack.Add(sub);
        }

        return stack;
    }

    private static View BuildRadioMarker(UiTheme t, bool selected, double size)
    {
        Color accent = t.IsCrt ? t.Text : t.Accent;
        var radio = new Grid { WidthRequest = size, HeightRequest = size, VerticalOptions = LayoutOptions.Center };
        radio.Add(new Border
        {
            WidthRequest = size,
            HeightRequest = size,
            BackgroundColor = Colors.Transparent,
            Stroke = UiKit.Brush(selected ? accent : t.Stroke),
            StrokeThickness = selected ? 2 : 1.5,
            StrokeShape = UiKit.Rounded(size / 2),
        });
        if (selected)
        {
            double dot = size * 0.45;
            radio.Add(new Border
            {
                WidthRequest = dot,
                HeightRequest = dot,
                BackgroundColor = accent,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(dot / 2),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            });
        }
        return radio;
    }

    private static View BuildThemeOption(UiTheme t, string title, string desc, View preview, bool selected, Action onTap)
    {
        var text = new VerticalStackLayout { Spacing = t.IsCrt ? 4 : 3, VerticalOptions = LayoutOptions.Center };
        text.Add(UiKit.Text(title, t.IsCrt ? 15 : t.Retro ? 13.5 : 15.5, t.Text, t.IsCrt ? t.MonoBoldFont : t.Retro ? t.MonoBoldFont : t.SemiFont, maxLines: 1));
        text.Add(UiKit.Text(desc, t.Retro ? 10.5 : 12, t.Muted, t.Retro ? t.MonoFont : t.BodyFont, maxLines: 2));

        View marker;
        if (t.IsCrt)
            marker = BuildRadioMarker(t, selected, 22);
        else if (t.Retro)
            marker = UiKit.Text(selected ? "[x]" : "[ ]", 15, selected ? t.Accent : t.Muted, t.MonoBoldFont, TextAlignment.End, maxLines: 1);
        else
            marker = BuildRadioMarker(t, selected, 22);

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
        row.Add(preview, 0, 0);
        row.Add(text, 1, 0);
        row.Add(marker, 2, 0);

        var card = new Border
        {
            BackgroundColor = selected ? t.SelBg : t.Panel,
            Stroke = UiKit.Brush(selected ? t.SelStroke : t.Stroke),
            StrokeThickness = t.IsCrt ? (selected ? 1.6 : 1) : t.Retro ? (selected ? 3 : 1.5) : (selected ? 1.8 : 1),
            StrokeShape = t.Retro ? (t.IsCrt ? UiKit.Rounded(20) : UiKit.Square()) : UiKit.Rounded(20),
            Padding = new Thickness(t.IsCrt ? 12 : t.Retro ? 10 : 12),
            Content = row,
        };
        UiKit.OnTap(card, onTap);
        SemanticProperties.SetDescription(card, title);
        return card;
    }

    private View BuildRetroScreenOption(UiTheme t, string screen, string title, string desc)
    {
        bool selected = string.Equals(t.Screen, screen, StringComparison.Ordinal);

        var content = new VerticalStackLayout { Spacing = 6 };
        content.Add(BuildThemePreview(t, screen == "paper" ? "paper" : "crt", 44));

        var head = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 4,
        };
        head.Add(UiKit.Text(title, 11.5, selected ? t.SelText : t.Text, t.MonoBoldFont, maxLines: 1), 0, 0);
        if (t.IsCrt)
            head.Add(BuildRadioMarker(t, selected, 16), 1, 0);
        else
            head.Add(UiKit.Text(selected ? "[x]" : "[ ]", 13, selected ? t.Accent : t.Muted, t.MonoBoldFont, TextAlignment.End, maxLines: 1), 1, 0);
        content.Add(head);
        content.Add(UiKit.Text(desc, 9.5, t.Muted, t.MonoFont, maxLines: 2));

        var card = new Border
        {
            BackgroundColor = selected ? t.SelBg : t.Panel,
            Stroke = UiKit.Brush(selected ? t.SelStroke : t.Stroke),
            StrokeThickness = t.IsCrt ? (selected ? 1.6 : 1) : selected ? 3 : 1.5,
            StrokeShape = t.IsCrt ? UiKit.Rounded(20) : UiKit.Square(),
            Padding = new Thickness(t.IsCrt ? 11 : 9),
            Content = content,
        };
        UiKit.OnTap(card, () => SetRetroScreen(screen));
        SemanticProperties.SetDescription(card, title);
        return card;
    }

    /// <summary>Miniature mock-up of an interface style shown in the settings picker.</summary>
    private static View BuildThemePreview(UiTheme holder, string screen, double size = 52)
    {
        if (screen == "clean")
        {
            Color bg = Color.FromArgb("#0B0D0E");
            Color accent = Color.FromArgb("#DDE8B3");
            Color accent2 = Color.FromArgb("#B9C9A2");

            var mock = new Grid { WidthRequest = size, HeightRequest = size, BackgroundColor = bg };
            mock.Add(new Border
            {
                WidthRequest = 9,
                HeightRequest = 9,
                BackgroundColor = accent,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(5),
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Start,
                Margin = new Thickness(8, 8, 0, 0),
            });
            mock.Add(new Border
            {
                WidthRequest = 26,
                HeightRequest = 7,
                BackgroundColor = accent,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(4),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            });
            mock.Add(new Border
            {
                WidthRequest = 18,
                HeightRequest = 5,
                BackgroundColor = accent2,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(3),
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.End,
                Margin = new Thickness(0, 0, 8, 9),
            });

            return new Border
            {
                WidthRequest = size,
                HeightRequest = size,
                BackgroundColor = bg,
                Stroke = UiKit.Brush(Color.FromArgb("#2A2D2F")),
                StrokeThickness = 1,
                StrokeShape = UiKit.Rounded(15),
                Content = mock,
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Start,
            };
        }

        if (screen == "paper")
        {
            Color screenBg = Color.FromArgb("#D6D2BD");
            Color ink = Color.FromArgb("#23261D");
            Color dim = Color.FromArgb("#3C4430");

            var bars = new VerticalStackLayout
            {
                WidthRequest = size,
                HeightRequest = size,
                BackgroundColor = screenBg,
                Spacing = 4,
                Padding = new Thickness(8),
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Start,
            };
            bars.Add(new BoxView { WidthRequest = size * 0.52, HeightRequest = 5, Color = ink, HorizontalOptions = LayoutOptions.Start });
            bars.Add(new BoxView { WidthRequest = size * 0.34, HeightRequest = 5, Color = dim, HorizontalOptions = LayoutOptions.Start });
            bars.Add(new BoxView { WidthRequest = size * 0.44, HeightRequest = 5, Color = ink, HorizontalOptions = LayoutOptions.Start });

            return new Border
            {
                WidthRequest = size,
                HeightRequest = size,
                BackgroundColor = screenBg,
                Stroke = UiKit.Brush(holder.IsCrt ? Color.FromArgb("#2B2B2F") : holder.Retro ? holder.Stroke : Color.FromArgb("#23261D")),
                StrokeThickness = holder.IsCrt ? 1 : 2,
                StrokeShape = holder.IsCrt ? UiKit.Rounded(14) : UiKit.Square(),
                Content = bars,
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Start,
            };
        }

        // Dot Matrix miniature: black glass, off-white dot-matrix bars and a red live dot.
        Color dmBg = Color.FromArgb("#000000");
        Color dmInk = Color.FromArgb("#F5F5F2");
        Color dmDim = Color.FromArgb("#8B8B90");
        Color dmRed = Color.FromArgb("#FF3B30");

        var dmMock = new Grid { WidthRequest = size, HeightRequest = size, BackgroundColor = dmBg };
        dmMock.Add(new Border
        {
            WidthRequest = 6,
            HeightRequest = 6,
            BackgroundColor = dmRed,
            StrokeThickness = 0,
            StrokeShape = UiKit.Rounded(3),
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(7, 7, 0, 0),
        });
        var dmBars = new VerticalStackLayout
        {
            Spacing = 4,
            Padding = new Thickness(7, 6, 7, 6),
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Start,
            Children =
            {
                new BoxView { WidthRequest = size * 0.52, HeightRequest = 5, Color = dmInk, HorizontalOptions = LayoutOptions.Start },
                new BoxView { WidthRequest = size * 0.32, HeightRequest = 5, Color = dmDim, HorizontalOptions = LayoutOptions.Start },
                new BoxView { WidthRequest = size * 0.44, HeightRequest = 5, Color = dmInk, HorizontalOptions = LayoutOptions.Start },
            },
        };
        dmMock.Add(dmBars);

        return new Border
        {
            WidthRequest = size,
            HeightRequest = size,
            BackgroundColor = dmBg,
            Stroke = UiKit.Brush(holder.IsCrt ? holder.Stroke : holder.Retro ? holder.Stroke : Color.FromArgb("#2B2B2F")),
            StrokeThickness = holder.IsCrt ? 1 : holder.Retro ? 2 : 1,
            StrokeShape = holder.IsCrt ? UiKit.Rounded(14) : holder.Retro ? UiKit.Square() : UiKit.Rounded(14),
            Content = dmMock,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Start,
        };
    }

    private View BuildSettingsTurboSection(UiTheme t)
    {
        var stack = new VerticalStackLayout { Spacing = 10 };
        stack.Add(SectionLabel(t, "TURBO MODE", "Turbo mode"));

        bool on = _coordinator.TurboEnabled;

        var text = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center };
        text.Add(UiKit.Text(on ? "Turbo receive: on" : "Turbo receive: auto", t.IsCrt ? 13 : t.Retro ? 12.5 : 15, t.Text, t.Retro ? t.MonoBoldFont : t.SemiFont, maxLines: 1));
        text.Add(UiKit.Text(
            "On: every incoming transfer uses 8-16 parallel streams with four blocks in flight. Auto: 5/6 GHz and wired links use Turbo automatically, while 2.4 GHz links stay on Standard. Heavier on battery.",
            t.IsCrt ? 10 : t.Retro ? 10.5 : 12, t.Muted, t.Retro ? t.MonoFont : t.BodyFont));

        View toggle;
        if (t.Retro && !t.IsCrt)
        {
            var box = new Border
            {
                BackgroundColor = on ? t.Accent : Colors.Transparent,
                Stroke = UiKit.Brush(t.Text),
                StrokeThickness = 2,
                StrokeShape = UiKit.Square(),
                Padding = new Thickness(14, 8),
                MinimumWidthRequest = 58,
                VerticalOptions = LayoutOptions.Center,
                Content = UiKit.Text(on ? "ON" : "OFF", 12, on ? t.AccentText : t.Text, t.MonoBoldFont, TextAlignment.Center, maxLines: 1),
            };
            UiKit.OnTap(box, ToggleTurboFromSettings);
            toggle = box;
        }
        else
        {
            Color trackColor = on ? (t.IsCrt ? t.Text : t.Accent) : t.Track;
            Color knobColor = on ? (t.IsCrt ? t.Bg : t.AccentText) : (t.IsCrt ? t.Muted : t.Text);
            var knob = new Border
            {
                WidthRequest = 24,
                HeightRequest = 24,
                BackgroundColor = knobColor,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(12),
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = on ? LayoutOptions.End : LayoutOptions.Start,
                Margin = new Thickness(4, 0),
            };
            var track = new Border
            {
                WidthRequest = 56,
                HeightRequest = 32,
                BackgroundColor = trackColor,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(16),
                Content = knob,
                VerticalOptions = LayoutOptions.Center,
            };
            UiKit.OnTap(track, ToggleTurboFromSettings);
            toggle = track;
        }
        SemanticProperties.SetDescription(toggle, "Toggle Turbo mode");

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
        };
        row.Add(text, 0, 0);
        row.Add(toggle, 1, 0);

        stack.Add(UiKit.Card(t, row, t.Panel, new Thickness(t.IsCrt ? 14 : t.Retro ? 12 : 14), t.Stroke, t.IsCrt ? 1 : t.Retro ? 2 : 1));
        return stack;
    }

    private View BuildSettingsConnectionSection(UiTheme t)
    {
        var stack = new VerticalStackLayout { Spacing = 10 };
        stack.Add(SectionLabel(t, "CONNECTION", "Connection"));

        var info = PlatformActions.GetLinkInfo();
        var content = new VerticalStackLayout { Spacing = 10 };

        if (t.Retro)
        {
            content.Add(RetroKeyValue(t, "LINK", info?.Summary ?? "No active link"));
            if (info != null)
                content.Add(UiKit.Text(
                    (t.IsCrt ? string.Empty : "> ") + (t.IsCrt ? info.Hint.ToUpperInvariant() : info.Hint),
                    10, info.Slow ? (t.IsCrt ? t.Accent : t.Danger) : t.Muted, t.MonoFont));
        }
        else
        {
            content.Add(CleanKeyValue(t, "Link", info?.Summary ?? "No active link"));
            if (info != null)
                content.Add(UiKit.Text(info.Hint, 12, info.Slow ? t.Danger : t.Muted, t.BodyFont));
        }

        if (info != null && !info.Fast)
        {
            string label = t.IsCrt ? "HOTSPOT SETTINGS" : t.Retro ? "HOTSPOT SETTINGS >>" : "Open hotspot settings";
            content.Add(UiKit.SecondaryButton(t, label, () => PlatformActions.OpenHotspotSettings(), compact: true));
        }

        stack.Add(UiKit.Card(t, content, t.Panel, new Thickness(t.IsCrt ? 14 : t.Retro ? 12 : 14), t.Stroke, t.IsCrt ? 1 : t.Retro ? 2 : 1));
        return stack;
    }

    private View BuildSettingsStorageSection(UiTheme t)
    {
        var stack = new VerticalStackLayout { Spacing = 10 };
        stack.Add(SectionLabel(t, "STORAGE + NETWORK", "Storage & network"));

        var content = new VerticalStackLayout { Spacing = 8 };
        if (t.Retro)
        {
            content.Add(RetroKeyValue(t, "PUBLISHED", MobileReceivedFileStore.DisplayLocationText));
            content.Add(RetroKeyValue(t, "WORKSPACE", _coordinator.DownloadsFolder));
            content.Add(RetroKeyValue(t, "ADDRESS", _coordinator.LocalAddressText));
            content.Add(UiKit.Text(
                t.IsCrt
                    ? "Verified files are published to Downloads after both devices match Merkle hashes. Unfinished downloads stay private so the next attempt can resume."
                    : "verified files are published after both devices match Merkle hashes; unfinished parts stay in the workspace so the next attempt resumes.",
                10, t.Muted, t.MonoFont));
        }
        else
        {
            content.Add(CleanKeyValue(t, "Received files", MobileReceivedFileStore.DisplayLocationText));
            content.Add(CleanKeyValue(t, "This device", _coordinator.LocalAddressText));
            content.Add(UiKit.Text("Working folder", 12.5, t.Muted, t.MediumFont));
            content.Add(UiKit.Text(_coordinator.DownloadsFolder, 11, t.Text, t.MonoFont, lineBreak: LineBreakMode.CharacterWrap));
            content.Add(UiKit.Text(
                "Verified files are published to Downloads after both devices match Merkle hashes. Unfinished downloads stay private so the next attempt can resume.",
                12, t.Muted, t.BodyFont));
        }

        stack.Add(UiKit.Card(t, content, t.Panel, new Thickness(t.IsCrt ? 14 : t.Retro ? 12 : 14), t.Stroke, t.IsCrt ? 1 : t.Retro ? 2 : 1));
        return stack;
    }

    // === First-run name prompt =============================================

    private View BuildNamePrompt(UiTheme t)
    {
        var outer = new Grid { BackgroundColor = t.Bg };
        if (t.Retro)
        {
            outer.Add(new RetroBackgroundView
            {
                Mode = t.IsCrt ? "crt" : "paper",
                InkColor = t.Text,
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
            });
        }

        var stack = new VerticalStackLayout
        {
            Spacing = t.IsCrt ? 16 : 14,
            VerticalOptions = LayoutOptions.Center,
            Padding = new Thickness(t.IsCrt ? 24 : t.Retro ? 22 : 28, 0),
        };

        var entry = new Entry
        {
            Text = _nameDraft,
            Placeholder = t.Retro ? "type your name_" : "e.g. Alex",
            MaxLength = 24,
            TextColor = t.InputText,
            PlaceholderColor = t.Placeholder,
            BackgroundColor = Colors.Transparent,
            FontFamily = t.IsCrt ? t.MonoFont : t.Retro ? t.MonoBoldFont : t.MediumFont,
            FontSize = 17,
            ReturnType = ReturnType.Done,
            ClearButtonVisibility = ClearButtonVisibility.Never,
            VerticalOptions = LayoutOptions.Center,
        };
        entry.TextChanged += (_, e) => _nameDraft = e.NewTextValue ?? string.Empty;
        entry.Completed += (_, _) => SubmitNamePrompt();

        var inputBox = new Border
        {
            BackgroundColor = t.InputBg,
            Stroke = UiKit.Brush(t.Stroke),
            StrokeThickness = t.IsCrt ? 1 : t.Retro ? 2 : 1,
            StrokeShape = t.IsCrt ? UiKit.Rounded(18) : t.Retro ? UiKit.Square() : UiKit.Rounded(18),
            Padding = new Thickness(t.IsCrt ? 14 : t.Retro ? 10 : 8, 0),
            HeightRequest = t.IsCrt ? 56 : t.Retro ? 54 : 58,
            Content = entry,
        };

        if (t.IsCrt)
        {
            stack.Add(new Border
            {
                WidthRequest = 10,
                HeightRequest = 10,
                BackgroundColor = t.Accent,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(5),
                HorizontalOptions = LayoutOptions.Start,
            });
            stack.Add(UiKit.Text("WELCOME", 10, t.Muted, t.MonoBoldFont, maxLines: 1, spacing: 1.8));
            stack.Add(UiKit.Text("WHO ARE YOU?", 46, t.Text, t.PixelDisplayFont, lineHeight: 0.95, maxLines: 2));
            stack.Add(UiKit.Text(
                "Enter the name nearby devices will see when you send a file.",
                11.5, t.Muted, t.MonoFont));

            var field = new VerticalStackLayout { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
            field.Add(UiKit.Text("YOUR NAME", 9.5, t.Muted, t.MonoBoldFont, maxLines: 1, spacing: 1.4));
            field.Add(inputBox);
            stack.Add(field);

            if (!string.IsNullOrEmpty(_nameError))
                stack.Add(UiKit.Text(_nameError, 11, t.Danger, t.MonoBoldFont, maxLines: 1));

            stack.Add(new VerticalStackLayout { Spacing = 0, Margin = new Thickness(0, 6, 0, 0), Children = { UiKit.PrimaryButton(t, "START TRANSFERRING", SubmitNamePrompt) } });
            stack.Add(UiKit.Text("Can be changed later in settings.", 10, t.Muted, t.MonoFont, TextAlignment.Center));
        }
        else if (t.Retro)
        {
            stack.Add(UiKit.Text("NEW DEVICE SETUP", 9.5, t.Accent, t.PixelFont, maxLines: 1, spacing: 0.3));
            stack.Add(UiKit.Text("WHO ARE YOU?", 46, t.Text, t.PixelDisplayFont, lineHeight: 0.92));
            stack.Add(UiKit.Text(
                "Enter the name nearby devices will see when you send a file.",
                11.5, t.Muted, t.MonoFont));

            var field = new VerticalStackLayout { Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
            field.Add(UiKit.Text("NAME:", 10.5, t.Text, t.MonoBoldFont, maxLines: 1));
            field.Add(inputBox);
            stack.Add(field);

            if (!string.IsNullOrEmpty(_nameError))
                stack.Add(UiKit.Text(_nameError, 11, t.Danger, t.MonoBoldFont, maxLines: 1));

            stack.Add(MakeRetroButton(t, "START TRANSFERRING >>", SubmitNamePrompt, primary: true));
            stack.Add(UiKit.Text("Can be changed later in settings.", 10, t.Muted, t.MonoFont, TextAlignment.Center));
        }
        else
        {
            var badge = new Border
            {
                WidthRequest = 64,
                HeightRequest = 64,
                BackgroundColor = t.Accent,
                StrokeThickness = 0,
                StrokeShape = UiKit.Rounded(32),
                HorizontalOptions = LayoutOptions.Start,
                Content = UiKit.Text("HI", 20, t.AccentText, t.DisplayFont, TextAlignment.Center),
            };
            stack.Add(badge);
            stack.Add(UiKit.Text("What should people call you?", 28, t.Text, t.DisplayFont, lineHeight: 1.08));
            stack.Add(UiKit.Text(
                "Nearby devices see this name when you send or receive a file. You can change it later in settings.",
                13.5, t.Muted, t.BodyFont));

            var field = new VerticalStackLayout { Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
            field.Add(UiKit.Text("YOUR NAME", 10, t.Muted, t.LabelFont, maxLines: 1, spacing: 1.6));
            field.Add(inputBox);
            stack.Add(field);

            if (!string.IsNullOrEmpty(_nameError))
                stack.Add(UiKit.Text(_nameError, 12, t.Danger, t.MediumFont, maxLines: 1));

            stack.Add(new VerticalStackLayout { Spacing = 0, Margin = new Thickness(0, 4, 0, 0), Children = { UiKit.PrimaryButton(t, "Start transferring", SubmitNamePrompt) } });
            stack.Add(UiKit.Text("Private, local and verified on both devices.", 12, t.Muted, t.MediumFont, TextAlignment.Center));
        }

        outer.Add(stack);
        return outer;
    }
}
