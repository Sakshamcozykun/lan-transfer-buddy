namespace LanTransfer.Mobile.Controls;

/// <summary>
/// Ambient texture for the Retro screens: dot-matrix paper in LCD mode and a sparse
/// dot grid for Dot Matrix ("crt" key) mode. Purely decorative and touch-transparent.
/// </summary>
public sealed class RetroBackgroundView : GraphicsView
{
    public static readonly BindableProperty ModeProperty = BindableProperty.Create(
        nameof(Mode), typeof(string), typeof(RetroBackgroundView), "crt", propertyChanged: OnVisualChanged);

    public static readonly BindableProperty InkColorProperty = BindableProperty.Create(
        nameof(InkColor), typeof(Color), typeof(RetroBackgroundView), Color.FromArgb("#D8E6C8"), propertyChanged: OnVisualChanged);

    public string Mode { get => (string)GetValue(ModeProperty); set => SetValue(ModeProperty, value); }
    public Color InkColor { get => (Color)GetValue(InkColorProperty); set => SetValue(InkColorProperty, value); }

    public RetroBackgroundView()
    {
        Drawable = new BackdropDrawable(this);
        InputTransparent = true;
        BackgroundColor = Colors.Transparent;
    }

    private static void OnVisualChanged(BindableObject bindable, object oldValue, object newValue)
        => ((RetroBackgroundView)bindable).Invalidate();

    private sealed class BackdropDrawable : IDrawable
    {
        private readonly RetroBackgroundView _owner;
        public BackdropDrawable(RetroBackgroundView owner) => _owner = owner;

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            if (dirtyRect.Width <= 0 || dirtyRect.Height <= 0) return;
            bool paper = string.Equals(_owner.Mode, "paper", StringComparison.OrdinalIgnoreCase);
            Color ink = _owner.InkColor;

            if (paper)
            {
                canvas.SaveState();
                canvas.FillColor = ink.WithAlpha(0.12f);
                const float paperStep = 22f;
                for (float y = 11; y < dirtyRect.Height; y += paperStep)
                {
                    for (float x = 11 + ((int)(y / paperStep) % 2 == 0 ? 0 : paperStep / 2f); x < dirtyRect.Width; x += paperStep)
                        canvas.FillCircle(x, y, 1.15f);
                }
                canvas.RestoreState();
                return;
            }

            // Dot Matrix: a sparse Nothing-style dot grid with a few brighter accents.
            // No grid lines and no scanlines — the panel surfaces stay pure black.
            canvas.SaveState();
            canvas.FillColor = ink.WithAlpha(0.13f);
            const float step = 20f;
            int row = 0;
            for (float y = 12; y < dirtyRect.Height; y += step, row++)
            {
                int col = 0;
                for (float x = 12; x < dirtyRect.Width; x += step, col++)
                {
                    bool bright = ((row * 3 + col * 5) % 11) == 0;
                    canvas.FillColor = ink.WithAlpha(bright ? 0.32f : 0.13f);
                    canvas.FillCircle(x, y, bright ? 1.35f : 1.0f);
                }
            }
            canvas.RestoreState();
        }
    }
}
