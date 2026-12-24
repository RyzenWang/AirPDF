using AirPdf.App.Layout;
using AirPdf.App.Services;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AirPdf.App.Controls;

/// <summary>
/// The visual layer for middle-button autoscroll. It is deliberately non-hit-testable:
/// the pointer keeps reaching the page underneath while the anchor follows the viewport.
/// </summary>
public partial class AutoScrollHud : UserControl
{
    private const double AnchorSize = 34;
    private const double AnchorRadius = AnchorSize / 2;
    private const double AnchorGap = 9;

    private Point _anchor;
    private Size _viewport;
    private (AutoScrollDirection Direction, AutoScrollSpeedBand Band, AutoScrollEdge Edge, bool Hidden)? _lastState;

    public AutoScrollHud()
    {
        InitializeComponent();

        if (MotionSettings.AnimationsEnabled)
        {
            Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(120),
                    Easing = new CubicEaseOut()
                }
            };
            HintLayer.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(140),
                    Easing = new CubicEaseOut()
                }
            };
            Halo.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(120),
                    Easing = new CubicEaseOut()
                }
            };
        }
    }

    /// <summary>Shows the layer at a fresh anchor while the page itself stays still.</summary>
    public void ShowAt(Point anchor, Size viewport)
    {
        _anchor = anchor;
        _viewport = viewport;
        _lastState = null;

        Canvas.SetLeft(AnchorBorder, anchor.X - AnchorRadius);
        Canvas.SetTop(AnchorBorder, anchor.Y - AnchorRadius);

        IsVisible = true;
        EdgeTag.IsVisible = false;
        HintLayer.Opacity = 0;
        Update(AutoScrollDirection.None, AutoScrollSpeedBand.None, AutoScrollEdge.None, hidden: false);
    }

    public void Dismiss()
    {
        IsVisible = false;
        Opacity = 0;
        HintLayer.Opacity = 0;
        EdgeTag.IsVisible = false;
        EdgeMark.IsVisible = false;
        _lastState = null;
    }

    /// <summary>
    /// Applies the state of the gesture. Repeating the same state is free, so the main
    /// window can call this after every tick while a gesture is active.
    /// </summary>
    public void Update(
        AutoScrollDirection direction,
        AutoScrollSpeedBand band,
        AutoScrollEdge edge,
        bool hidden)
    {
        var state = (direction, band, edge, hidden);
        if (_lastState == state)
        {
            return;
        }

        _lastState = state;
        var lit = direction != AutoScrollDirection.None || edge != AutoScrollEdge.None;

        AnchorBorder.Classes.Set("lit", lit);
        AnchorBorder.Classes.Set("edge", edge != AutoScrollEdge.None);
        AnchorDot.Classes.Set("lit", lit);

        ArrowUp.Classes.Set("lit", lit);
        ArrowDown.Classes.Set("lit", lit);
        ArrowUp.Classes.Set("primary", direction == AutoScrollDirection.Up);
        ArrowDown.Classes.Set("primary", direction == AutoScrollDirection.Down);
        ArrowUp.Classes.Set("edge", edge != AutoScrollEdge.None);
        ArrowDown.Classes.Set("edge", edge != AutoScrollEdge.None);

        EdgeMark.IsVisible = edge != AutoScrollEdge.None;
        if (edge != AutoScrollEdge.None)
        {
            EdgeMark.VerticalAlignment = edge == AutoScrollEdge.Top
                ? VerticalAlignment.Top
                : VerticalAlignment.Bottom;
            EdgeMark.Margin = edge == AutoScrollEdge.Top
                ? new Thickness(0, 5, 0, 0)
                : new Thickness(0, 0, 0, 5);
        }

        UpdateHalo(band);
        UpdateEdgeTag(edge);
        Opacity = hidden ? 0 : 1;
    }

    /// <summary>Shows the two-line first-use hint next to the anchor.</summary>
    public void ShowFirstHint()
    {
        HintBubble.Measure(new Size(264, double.PositiveInfinity));
        var desired = HintBubble.DesiredSize;
        var width = desired.Width;
        var height = desired.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var above = _anchor.Y - AnchorRadius - AnchorGap - height >= 4;
        if (!above && _anchor.Y + AnchorRadius + AnchorGap + height > _viewport.Height - 4)
        {
            above = true;
        }

        var top = above
            ? _anchor.Y - AnchorRadius - AnchorGap - height
            : _anchor.Y + AnchorRadius + AnchorGap;
        top = Math.Clamp(top, 4, Math.Max(4, _viewport.Height - height - 4));

        var center = Math.Clamp(
            _anchor.X,
            width / 2 + 8,
            Math.Max(width / 2 + 8, _viewport.Width - width / 2 - 8));
        var left = center - width / 2;

        Canvas.SetLeft(HintBubble, left);
        Canvas.SetTop(HintBubble, top);

        var caretX = Math.Clamp(_anchor.X - 5, left + 10, Math.Max(left + 10, left + width - 20));
        HintCaret.Data = StreamGeometry.Parse(above ? "M0 0 L10 0 L5 5 Z" : "M0 5 L10 5 L5 0 Z");
        Canvas.SetLeft(HintCaret, caretX);
        Canvas.SetTop(HintCaret, above ? top + height - 1 : top - 4);

        HintCaret.IsVisible = true;
        HintLayer.Opacity = 1;
    }

    public void HideHint()
    {
        HintLayer.Opacity = 0;
    }

    private void UpdateHalo(AutoScrollSpeedBand band)
    {
        var (size, opacity) = band switch
        {
            AutoScrollSpeedBand.Slow => (34 + 4, 0.09),
            AutoScrollSpeedBand.Medium => (34 + 8, 0.14),
            AutoScrollSpeedBand.Fast => (34 + 12, 0.18),
            _ => (34 + 6, 0.12)
        };

        Halo.Width = size;
        Halo.Height = size;
        Halo.Opacity = opacity;
        Canvas.SetLeft(Halo, _anchor.X - size / 2);
        Canvas.SetTop(Halo, _anchor.Y - size / 2);
    }

    private void UpdateEdgeTag(AutoScrollEdge edge)
    {
        if (edge == AutoScrollEdge.None)
        {
            EdgeTag.IsVisible = false;
            return;
        }

        var key = edge == AutoScrollEdge.Top ? "L.AutoScrollAtTop" : "L.AutoScrollAtBottom";
        EdgeText.Text = this.FindResource(key) as string ?? key;
        EdgeTag.IsVisible = true;

        EdgeTag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = EdgeTag.DesiredSize;
        var left = _anchor.X + 27;
        if (left + size.Width > _viewport.Width - 4)
        {
            left = _anchor.X - 27 - size.Width;
        }

        var top = Math.Clamp(
            _anchor.Y - size.Height / 2,
            4,
            Math.Max(4, _viewport.Height - size.Height - 4));
        Canvas.SetLeft(EdgeTag, left);
        Canvas.SetTop(EdgeTag, top);
    }
}
