using Microsoft.Maui.Controls.Shapes;

namespace LanTransfer.Mobile.Ui;

/// <summary>Small builders that keep the page code focused on layout and behaviour.</summary>
public static class UiKit
{
    public static Brush Brush(Color color) => new SolidColorBrush(color);

    public static IShape Rounded(double radius) => new RoundRectangle { CornerRadius = radius };

    public static IShape Square() => new Rectangle();

    public static Label Text(
        string? text,
        double size,
        Color color,
        string font,
        TextAlignment align = TextAlignment.Start,
        int maxLines = 0,
        double spacing = 0,
        LineBreakMode lineBreak = LineBreakMode.WordWrap,
        double lineHeight = -1)
    {
        var label = new Label
        {
            Text = text ?? string.Empty,
            FontSize = size,
            TextColor = color,
            FontFamily = font,
            HorizontalTextAlignment = align,
            LineBreakMode = lineBreak,
            CharacterSpacing = spacing,
            VerticalTextAlignment = TextAlignment.Center,
        };
        if (maxLines > 0) label.MaxLines = maxLines;
        if (lineHeight > 0) label.LineHeight = lineHeight;
        return label;
    }

    public static void OnTap(View view, Action action)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            try { action(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Tap] {ex.Message}"); }
        };
        view.GestureRecognizers.Add(tap);
    }

    public static View Spacer(double height) => new BoxView
    {
        HeightRequest = height,
        Color = Colors.Transparent,
        BackgroundColor = Colors.Transparent,
        InputTransparent = true,
    };

    /// <summary>Rounded soft card for Clean, hard-bordered card for Retro.</summary>
    public static Border Card(UiTheme t, View content, Color bg, Thickness padding, Color? stroke = null, double borderWidth = 0)
    {
        return new Border
        {
            BackgroundColor = bg,
            Stroke = Brush(stroke ?? t.Stroke),
            StrokeThickness = borderWidth > 0 ? borderWidth : t.BorderWidth,
            StrokeShape = t.Sharp ? Square() : Rounded(t.Radius),
            Padding = padding,
            Content = content,
        };
    }

    /// <summary>
    /// Retro panel with a solid offset block shadow ("hard shadow"). Falls back to a
    /// plain rounded panel in Clean.
    /// </summary>
    public static View BlockPanel(UiTheme t, View content, Color bg, Thickness padding, double borderWidth = 2)
    {
        if (t.ShadowOffset <= 0)
            return Card(t, content, bg, padding, t.Stroke, t.BorderWidth);

        double offset = t.ShadowOffset;
        var shadow = new Border
        {
            BackgroundColor = t.Shadow,
            StrokeThickness = 0,
            StrokeShape = Square(),
            Margin = new Thickness(offset, offset, 0, 0),
        };
        var card = new Border
        {
            BackgroundColor = bg,
            Stroke = Brush(t.Stroke),
            StrokeThickness = borderWidth,
            StrokeShape = Square(),
            Padding = padding,
            Content = content,
            Margin = new Thickness(0, 0, offset, offset),
        };
        var grid = new Grid();
        grid.Add(shadow);
        grid.Add(card);
        return grid;
    }

    public static Border Pill(Color bg, View content, Thickness padding, Color? stroke = null, double radius = 999, double borderWidth = 1)
    {
        return new Border
        {
            BackgroundColor = bg,
            Stroke = stroke != null ? Brush(stroke) : null,
            StrokeThickness = stroke != null ? borderWidth : 0,
            StrokeShape = Rounded(radius),
            Padding = padding,
            Content = content,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
    }

    /// <summary>Full width action control (tap-driven Border so both themes stay pixel-exact).</summary>
    public static View PrimaryButton(UiTheme t, string text, Action onTap, bool compact = false, bool danger = false)
    {
        Color bg = danger ? t.PanelAlt : (t.Retro ? t.ButtonBg : t.Accent);
        Color fg = danger ? t.Text : (t.Retro ? t.ButtonText : t.AccentText);
        (double X, double Y) padding = t.IsCrt
            ? (compact ? (16d, 9d) : (20d, 14d))
            : t.Retro ? (compact ? (12d, 8d) : (18d, 13d)) : (compact ? (18d, 8d) : (20d, 14d));
        double fontSize = t.IsCrt
            ? (compact ? 12.5d : 14.5d)
            : compact ? (t.Retro ? 12d : 13.5d) : (t.Retro ? 13.5d : 15.5d);
        return FlatButton(
            t,
            text,
            onTap,
            bg,
            fg,
            t.IsCrt ? Colors.Transparent : t.Retro ? t.Stroke : Colors.Transparent,
            padding,
            fontSize: fontSize);
    }

    public static View SecondaryButton(UiTheme t, string text, Action onTap, bool compact = false, bool danger = false)
    {
        Color fg = danger ? t.Danger : t.Text;
        Color bg = t.IsCrt ? Colors.Transparent : t.Retro ? t.Panel : (danger ? t.Panel : t.PanelAlt);
        (double X, double Y) padding = t.IsCrt
            ? (compact ? (16d, 9d) : (20d, 13d))
            : t.Retro ? (compact ? (12d, 8d) : (18d, 12d)) : (compact ? (18d, 8d) : (20d, 13d));
        double fontSize = t.IsCrt
            ? (compact ? 12.5d : 14.5d)
            : compact ? (t.Retro ? 12d : 13.5d) : (t.Retro ? 13.5d : 15.5d);
        return FlatButton(
            t,
            text,
            onTap,
            bg,
            fg,
            t.Retro ? (danger ? t.Danger : t.Stroke) : (danger ? t.Danger : t.Stroke),
            padding,
            fontSize: fontSize,
            borderWidth: t.IsCrt ? 1 : t.Retro ? 2 : 1);
    }

    public static View FlatButton(
        UiTheme t,
        string text,
        Action onTap,
        Color bg,
        Color fg,
        Color stroke,
        (double X, double Y) padding,
        double fontSize,
        double borderWidth = 0)
    {
        string font = t.Retro ? t.MonoBoldFont : t.SemiFont;
        var label = Text(text, fontSize, fg, font, TextAlignment.Center, maxLines: 1, spacing: t.IsCrt ? 1.0 : t.Retro ? 0.8 : 0.1);
        bool hasStroke = stroke != null && stroke.Alpha > 0;
        var button = new Border
        {
            BackgroundColor = bg,
            Stroke = hasStroke ? Brush(stroke!) : null,
            StrokeThickness = borderWidth > 0 ? borderWidth : (hasStroke ? 1 : 0),
            StrokeShape = t.Sharp ? Square() : t.IsCrt ? Rounded(999) : Rounded(compactRadius(t)),
            Padding = new Thickness(padding.X, padding.Y),
            Content = label,
            HorizontalOptions = LayoutOptions.Fill,
            MinimumHeightRequest = t.Sharp ? 46 : 52,
        };
        button.VerticalOptions = LayoutOptions.Center;
        OnTap(button, onTap);
        SemanticProperties.SetDescription(button, text);
        return button;

        static double compactRadius(UiTheme theme) => 18;
    }

    /// <summary>Avatar disc (Clean / Dot Matrix) or pixel tile (Paper LCD) with initials.</summary>
    public static Border Avatar(UiTheme t, string initials, bool selected, double size, double fontSize)
    {
        if (t.IsCrt)
        {
            return new Border
            {
                WidthRequest = size,
                HeightRequest = size,
                BackgroundColor = selected ? t.Text : t.PanelAlt,
                Stroke = Brush(selected ? t.Text : t.Stroke),
                StrokeThickness = 1,
                StrokeShape = Rounded(size / 2),
                Content = Text(initials, fontSize, selected ? t.AccentText : t.Text, t.PixelFont, TextAlignment.Center, maxLines: 1),
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Start,
            };
        }

        return new Border
        {
            WidthRequest = size,
            HeightRequest = size,
            BackgroundColor = selected ? t.Accent : t.PanelAlt,
            Stroke = Brush(t.Retro ? (selected ? t.Stroke : t.Stroke) : (selected ? t.Accent : t.Stroke)),
            StrokeThickness = t.Retro ? 2 : 1,
            StrokeShape = t.Retro ? Square() : Rounded(size / 2),
            Content = Text(initials, fontSize, selected ? t.AccentText : t.Text, t.Retro ? t.MonoBoldFont : t.LabelFont, TextAlignment.Center, maxLines: 1),
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Start,
        };
    }

    public static string Initials(string? name)
    {
        var parts = (name ?? string.Empty).Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        if (parts.Length == 1)
            return parts[0].Length >= 2 ? parts[0].Substring(0, 2).ToUpperInvariant() : parts[0].ToUpperInvariant();
        return char.ToUpperInvariant(parts[0][0]).ToString() + char.ToUpperInvariant(parts[1][0]);
    }
}
