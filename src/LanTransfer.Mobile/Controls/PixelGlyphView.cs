namespace LanTransfer.Mobile.Controls;

/// <summary>
/// Pixel-matrix glyphs used by the Retro interface. "folder" is a blocky transfer
/// folder; "globe" is a wireframe pixel sphere built from a dot grid.
/// </summary>
public sealed class PixelGlyphView : GraphicsView
{
    private static readonly string[] FolderPattern =
    {
        "####...........",
        "#...##.........",
        "#.....##.......",
        "###############",
        "#.............#",
        "#.....#...#...#",
        "#....##...##..#",
        "#...###...###.#",
        "#....##...##..#",
        "#.....#...#...#",
        "#.............#",
        "###############"
    };

    public static readonly BindableProperty PatternProperty = BindableProperty.Create(
        nameof(Pattern), typeof(string), typeof(PixelGlyphView), "folder", propertyChanged: OnVisualChanged);

    public static readonly BindableProperty PixelColorProperty = BindableProperty.Create(
        nameof(PixelColor), typeof(Color), typeof(PixelGlyphView), Colors.Black, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty RoundDotsProperty = BindableProperty.Create(
        nameof(RoundDots), typeof(bool), typeof(PixelGlyphView), false, propertyChanged: OnVisualChanged);

    public string Pattern { get => (string)GetValue(PatternProperty); set => SetValue(PatternProperty, value); }
    public Color PixelColor { get => (Color)GetValue(PixelColorProperty); set => SetValue(PixelColorProperty, value); }
    public bool RoundDots { get => (bool)GetValue(RoundDotsProperty); set => SetValue(RoundDotsProperty, value); }

    public PixelGlyphView()
    {
        Drawable = new GlyphDrawable(this);
        InputTransparent = true;
        BackgroundColor = Colors.Transparent;
    }

    private static void OnVisualChanged(BindableObject bindable, object oldValue, object newValue)
        => ((PixelGlyphView)bindable).Invalidate();

    private sealed class GlyphDrawable : IDrawable
    {
        private readonly PixelGlyphView _owner;
        public GlyphDrawable(PixelGlyphView owner) => _owner = owner;

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            if (dirtyRect.Width <= 0 || dirtyRect.Height <= 0) return;

            canvas.SaveState();
            canvas.FillColor = _owner.PixelColor;

            if (string.Equals(_owner.Pattern, "globe", StringComparison.OrdinalIgnoreCase))
                DrawGlobe(canvas, dirtyRect);
            else
                DrawPattern(canvas, dirtyRect);

            canvas.RestoreState();
        }

        private void DrawPattern(ICanvas canvas, RectF rect)
        {
            int rows = FolderPattern.Length;
            int cols = FolderPattern[0].Length;
            float cell = Math.Min(rect.Width / cols, rect.Height / rows);
            float x0 = rect.Left + (rect.Width - cell * cols) / 2f;
            float y0 = rect.Top + (rect.Height - cell * rows) / 2f;
            float pad = cell * 0.07f;

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (FolderPattern[r][c] != '#') continue;
                    float x = x0 + c * cell + pad;
                    float y = y0 + r * cell + pad;
                    float size = cell - pad * 2;
                    if (_owner.RoundDots) canvas.FillCircle(x + size / 2f, y + size / 2f, size * 0.40f);
                    else canvas.FillRectangle(x, y, size, size);
                }
            }
        }

        private void DrawGlobe(ICanvas canvas, RectF rect)
        {
            const int n = 17;
            float cell = Math.Min(rect.Width / n, rect.Height / n);
            float x0 = rect.Left + (rect.Width - cell * n) / 2f;
            float y0 = rect.Top + (rect.Height - cell * n) / 2f;
            float pad = cell * 0.07f;
            double c = (n - 1) / 2.0;
            const double radius = 7.2;

            for (int gy = 0; gy < n; gy++)
            {
                for (int gx = 0; gx < n; gx++)
                {
                    double x = gx - c;
                    double y = gy - c;
                    double d = Math.Sqrt(x * x + y * y);
                    if (d > radius + 0.25) continue;

                    bool on = Math.Abs(d - radius) < 0.78;                      // outer ring
                    on |= Math.Abs(y) < 0.55 && Math.Abs(x) < radius;            // equator
                    on |= Math.Abs(x) < 0.55 && Math.Abs(y) < radius;            // prime meridian
                    double ex = x / 3.35, ey = y / radius;
                    on |= Math.Abs(ex * ex + ey * ey - 1.0) < 0.30 && d < radius - 0.4; // inner meridians
                    on |= Math.Abs(Math.Abs(y) - 3.5) < 0.55 && Math.Abs(x) < Math.Sqrt(Math.Max(0, radius * radius - y * y)) - 0.5; // tropics

                    if (!on) continue;
                    float px = x0 + gx * cell + pad;
                    float py = y0 + gy * cell + pad;
                    float size = cell - pad * 2;
                    if (_owner.RoundDots) canvas.FillCircle(px + size / 2f, py + size / 2f, size * 0.42f);
                    else canvas.FillRectangle(px, py, size, size);
                }
            }
        }
    }
}
