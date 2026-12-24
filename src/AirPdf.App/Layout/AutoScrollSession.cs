using Avalonia;

namespace AirPdf.App.Layout;

/// <summary>Which way the reader is currently pulling the automatic scroll.</summary>
public enum AutoScrollDirection
{
    None,
    Up,
    Down
}

/// <summary>The document boundary that is currently limiting an active gesture.</summary>
public enum AutoScrollEdge
{
    None,
    Top,
    Bottom
}

/// <summary>The three glow strengths used to hint at the target speed.</summary>
public enum AutoScrollSpeedBand
{
    None,
    Slow,
    Medium,
    Fast
}

/// <summary>The vertical offset to apply after one animation tick.</summary>
public readonly record struct AutoScrollTickResult(double Offset, bool OffsetChanged);

/// <summary>
/// The state machine behind middle-button autoscroll. It is deliberately independent of
/// Avalonia's controls and clocks: the window supplies pointer positions and monotonic time,
/// and this type decides direction, speed, boundaries, and when the HUD should sleep.
/// </summary>
/// <remarks>
/// Only the pointer's vertical offset from the anchor matters. A small dead zone lets the
/// reader return to the middle and pause without leaving the gesture. While the page is
/// actually scrolling, two seconds without a meaningful pointer move puts the HUD to sleep;
/// a move of more than two DIP in any direction wakes it again without moving the anchor.
/// Neutral (paused) and boundary states never sleep.
/// </remarks>
public sealed class AutoScrollSession
{
    public const double DeadZone = 12;
    public const double FullSpeedDistance = 300;
    public const double MaxSpeed = 960;
    public const double SpeedResponseSeconds = 0.08;
    public const double StopResponseSeconds = 0.02;
    public const double IdleHideSeconds = 2;
    public const double RevealDistance = 2;

    private const double MinimumStoppedSpeed = 10;
    private const double MaxTickSeconds = 0.05;

    private Point _lastInputPoint;
    private TimeSpan _lastMoveAt;
    private TimeSpan _lastTickAt;

    public bool IsActive { get; private set; }

    public bool IsHidden { get; private set; }

    public AutoScrollDirection Direction { get; private set; }

    public AutoScrollEdge Edge { get; private set; }

    public double TargetSpeed { get; private set; }

    public double CurrentSpeed { get; private set; }

    public Point Anchor { get; private set; }

    /// <summary>The last pointer position that counted as real movement.</summary>
    public Point Pointer { get; private set; }

    public AutoScrollSpeedBand SpeedBand => SpeedBandFor(TargetSpeed);

    public static AutoScrollDirection DirectionFor(double deltaY) =>
        deltaY < -DeadZone
            ? AutoScrollDirection.Up
            : deltaY > DeadZone
                ? AutoScrollDirection.Down
                : AutoScrollDirection.None;

    /// <summary>
    /// Signed target speed in DIP/s. Above the anchor is negative (scrolling toward the
    /// start of the document); below it is positive (scrolling forward).
    /// </summary>
    public static double TargetSpeedFor(double deltaY)
    {
        var distance = Math.Abs(deltaY);
        if (distance <= DeadZone)
        {
            return 0;
        }

        var fraction = Math.Clamp(
            (distance - DeadZone) / (FullSpeedDistance - DeadZone),
            0,
            1);
        return Math.Sign(deltaY) * MaxSpeed * fraction;
    }

    public static AutoScrollSpeedBand SpeedBandFor(double speed)
    {
        var magnitude = Math.Abs(speed);
        if (magnitude <= 0)
        {
            return AutoScrollSpeedBand.None;
        }

        return magnitude < MaxSpeed * 0.36
            ? AutoScrollSpeedBand.Slow
            : magnitude < MaxSpeed * 0.68
                ? AutoScrollSpeedBand.Medium
                : AutoScrollSpeedBand.Fast;
    }

    /// <summary>
    /// Follows a new target speed with a short exponential ease. Releasing the target uses
    /// a faster time constant so the page stops promptly instead of coasting.
    /// </summary>
    public static double AdvanceSpeed(double current, double target, double seconds)
    {
        if (!double.IsFinite(current) || !double.IsFinite(target) || seconds <= 0)
        {
            return double.IsFinite(current) ? current : 0;
        }

        var response = 1 - Math.Exp(-seconds / (target == 0 ? StopResponseSeconds : SpeedResponseSeconds));
        var next = current + (target - current) * response;
        return target == 0 && Math.Abs(next) < MinimumStoppedSpeed ? 0 : next;
    }

