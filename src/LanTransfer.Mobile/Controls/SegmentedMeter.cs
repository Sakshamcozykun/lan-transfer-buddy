namespace LanTransfer.Mobile.Controls;

/// <summary>
/// Segmented progress meter: soft rounded pills in Clean, hard blocks in Retro.
/// </summary>
public sealed class SegmentedMeter : GraphicsView
{
    public static readonly BindableProperty ValueProperty = BindableProperty.Create(
        nameof(Value), typeof(double), typeof(SegmentedMeter), 0d, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty TrackColorProperty = BindableProperty.Create(
        nameof(TrackColor), typeof(Color), typeof(SegmentedMeter), Color.FromArgb("#26292B"), propertyChanged: OnVisualChanged);

    public static readonly BindableProperty FillColorStartProperty = BindableProperty.Create(
        nameof(FillColorStart), typeof(Color), typeof(SegmentedMeter), Color.FromArgb("#F0E7BE"), propertyChanged: OnVisualChanged);

    public static readonly BindableProperty FillColorEndProperty = BindableProperty.Create(
        nameof(FillColorEnd), typeof(Color), typeof(SegmentedMeter), Color.FromArgb("#B9C9A2"), propertyChanged: OnVisualChanged);

    public static readonly BindableProperty SegmentCountProperty = BindableProperty.Create(
        nameof(SegmentCount), typeof(int), typeof(SegmentedMeter), 24, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty SegmentGapProperty = BindableProperty.Create(
        nameof(SegmentGap), typeof(double), typeof(SegmentedMeter), 3d, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty SegmentCornerRadiusProperty = BindableProperty.Create(
        nameof(SegmentCornerRadius), typeof(double), typeof(SegmentedMeter), 4d, propertyChanged: OnVisualChanged);

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Color TrackColor { get => (Color)GetValue(TrackColorProperty); set => SetValue(TrackColorProperty, value); }
    public Color FillColorStart { get => (Color)GetValue(FillColorStartProperty); set => SetValue(FillColorStartProperty, value); }
    public Color FillColorEnd { get => (Color)GetValue(FillColorEndProperty); set => SetValue(FillColorEndProperty, value); }
    public int SegmentCount { get => (int)GetValue(SegmentCountProperty); set => SetValue(SegmentCountProperty, value); }
    public double SegmentGap { get => (double)GetValue(SegmentGapProperty); set => SetValue(SegmentGapProperty, value); }
    public double SegmentCornerRadius { get => (double)GetValue(SegmentCornerRadiusProperty); set => SetValue(SegmentCornerRadiusProperty, value); }

    public SegmentedMeter()
    {
        Drawable = new MeterDrawable(this);
        InputTransparent = true;
        BackgroundColor = Colors.Transparent;
    }

    private static void OnVisualChanged(BindableObject bindable, object oldValue, object newValue)
        => ((SegmentedMeter)bindable).Invalidate();

    private sealed class MeterDrawable : IDrawable
    {
        private readonly SegmentedMeter _owner;
        public MeterDrawable(SegmentedMeter owner) => _owner = owner;

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            int count = Math.Max(1, _owner.SegmentCount);
            float width = dirtyRect.Width;
            float height = dirtyRect.Height;
            if (width <= 0 || height <= 0) return;

            float gap = (float)Math.Max(0, _owner.SegmentGap);
            float segW = (width - gap * (count - 1)) / count;
            if (segW <= 0.5f) return;

            double progress = Math.Clamp(_owner.Value, 0, 100) / 100.0;
            float radius = Math.Min((float)Math.Max(0, _owner.SegmentCornerRadius), Math.Min(segW, height) / 2f);

            for (int i = 0; i < count; i++)
            {
                float x = dirtyRect.Left + i * (segW + gap);
                var trackRect = new RectF(x, dirtyRect.Top, segW, height);

                canvas.FillColor = _owner.TrackColor;
                if (radius > 0) canvas.FillRoundedRectangle(trackRect, radius);
                else canvas.FillRectangle(trackRect);

                float start = i / (float)count;
                float end = (i + 1) / (float)count;
                float frac = Math.Clamp((float)((progress - start) / (end - start)), 0f, 1f);
                if (frac <= 0.001f) continue;

                float fillW = Math.Max(segW * frac, Math.Min(segW, height)); // keep tiny progress visible as a dot
                fillW = Math.Min(fillW, segW);
                var fillRect = new RectF(x, dirtyRect.Top, fillW, height);
                canvas.FillColor = Lerp(_owner.FillColorStart, _owner.FillColorEnd, (start + end) / 2f);
                if (radius > 0) canvas.FillRoundedRectangle(fillRect, Math.Min(radius, fillW / 2f));
                else canvas.FillRectangle(fillRect);
            }
        }

        private static Color Lerp(Color a, Color b, float t)
            => new(a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t, 1f);
    }
}
