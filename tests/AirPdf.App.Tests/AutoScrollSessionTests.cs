using AirPdf.App.Layout;
using Avalonia;
using Xunit;

namespace AirPdf.App.Tests;

/// <summary>
/// The pure state machine behind middle-button autoscroll. Position, time, and scroll
/// extents are supplied by the test, so direction, the dead zone, clamping, and the idle
/// sleep rule can be pinned without a window or a real clock.
/// </summary>
public sealed class AutoScrollSessionTests
{
    private static readonly Point Anchor = new(100, 200);
    private static TimeSpan Ms(double value) => TimeSpan.FromMilliseconds(value);

    [Theory]
    [InlineData(-300, AutoScrollDirection.Up)]
    [InlineData(-13, AutoScrollDirection.Up)]
    [InlineData(-12, AutoScrollDirection.None)]
    [InlineData(0, AutoScrollDirection.None)]
    [InlineData(12, AutoScrollDirection.None)]
    [InlineData(13, AutoScrollDirection.Down)]
    [InlineData(300, AutoScrollDirection.Down)]
    public void Direction_UsesTheTwelveDipDeadZone(double deltaY, AutoScrollDirection expected) =>
        Assert.Equal(expected, AutoScrollSession.DirectionFor(deltaY));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(12, 0)]
    [InlineData(60, 160)]
    [InlineData(120, 360)]
    [InlineData(200, 626.6666667)]
    [InlineData(300, 960)]
    [InlineData(1200, 960)]
    public void TargetSpeed_IsLinearThenCapped(double deltaY, double expected) =>
        Assert.Equal(expected, AutoScrollSession.TargetSpeedFor(deltaY), 5);

    [Fact]
    public void TargetSpeed_IsSignedByDirection()
    {
        Assert.Equal(-160, AutoScrollSession.TargetSpeedFor(-60), 5);
        Assert.Equal(160, AutoScrollSession.TargetSpeedFor(60), 5);
    }

    [Fact]
    public void SpeedBand_IsNoneForZeroAndRisesThroughThreeBands()
    {
        Assert.Equal(AutoScrollSpeedBand.None, AutoScrollSession.SpeedBandFor(0));
        Assert.Equal(AutoScrollSpeedBand.Slow, AutoScrollSession.SpeedBandFor(100));
        Assert.Equal(AutoScrollSpeedBand.Medium, AutoScrollSession.SpeedBandFor(500));
        Assert.Equal(AutoScrollSpeedBand.Fast, AutoScrollSession.SpeedBandFor(900));
    }

    [Fact]
    public void Begin_StartsNeutralAndStationary()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);

        Assert.True(session.IsActive);
        Assert.Equal(AutoScrollDirection.None, session.Direction);
        Assert.Equal(AutoScrollEdge.None, session.Edge);
        Assert.Equal(0, session.TargetSpeed);
        Assert.Equal(0, session.CurrentSpeed);
        Assert.False(session.IsHidden);

        var result = session.Tick(Ms(3000), offset: 0, extent: 5000, viewport: 700);
        Assert.Equal(0, result.Offset);
        Assert.False(result.OffsetChanged);
        Assert.False(session.IsHidden);
    }

    [Fact]
    public void Move_BelowTheDeadZoneStaysNeutral()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);

        Assert.True(session.Move(new Point(105, 200), Ms(10)));
        Assert.Equal(AutoScrollDirection.None, session.Direction);
        Assert.Equal(0, session.TargetSpeed);
    }

    [Fact]
    public void Move_OutOfTheDeadZoneSetsDirectionAndTarget()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);

        Assert.True(session.Move(new Point(100, 340), Ms(10)));
        Assert.Equal(AutoScrollDirection.Down, session.Direction);
        Assert.Equal(426.6666667, session.TargetSpeed, 5);

        Assert.True(session.Move(new Point(100, 100), Ms(20)));
        Assert.Equal(AutoScrollDirection.Up, session.Direction);
        Assert.Equal(-293.3333333, session.TargetSpeed, 5);
    }

    [Fact]
    public void SmallMoves_AreIgnoredForDirectionAndForIdleCountdown()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);
        Assert.True(session.Move(new Point(100, 340), Ms(10)));

        Assert.False(session.Move(new Point(101, 340), Ms(1000)));
        Assert.False(session.Move(new Point(102, 340), Ms(1500)));

        // Only a move strictly beyond the 2 DIP threshold updates the input and timer.
        Assert.True(session.Move(new Point(102.1, 340), Ms(2000)));
        Assert.Equal(426.6666667, session.TargetSpeed, 5);
    }

    [Fact]
    public void Tick_ScrollsDownAndStoresBoundaryAtTheEnd()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);
        Assert.True(session.Move(new Point(100, 340), Ms(16)));

        var result = session.Tick(Ms(32), offset: 0, extent: 5000, viewport: 700);
        Assert.True(result.OffsetChanged);
        Assert.True(result.Offset > 0);
        Assert.Equal(AutoScrollEdge.None, session.Edge);

        var afterMove = result.Offset;
        var end = session.Tick(Ms(48), offset: 5000 - 700, extent: 5000, viewport: 700);
        Assert.False(end.OffsetChanged);
        Assert.Equal(5000 - 700, end.Offset);
        Assert.Equal(AutoScrollEdge.Bottom, session.Edge);
        Assert.Equal(0, session.CurrentSpeed);
        Assert.True(session.IsActive);
        Assert.True(afterMove > 0);
    }

    [Fact]
    public void Tick_ScrollsUpAndStoresBoundaryAtTheStart()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);
        Assert.True(session.Move(new Point(100, 60), Ms(16)));

        var result = session.Tick(Ms(32), offset: 0, extent: 5000, viewport: 700);
        Assert.Equal(0, result.Offset);
        Assert.Equal(AutoScrollEdge.Top, session.Edge);
        Assert.True(session.IsActive);

        // Reversing immediately works without starting a new gesture.
        Assert.True(session.Move(new Point(100, 340), Ms(48)));
        Assert.Equal(AutoScrollEdge.None, session.Edge);
        var reversed = session.Tick(Ms(64), offset: 0, extent: 5000, viewport: 700);
        Assert.True(reversed.OffsetChanged);
        Assert.True(reversed.Offset > 0);
    }

    [Fact]
    public void ReachingTheEdge_ClearsHiddenAndShowsTheBoundaryState()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);
        Assert.True(session.Move(new Point(100, 500), Ms(16)));
        session.Tick(Ms(32), offset: 0, extent: 5000, viewport: 700);
        session.Tick(Ms(2100), offset: 100, extent: 5000, viewport: 700);
        Assert.True(session.IsHidden);

        var result = session.Tick(Ms(2200), offset: 5000 - 700, extent: 5000, viewport: 700);
        Assert.False(result.OffsetChanged);
        Assert.Equal(AutoScrollEdge.Bottom, session.Edge);
        Assert.False(session.IsHidden);
        Assert.True(session.IsActive);
    }

    [Fact]
    public void IdleForTwoSeconds_HidesOnlyWhileScrolling()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);
        Assert.True(session.Move(new Point(100, 340), Ms(100)));
        session.Tick(Ms(200), offset: 0, extent: 1_000_000, viewport: 700);
        Assert.False(session.IsHidden);

        session.Tick(Ms(2099), offset: 100, extent: 1_000_000, viewport: 700);
        Assert.False(session.IsHidden);

        session.Tick(Ms(2100), offset: 200, extent: 1_000_000, viewport: 700);
        Assert.True(session.IsHidden);
        Assert.True(session.IsActive);
        Assert.Equal(AutoScrollDirection.Down, session.Direction);
    }

    [Fact]
    public void Hiding_DoesNotStopTheScroll()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);
        Assert.True(session.Move(new Point(100, 500), Ms(100)));

        var beforeHide = session.Tick(Ms(300), offset: 0, extent: 1_000_000, viewport: 700).Offset;
        session.Tick(Ms(2200), offset: beforeHide, extent: 1_000_000, viewport: 700);
        Assert.True(session.IsHidden);

        var afterHide = session.Tick(Ms(2300), offset: beforeHide, extent: 1_000_000, viewport: 700);
        Assert.True(afterHide.OffsetChanged);
        Assert.True(afterHide.Offset > beforeHide);
        Assert.True(session.IsActive);
    }

    [Fact]
    public void MovingMoreThanTwoDip_WakesAndKeepsTheOriginalAnchor()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);
        Assert.True(session.Move(new Point(100, 340), Ms(100)));
        session.Tick(Ms(300), offset: 0, extent: 1_000_000, viewport: 700);
        session.Tick(Ms(2200), offset: 50, extent: 1_000_000, viewport: 700);
        Assert.True(session.IsHidden);

        // A sub-threshold jitter does not wake it.
        Assert.False(session.Move(new Point(101, 340), Ms(2300)));
        Assert.True(session.IsHidden);

        // Four DIP sideways is enough to wake it, while the anchor stays put.
        Assert.True(session.Move(new Point(104, 340), Ms(2400)));
        Assert.False(session.IsHidden);
        Assert.Equal(Anchor, session.Anchor);
        Assert.True(session.IsActive);
        Assert.Equal(AutoScrollDirection.Down, session.Direction);

        session.Tick(Ms(4400), offset: 100, extent: 1_000_000, viewport: 700);
        Assert.True(session.IsHidden);
    }

    [Fact]
    public void NeutralAndBoundaryStates_NeverAutoHide()
    {
        var neutral = new AutoScrollSession();
        neutral.Begin(Anchor, TimeSpan.Zero);
        Assert.True(neutral.Move(new Point(105, 200), Ms(10)));
        neutral.Tick(Ms(5000), offset: 0, extent: 5000, viewport: 700);
        Assert.False(neutral.IsHidden);
        Assert.Equal(AutoScrollDirection.None, neutral.Direction);

        var boundary = new AutoScrollSession();
        boundary.Begin(Anchor, TimeSpan.Zero);
        Assert.True(boundary.Move(new Point(100, 500), Ms(10)));
        boundary.Tick(Ms(30), offset: 5000 - 700, extent: 5000, viewport: 700);
        Assert.Equal(AutoScrollEdge.Bottom, boundary.Edge);
        boundary.Tick(Ms(5000), offset: 5000 - 700, extent: 5000, viewport: 700);
        Assert.False(boundary.IsHidden);
        Assert.Equal(AutoScrollEdge.Bottom, boundary.Edge);
    }

    [Fact]
    public void End_ClearsEveryPieceOfGestureState()
    {
        var session = new AutoScrollSession();
        session.Begin(Anchor, TimeSpan.Zero);
        Assert.True(session.Move(new Point(100, 500), Ms(16)));
        session.Tick(Ms(32), offset: 0, extent: 5000, viewport: 700);
        session.End();

        Assert.False(session.IsActive);
        Assert.False(session.IsHidden);
        Assert.Equal(AutoScrollDirection.None, session.Direction);
        Assert.Equal(AutoScrollEdge.None, session.Edge);
        Assert.Equal(0, session.TargetSpeed);
        Assert.Equal(0, session.CurrentSpeed);
        Assert.Equal(default, session.Anchor);
    }
}
