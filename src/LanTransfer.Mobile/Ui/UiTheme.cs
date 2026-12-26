namespace LanTransfer.Mobile.Ui;

/// <summary>
/// Complete visual description of one interface style. The page builds its views
/// from these tokens, so switching style is a full rebuild with no XAML resource
/// lookups to keep in sync.
/// </summary>
public sealed class UiTheme
{
    public bool Retro { get; private init; }
    /// <summary>"clean", "paper" (Retro Paper LCD) or "crt" (Retro Dot Matrix, legacy key).</summary>
    public string Screen { get; private init; } = "clean";
    /// <summary>Kept for the Retro code path; the Dot Matrix screen reuses the persisted "crt" key.</summary>
    public string RetroScreen => Screen;
    /// <summary>Hard square corners and offset block shadows (Paper LCD only).</summary>
    public bool Sharp { get; private init; }
    /// <summary>Monochrome dot-matrix screen (Nothing-style): rounded outlines, Doto type, red accent.</summary>
    public bool IsCrt => Retro && Screen == "crt";

    // ---- Surfaces & ink ----
    public Color Bg { get; private init; } = Colors.Black;
    public Color Panel { get; private init; } = Colors.Black;
    public Color PanelAlt { get; private init; } = Colors.Black;
    public Color Stroke { get; private init; } = Colors.Gray;
    public Color Text { get; private init; } = Colors.White;
    public Color Muted { get; private init; } = Colors.Gray;
    public Color Accent { get; private init; } = Colors.White;
    public Color Accent2 { get; private init; } = Colors.Gray;
    public Color AccentText { get; private init; } = Colors.Black;
    public Color Track { get; private init; } = Colors.DimGray;
    public Color ButtonBg { get; private init; } = Colors.White;
    public Color ButtonText { get; private init; } = Colors.Black;
    public Color SelBg { get; private init; } = Colors.Black;
    public Color SelStroke { get; private init; } = Colors.White;
    public Color SelText { get; private init; } = Colors.White;
    public Color LogBg { get; private init; } = Colors.Black;
    public Color LogText { get; private init; } = Colors.Gray;
    public Color Danger { get; private init; } = Colors.Red;
    public Color Success { get; private init; } = Colors.Green;
    public Color Scrim { get; private init; } = Color.FromArgb("#CC000000");
    public Color Shadow { get; private init; } = Colors.Transparent;
    public Color InputBg { get; private init; } = Colors.Black;
    public Color InputText { get; private init; } = Colors.White;
    public Color Placeholder { get; private init; } = Colors.Gray;

    // ---- Type ----
    public string DisplayFont { get; private init; } = "ManropeExtraBold";
    public string TitleFont { get; private init; } = "ManropeBold";
    public string BodyFont { get; private init; } = "Manrope";
    public string BodyMediumFont { get; private init; } = "ManropeMedium";
    public string MediumFont { get; private init; } = "ManropeMedium";
    public string SemiFont { get; private init; } = "ManropeSemiBold";
    public string LabelFont { get; private init; } = "ManropeBold";
    public string MonoFont { get; private init; } = "SpaceMono";
    public string MonoBoldFont { get; private init; } = "SpaceMonoBold";
    public string PixelFont { get; private init; } = "PressStart2P";
    public string PixelDisplayFont { get; private init; } = "VT323";

    // ---- Geometry ----
    public double Radius { get; private init; } = 24;
    public double SmallRadius { get; private init; } = 16;
    public double ShadowOffset { get; private init; }
    public double BorderWidth { get; private init; } = 1;

    public static UiTheme Resolve(string? uiStyle, string? retroScreen)
    {
        bool retro = string.Equals(uiStyle, "retro", StringComparison.OrdinalIgnoreCase);
        if (!retro) return Clean();
        return string.Equals(retroScreen, "paper", StringComparison.OrdinalIgnoreCase) ? Paper() : Crt();
    }

