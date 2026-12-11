using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AirPdf.App.Controls;

/// <summary>
/// The OCR toolbar glyph with its progress ring and completion check. It draws the same
/// scan-frame icon as <c>IconOcr</c>, wraps it in an arc while the document pass runs, and
/// replaces it with a check for a moment when the pass finishes.
/// </summary>
public sealed class OcrProgressIcon : Control
{
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<OcrProgressIcon, double>(nameof(Progress));

    public static readonly StyledProperty<bool> IsRunningProperty =
        AvaloniaProperty.Register<OcrProgressIcon, bool>(nameof(IsRunning));

    public static readonly StyledProperty<bool> IsCompleteProperty =
        AvaloniaProperty.Register<OcrProgressIcon, bool>(nameof(IsComplete));

    public static readonly StyledProperty<IBrush?> IconBrushProperty =
        AvaloniaProperty.Register<OcrProgressIcon, IBrush?>(nameof(IconBrush));

    public static readonly StyledProperty<IBrush?> RingBrushProperty =
        AvaloniaProperty.Register<OcrProgressIcon, IBrush?>(nameof(RingBrush));

    public static readonly StyledProperty<IBrush?> CheckBrushProperty =
        AvaloniaProperty.Register<OcrProgressIcon, IBrush?>(nameof(CheckBrush));

    static OcrProgressIcon()
    {
        AffectsRender<OcrProgressIcon>(
            ProgressProperty,
            IsRunningProperty,
            IsCompleteProperty,
            IconBrushProperty,
            RingBrushProperty,
            CheckBrushProperty);
    }

    public OcrProgressIcon()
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

    public IBrush? IconBrush
    {
        get => GetValue(IconBrushProperty);
        set => SetValue(IconBrushProperty, value);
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

        DrawScanFrame(context, center, scale, IconBrush ?? Brushes.Black);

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

    private static void DrawScanFrame(DrawingContext context, Point center, double scale, IBrush brush)
    {
        var pen = new Pen(brush, 1.7 * scale,
            lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var reach = 9.2 * scale;
        var arm = 4.6 * scale;
        foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            var x = center.X + (sx * reach);
            var y = center.Y + (sy * reach);
            context.DrawLine(pen, new Point(x, y), new Point(x + (sx * arm), y));
            context.DrawLine(pen, new Point(x, y), new Point(x, y + (sy * arm)));
        }

        var linePen = new Pen(brush, 1.35 * scale, lineCap: PenLineCap.Round);
        var lines = new[] { (-3.0, 8.8), (0.6, 10.4), (4.2, 7.0) };
        foreach (var (offset, length) in lines)
        {
            context.DrawLine(
                linePen,
                new Point(center.X - (length * scale / 2), center.Y + (offset * scale)),
                new Point(center.X + (length * scale / 2), center.Y + (offset * scale)));
        }
    }
}