    public void Begin(Point anchor, TimeSpan now)
    {
        IsActive = true;
        IsHidden = false;
        Direction = AutoScrollDirection.None;
        Edge = AutoScrollEdge.None;
        TargetSpeed = 0;
        CurrentSpeed = 0;
        Anchor = anchor;
        Pointer = anchor;
        _lastInputPoint = anchor;
        _lastMoveAt = now;
        _lastTickAt = now;
    }

    /// <summary>
    /// Records a pointer position. Returns false when the move was below the 2 DIP reveal
    /// threshold; such a move neither wakes the HUD nor resets its idle countdown.
    /// </summary>
    public bool Move(Point pointer, TimeSpan now)
    {
        if (!IsActive)
        {
            return false;
        }

        var dx = pointer.X - _lastInputPoint.X;
        var dy = pointer.Y - _lastInputPoint.Y;
        if (dx * dx + dy * dy <= RevealDistance * RevealDistance)
        {
            return false;
        }

        _lastInputPoint = pointer;
        Pointer = pointer;
        _lastMoveAt = now;
        IsHidden = false;

        var deltaY = pointer.Y - Anchor.Y;
        Direction = DirectionFor(deltaY);
        TargetSpeed = TargetSpeedFor(deltaY);

        // Changing speed in the same direction at a boundary keeps the boundary label
        // steady. Changing direction or returning to neutral releases it immediately.
        var staysAtCurrentEdge =
            (Edge == AutoScrollEdge.Top && Direction == AutoScrollDirection.Up) ||
            (Edge == AutoScrollEdge.Bottom && Direction == AutoScrollDirection.Down);
        if (Direction == AutoScrollDirection.None || !staysAtCurrentEdge)
        {
            Edge = AutoScrollEdge.None;
        }

        return true;
    }

    /// <summary>
    /// Advances the gesture by the elapsed monotonic time. <paramref name="offset"/> is the
    /// current vertical scroll offset; the returned offset has already been clamped to the
    /// document's extent.
    /// </summary>
    public AutoScrollTickResult Tick(
        TimeSpan now,
        double offset,
        double extent,
        double viewport)
    {
        if (!IsActive)
        {
            return new AutoScrollTickResult(offset, false);
        }

        var seconds = (now - _lastTickAt).TotalSeconds;
        _lastTickAt = now;
        seconds = Math.Clamp(seconds, 0, MaxTickSeconds);

        CurrentSpeed = AdvanceSpeed(CurrentSpeed, TargetSpeed, seconds);

        if (!double.IsFinite(offset))
        {
            offset = 0;
        }

        var maxOffset = Math.Max(0, Finite(extent) - Finite(viewport));
        var before = offset;
        var next = Math.Clamp(before + CurrentSpeed * seconds, 0, maxOffset);

        if (next != before)
        {
            Edge = AutoScrollEdge.None;
        }
        else if (TargetSpeed != 0 && CurrentSpeed != 0)
        {
            // The pointer asks for more movement but the scroll offset is pinned to one end.
            // Keep the gesture alive: moving back toward the middle can reverse it at once.
            Edge = TargetSpeed > 0 ? AutoScrollEdge.Bottom : AutoScrollEdge.Top;
            CurrentSpeed = 0;
        }
        else if (TargetSpeed == 0)
        {
            Edge = AutoScrollEdge.None;
            CurrentSpeed = 0;
        }

        if (Edge != AutoScrollEdge.None)
        {
            // The edge label is the only state feedback at the end of a document. Bring
            // the HUD back even if it had gone to sleep on the way here.
            IsHidden = false;
        }

        if (!IsHidden &&
            Direction != AutoScrollDirection.None &&
            Edge == AutoScrollEdge.None &&
            (now - _lastMoveAt).TotalSeconds >= IdleHideSeconds)
        {
            IsHidden = true;
        }

        return new AutoScrollTickResult(next, next != before);
    }

    public void End()
    {
        IsActive = false;
        IsHidden = false;
        Direction = AutoScrollDirection.None;
        Edge = AutoScrollEdge.None;
        TargetSpeed = 0;
        CurrentSpeed = 0;
        Anchor = default;
        Pointer = default;
        _lastInputPoint = default;
        _lastMoveAt = TimeSpan.Zero;
        _lastTickAt = TimeSpan.Zero;
    }

    private static double Finite(double value) =>
        double.IsFinite(value) ? Math.Max(0, value) : 0;
}
