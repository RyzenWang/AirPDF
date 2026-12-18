using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AirPdf.App.Controls;

/// <summary>
/// The remaining dwell time for the current presentation page: a thin track with an
/// accent arc that starts at 12 o'clock and runs clockwise. Kept separate from the
/// play button so pausing can dim the ring without changing the button's own colour.
/// </summary>
public sealed class PresentationProgressRing : Control
{
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<PresentationProgressRing, double>(nameof(Progress), 1);

    public static readonly StyledProperty<IBrush?> RingBrushProperty =
        AvaloniaProperty.Register<PresentationProgressRing, IBrush?>(nameof(RingBrush));

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<PresentationProgressRing, IBrush?>(nameof(TrackBrush));

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<PresentationProgressRing, double>(nameof(StrokeThickness), 2.2);

    static PresentationProgressRing()
    {
        AffectsRender<PresentationProgressRing>(
            ProgressProperty,
            RingBrushProperty,
            TrackBrushProperty,
            StrokeThicknessProperty);
    }

    public PresentationProgressRing()
    {
        IsHitTestVisible = false;
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public IBrush? RingBrush
    {
        get => GetValue(RingBrushProperty);
        set => SetValue(RingBrushProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 8)
        {
            return;
        }

        var thickness = Math.Clamp(StrokeThickness, 1, size / 4);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = (size - thickness) / 2 - 0.5;

        var trackBrush = TrackBrush ?? new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
        context.DrawEllipse(null, new Pen(trackBrush, thickness), center, radius, radius);

        var progress = Math.Clamp(Progress, 0, 1);
        if (progress <= 0.001)
        {
            return;
        }

        var ringBrush = RingBrush ?? new SolidColorBrush(Color.FromRgb(255, 107, 78));
        var ringPen = new Pen(ringBrush, thickness, lineCap: PenLineCap.Round);

        if (progress >= 0.999)
        {
            context.DrawEllipse(null, ringPen, center, radius, radius);
            return;
        }

        var startAngle = -Math.PI / 2;
        var endAngle = startAngle + (Math.PI * 2 * progress);
        var start = new Point(
            center.X + (radius * Math.Cos(startAngle)),
            center.Y + (radius * Math.Sin(startAngle)));
        var end = new Point(
            center.X + (radius * Math.Cos(endAngle)),
            center.Y + (radius * Math.Sin(endAngle)));

        var geometry = new StreamGeometry();
        using (var geometryContext = geometry.Open())
        {
            geometryContext.BeginFigure(start, isFilled: false);
            geometryContext.ArcTo(
                end,
                new Size(radius, radius),
                0,
                progress > 0.5,
                SweepDirection.Clockwise);
        }

        context.DrawGeometry(null, ringPen, geometry);
    }
}
