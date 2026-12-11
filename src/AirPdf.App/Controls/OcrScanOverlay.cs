using System.Diagnostics;
using AirPdf.App.Services;
using AirPdf.App.ViewModels;
using AirPdf.Core.Models;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace AirPdf.App.Controls;

/// <summary>
/// Paints the OCR pass over a page: a soft teal scan beam while the document pass is
/// running, then a yellow highlight flash over the recognized lines when it completes.
/// The overlay draws on top of the page bitmap and never re-renders PDFium; it is skipped
/// entirely when the OS asks for reduced motion.
/// </summary>
public sealed class OcrScanOverlay : Control
{
    private static readonly TimeSpan BeamCycle = TimeSpan.FromSeconds(1.2);
    private static readonly TimeSpan FlashDuration = TimeSpan.FromSeconds(1.15);

    public static readonly StyledProperty<bool> IsScanningProperty =
        AvaloniaProperty.Register<OcrScanOverlay, bool>(nameof(IsScanning));

    public static readonly StyledProperty<int> FlashTokenProperty =
        AvaloniaProperty.Register<OcrScanOverlay, int>(nameof(FlashToken));

    public static readonly StyledProperty<IBrush?> BeamBrushProperty =
        AvaloniaProperty.Register<OcrScanOverlay, IBrush?>(nameof(BeamBrush));

    public static readonly StyledProperty<IBrush?> FlashBrushProperty =
        AvaloniaProperty.Register<OcrScanOverlay, IBrush?>(nameof(FlashBrush));

    private readonly Stopwatch _scanClock = new();
    private readonly Stopwatch _flashClock = new();
    private DispatcherTimer? _timer;
    private int _lastFlashToken;
    private bool _flashActive;
    private IReadOnlyList<PdfSearchRect> _flashLines = [];

    static OcrScanOverlay()
    {
        AffectsRender<OcrScanOverlay>(IsScanningProperty, FlashTokenProperty, BeamBrushProperty, FlashBrushProperty);
    }

    public OcrScanOverlay()
    {
        IsHitTestVisible = false;
    }

    public bool IsScanning
    {
        get => GetValue(IsScanningProperty);
        set => SetValue(IsScanningProperty, value);
    }

    public int FlashToken
    {
        get => GetValue(FlashTokenProperty);
        set => SetValue(FlashTokenProperty, value);
    }

    public IBrush? BeamBrush
    {
        get => GetValue(BeamBrushProperty);
        set => SetValue(BeamBrushProperty, value);
    }