    public static UiTheme Clean() => new()
    {
        Retro = false,
        Screen = "clean",
        Bg = Hex("#0B0D0E"),
        Panel = Hex("#15181A"),
        PanelAlt = Hex("#101214"),
        Stroke = Hex("#272B2E"),
        Text = Hex("#F4F0E4"),
        Muted = Hex("#939792"),
        Accent = Hex("#DDE8B3"),
        Accent2 = Hex("#B9C9A2"),
        AccentText = Hex("#12150F"),
        Track = Hex("#262A2D"),
        ButtonBg = Hex("#DDE8B3"),
        ButtonText = Hex("#12150F"),
        SelBg = Hex("#1B211A"),
        SelStroke = Hex("#DDE8B3"),
        SelText = Hex("#F4F0E4"),
        LogBg = Hex("#101214"),
        LogText = Hex("#8E938E"),
        Danger = Hex("#FF8E7F"),
        Success = Hex("#BFE38A"),
        Scrim = Hex("#E608090A"),
        Shadow = Colors.Transparent,
        InputBg = Hex("#0E1011"),
        InputText = Hex("#F4F0E4"),
        Placeholder = Hex("#6F736F"),
        Radius = 26,
        SmallRadius = 16,
        ShadowOffset = 0,
        BorderWidth = 1,
    };

    /// <summary>Retro "Paper LCD": beige dot-matrix handheld screen, black ink, hard shadow blocks.</summary>
    public static UiTheme Paper() => new()
    {
        Retro = true,
        Sharp = true,
        Screen = "paper",
        Bg = Hex("#D6D2BD"),
        Panel = Hex("#E6E2CD"),
        PanelAlt = Hex("#CBC6AF"),
        Stroke = Hex("#23261D"),
        Text = Hex("#1F2318"),
        Muted = Hex("#5C6150"),
        Accent = Hex("#23261D"),
        Accent2 = Hex("#3C4430"),
        AccentText = Hex("#EFEBD8"),
        Track = Hex("#B5B09A"),
        ButtonBg = Hex("#23261D"),
        ButtonText = Hex("#EFEBD8"),
        SelBg = Hex("#D3DFAD"),
        SelStroke = Hex("#23261D"),
        SelText = Hex("#1B2114"),
        LogBg = Hex("#CDC8B1"),
        LogText = Hex("#343B28"),
        Danger = Hex("#9C3524"),
        Success = Hex("#2F5A2A"),
        Scrim = Hex("#CC1A1C14"),
        Shadow = Hex("#23261D"),
        InputBg = Hex("#DDD9C4"),
        InputText = Hex("#1F2318"),
        Placeholder = Hex("#6B6F5D"),
        Radius = 0,
        SmallRadius = 0,
        ShadowOffset = 4,
        BorderWidth = 2,
    };

    /// <summary>
    /// Retro "Dot Matrix": pure-black glass, off-white Doto dot-matrix type and
    /// Signal-red accents with rounded Nothing-style outlines. Persisted under the
    /// legacy "crt" screen key.
    /// </summary>
    public static UiTheme Crt() => new()
    {
        Retro = true,
        Screen = "crt",
        Bg = Hex("#000000"),
        Panel = Hex("#0B0B0C"),
        PanelAlt = Hex("#151517"),
        Stroke = Hex("#2B2B2F"),
        Text = Hex("#F5F5F2"),
        Muted = Hex("#8B8B90"),
        Accent = Hex("#FF3B30"),
        Accent2 = Hex("#FF7A70"),
        AccentText = Hex("#0A0A0A"),
        Track = Hex("#222225"),
        ButtonBg = Hex("#F5F5F2"),
        ButtonText = Hex("#0A0A0A"),
        SelBg = Hex("#131315"),
        SelStroke = Hex("#F5F5F2"),
        SelText = Hex("#FFFFFF"),
        LogBg = Hex("#08080A"),
        LogText = Hex("#9A9A9F"),
        Danger = Hex("#FF453A"),
        Success = Hex("#F5F5F2"),
        Scrim = Hex("#ED000000"),
        Shadow = Hex("#000000"),
        InputBg = Hex("#121214"),
        InputText = Hex("#F5F5F2"),
        Placeholder = Hex("#5F5F66"),
        DisplayFont = "DotoBold",
        TitleFont = "DotoBold",
        BodyFont = "SpaceMono",
        BodyMediumFont = "SpaceMono",
        MediumFont = "SpaceMono",
        SemiFont = "SpaceMonoBold",
        LabelFont = "SpaceMonoBold",
        PixelFont = "DotoBold",
        PixelDisplayFont = "DotoBlack",
        Radius = 24,
        SmallRadius = 16,
        ShadowOffset = 0,
        BorderWidth = 1,
    };

    private static Color Hex(string value) => Color.FromArgb(value);
}
