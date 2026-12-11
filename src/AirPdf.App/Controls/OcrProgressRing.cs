using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AirPdf.App.Controls;

/// <summary>
/// The OCR toolbar decoration: a progress arc around the existing OCR glyph while a pass
/// runs, replaced by a completion check for a moment when it finishes. The glyph itself is
/// the normal <c>IconOcr</c> path, so the button keeps the reader's familiar icon.
/// </summary>
public sealed class OcrProgressRing : Control
{
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<OcrProgressRing, double>(nameof(Progress));

    public static readonly StyledProperty<bool> IsRunningProperty =
        AvaloniaProperty.Register<OcrProgressRing, bool>(nameof(IsRunning));

    public static readonly StyledProperty<bool> IsCompleteProperty =
        AvaloniaProperty.Register<OcrProgressRing, bool>(nameof(IsComplete));

    public static readonly StyledProperty<IBrush?> RingBrushProperty =
        AvaloniaProperty.Register<OcrProgressRing, IBrush?>(nameof(RingBrush));

    public static readonly StyledProperty<IBrush?> CheckBrushProperty =
        AvaloniaProperty.Register<OcrProgressRing, IBrush?>(nameof(CheckBrush));

    static OcrProgressRing()
    {
        AffectsRender<OcrProgressRing>(
            ProgressProperty,
            IsRunningProperty,
            IsCompleteProperty,
            RingBrushProperty,
            CheckBrushProperty);
    }

    public OcrProgressRing()
    {
        IsHitTestVisible = false;
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public bool IsRunning
    {
        get => GetValue(IsRunningProperty);
        set => SetValue(IsRunningProperty, value);
    }

    public bool IsComplete
    {
        get => GetValue(IsCompleteProperty);
        set => SetValue(IsCompleteProperty, value);
    }

    public IBrush? RingBrush
    {
        get => GetValue(RingBrushProperty);
        set => SetValue(RingBrushProperty, value);
    }

    public IBrush? CheckBrush
    {
        get => GetValue(CheckBrushProperty);
        set => SetValue(CheckBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 8)
        {
            return;
        }

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var scale = size / 24.0;

        if (IsComplete)
        {
            var checkBrush = CheckBrush ?? new SolidColorBrush(Color.FromRgb(46, 111, 99));
            var radius = 9.5 * scale;
            context.DrawEllipse(checkBrush, null, center, radius, radius);
            var checkPen = new Pen(Brushes.White, 1.9 * scale,
                lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var start = new Point(center.X - 4.4 * scale, center.Y + 0.2 * scale);
            var middle = new Point(center.X - 1.2 * scale, center.Y + 3.4 * scale);
            var end = new Point(center.X + 4.8 * scale, center.Y - 3.4 * scale);
            context.DrawLine(checkPen, start, middle);
            context.DrawLine(checkPen, middle, end);
            return;
        }

        if (!IsRunning)
        {
            return;
        }

        var ringBrush = RingBrush ?? new SolidColorBrush(Color.FromRgb(227, 86, 59));
        var ringRadius = 11.2 * scale;
        var trackPen = new Pen(new SolidColorBrush(Color.FromArgb(45, 227, 86, 59)), 1.8 * scale);
        context.DrawEllipse(null, trackPen, center, ringRadius, ringRadius);

        var progress = Math.Clamp(Progress, 0, 1);
        if (progress <= 0.001)
        {
            return;
        }

        var pen = new Pen(ringBrush, 1.9 * scale, lineCap: PenLineCap.Round);
        var geometry = new StreamGeometry();
        using (var geometryContext = geometry.Open())
        {
            var startAngle = -Math.PI / 2;
            var endAngle = startAngle + (Math.PI * 2 * progress);
            var start = new Point(
                center.X + (ringRadius * Math.Cos(startAngle)),
                center.Y + (ringRadius * Math.Sin(startAngle)));
            geometryContext.BeginFigure(start, isFilled: false);
            geometryContext.ArcTo(
                new Point(
                    center.X + (ringRadius * Math.Cos(endAngle)),
                    center.Y + (ringRadius * Math.Sin(endAngle))),
                new Size(ringRadius, ringRadius),
                0,
                progress > 0.5,
                SweepDirection.Clockwise);
        }

        context.DrawGeometry(null, pen, geometry);
    }
}