    public IBrush? FlashBrush
    {
        get => GetValue(FlashBrushProperty);
        set => SetValue(FlashBrushProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateClock(IsScanning, start: IsScanning);
        UpdateTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer?.Stop();
        _timer = null;
        _scanClock.Stop();
        _flashClock.Stop();
        _flashActive = false;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsScanningProperty)
        {
            UpdateClock(IsScanning, start: IsScanning);
            UpdateTimer();
            InvalidateVisual();
        }
        else if (change.Property == FlashTokenProperty && FlashToken > _lastFlashToken)
        {
            _lastFlashToken = FlashToken;
            StartFlash();
        }
        else if (change.Property == BeamBrushProperty || change.Property == FlashBrushProperty)
        {
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 2 || Bounds.Height <= 2 || !MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var beamColor = ColorOf(BeamBrush, Color.FromRgb(46, 111, 99));

        if (IsScanning && _scanClock.IsRunning)
        {
            var phase = (_scanClock.Elapsed.TotalSeconds / BeamCycle.TotalSeconds) % 1.0;
            var beamHeight = Math.Max(44, Bounds.Height * 0.20);
            var y = (phase * (Bounds.Height + beamHeight)) - beamHeight;

            var gradient = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0, beamColor.R, beamColor.G, beamColor.B), 0),
                    new GradientStop(Color.FromArgb(95, beamColor.R, beamColor.G, beamColor.B), 0.5),
                    new GradientStop(Color.FromArgb(0, beamColor.R, beamColor.G, beamColor.B), 1)
                }
            };

            context.DrawRectangle(gradient, null, new Rect(0, y, Bounds.Width, beamHeight));
            var linePen = new Pen(
                new SolidColorBrush(Color.FromArgb(190, beamColor.R, beamColor.G, beamColor.B)),
                1.6);
            context.DrawLine(linePen, new Point(2, y + (beamHeight / 2)), new Point(Bounds.Width - 2, y + (beamHeight / 2)));
        }

        if (_flashActive && _flashClock.IsRunning)
        {
            var elapsed = _flashClock.Elapsed.TotalSeconds;
            if (elapsed >= FlashDuration.TotalSeconds)
            {
                // Never invalidate from inside Render; just drop the flash state and let
                // the current frame draw without it.
                _flashActive = false;
                _flashClock.Reset();
                UpdateTimer();
                return;
            }

            if (_flashLines.Count == 0)
            {
                _flashLines = ReadRecognizedLines();
            }

            var fade = 1.0 - (elapsed / FlashDuration.TotalSeconds);
            var flashColor = ColorOf(FlashBrush, Color.FromRgb(242, 193, 78));

            for (var index = 0; index < _flashLines.Count; index++)
            {
                // A short stagger makes the highlight read as sweeping down the page.
                var reveal = Math.Clamp((elapsed - (index * 0.045)) / 0.55, 0, 1);
                if (reveal <= 0)
                {
                    continue;
                }

                var alpha = (byte)Math.Clamp(118 * fade * reveal, 0, 255);
                var brush = new SolidColorBrush(Color.FromArgb(alpha, flashColor.R, flashColor.G, flashColor.B));
                var line = _flashLines[index];
                context.DrawRectangle(
                    brush,
                    null,
                    new Rect(
                        line.X * Bounds.Width,
                        line.Y * Bounds.Height,
                        Math.Max(2, line.Width * Bounds.Width),
                        Math.Max(2, line.Height * Bounds.Height)),
                    1.5);
            }
        }
    }

    private void StartFlash()
    {
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        // A page that only now scrolls into view must not replay a flash issued minutes ago.
        if (DataContext is PageViewModel page &&
            DateTimeOffset.Now - page.OcrFlashStartedAt > TimeSpan.FromSeconds(2))
        {
            return;
        }

        _flashLines = ReadRecognizedLines();
        _flashClock.Restart();
        _flashActive = true;
        UpdateTimer();
        InvalidateVisual();
    }

    private void OnTick()
    {
        // End the flash from the timer path, never from inside Render: Avalonia forbids
        // InvalidateVisual while the render pass is running.
        if (_flashActive && _flashClock.Elapsed >= FlashDuration)
        {
            _flashActive = false;
            _flashClock.Reset();
        }

        InvalidateVisual();
        if (!IsScanning && !_flashActive)
        {
            _timer?.Stop();
            _timer = null;
        }
    }

    private void UpdateClock(bool active, bool start)
    {
        if (active && start)
        {
            if (!_scanClock.IsRunning)
            {
                _scanClock.Restart();
            }
        }
        else if (!active)
        {
            _scanClock.Reset();
        }
    }

    private void UpdateTimer()
    {
        var needed = MotionSettings.AnimationsEnabled && (IsScanning || _flashActive);
        if (needed && _timer is null)
        {
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => OnTick());
            _timer.Start();
        }
        else if (!needed && _timer is not null)
        {
            _timer.Stop();
            _timer = null;
        }
    }

    private static Color ColorOf(IBrush? brush, Color fallback) =>
        brush is ISolidColorBrush solid ? solid.Color : fallback;

    /// <summary>
    /// Reads the page's normalized words and merges them into line rectangles. The words
    /// are already in reading order after OCR, so a simple vertical-overlap grouping is
    /// enough to keep the flash on the lines the user just made searchable.
    /// </summary>
    private IReadOnlyList<PdfSearchRect> ReadRecognizedLines()
    {
        if (DataContext is not PageViewModel page || page.Words.Count == 0)
        {
            return [];
        }

        var lines = new List<PdfSearchRect>();
        foreach (var word in page.Words.OrderBy(word => word.Bounds.Y).ThenBy(word => word.Bounds.X))
        {
            var bounds = word.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                continue;
            }

            var merged = false;
            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                var lineCenter = line.Y + (line.Height / 2);
                var wordCenter = bounds.Y + (bounds.Height / 2);
                var tolerance = Math.Max(0.008, Math.Max(line.Height, bounds.Height) * 0.7);
                if (Math.Abs(lineCenter - wordCenter) > tolerance)
                {
                    continue;
                }

                var left = Math.Min(line.X, bounds.X);
                var top = Math.Min(line.Y, bounds.Y);
                var right = Math.Max(line.X + line.Width, bounds.X + bounds.Width);
                var bottom = Math.Max(line.Y + line.Height, bounds.Y + bounds.Height);
                lines[index] = new PdfSearchRect(left, top, right - left, bottom - top);
                merged = true;
                break;
            }

            if (!merged)
            {
                lines.Add(bounds);
            }
        }

        return lines
            .Select(line => new PdfSearchRect(
                Math.Clamp(line.X - 0.004, 0, 1),
                Math.Clamp(line.Y, 0, 1),
                Math.Clamp(line.Width + 0.008, 0, 1),
                Math.Clamp(line.Height, 0, 1)))
            .OrderBy(line => line.Y)
            .ToArray();
    }
}
