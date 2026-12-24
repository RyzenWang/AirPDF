using System.Diagnostics;
using AirPdf.App.Layout;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AirPdf.App.Views;

/// <summary>
/// Middle-button autoscroll: input routing, timer ticks, HUD updates and the small amount
/// of text/announcement state that belongs to the window rather than the session.
/// </summary>
public partial class MainWindow
{
    private readonly AutoScrollSession _autoScroll = new();
    private readonly Stopwatch _autoScrollClock = Stopwatch.StartNew();
    private DispatcherTimer? _autoScrollTimer;
    private IPointer? _autoScrollPointer;
    private bool _autoScrollHintShown;
    private string? _autoScrollAnnouncementKey;

    internal AutoScrollSession AutoScrollSession => _autoScroll;

    private void InitializeAutoScroll()
    {
        _autoScrollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _autoScrollTimer.Tick += OnAutoScrollTick;
        Deactivated += (_, _) => EndAutoScroll();
    }

    /// <summary>
    /// Handles middle-click entry and the presses that end an active gesture before the
    /// selection/ink handlers ever see them. A right-click ends quietly so its normal menu
    /// still opens; a left-click is consumed so stopping cannot select text or hit a link.
    /// </summary>
    private bool HandleAutoScrollPointerPressed(PointerPressedEventArgs e)
    {
        var properties = e.GetCurrentPoint(this).Properties;

        if (_autoScroll.IsActive)
        {
            if (properties.IsLeftButtonPressed || properties.IsMiddleButtonPressed)
            {
                e.Handled = true;
                EndAutoScroll();
                return true;
            }

            if (properties.IsRightButtonPressed)
            {
                EndAutoScroll();
                return false;
            }

            return false;
        }

        if (!properties.IsMiddleButtonPressed ||
            properties.IsLeftButtonPressed ||
            properties.IsRightButtonPressed ||
            e.KeyModifiers != KeyModifiers.None ||
            e.Pointer.Type != PointerType.Mouse ||
            _presentationActive ||
            !_viewModel.IsDocumentOpen ||
            _isSelectingText ||
            _selectionPressInProgress ||
            _inkStroke is not null ||
            _erasing is not null ||
            IsTextDraftOpen ||
            !IsInsidePageList(e.Source) ||
            IsInsideScrollBar(e.Source) ||
            !new Rect(PagesList.Bounds.Size).Contains(e.GetPosition(PagesList)))
        {
            return false;
        }

        var viewer = PagesList.Viewer;
        if (viewer is null || viewer.Extent.Height - viewer.Viewport.Height <= 0.5)
        {
            return false;
        }

        StartAutoScroll(e, e.GetPosition(PagesList), viewer);
        e.Handled = true;
        return true;
    }

    private void StartAutoScroll(PointerPressedEventArgs e, Point anchor, ScrollViewer viewer)
    {
        _autoScroll.Begin(anchor, _autoScrollClock.Elapsed);
        _autoScrollPointer = e.Pointer;
        e.Pointer.Capture(PagesList);

        // The pointer is now owned by the gesture, so a stale link hand must not linger.
        _linkCursorActive = false;
        RefreshPointerCursor();

        AutoScrollOverlay.ShowAt(anchor, PagesList.Bounds.Size);

        if (!_autoScrollHintShown)
        {
            _autoScrollHintShown = true;
            AutoScrollOverlay.ShowFirstHint();
            DispatcherTimer.RunOnce(
                () =>
                {
                    if (_autoScroll.IsActive)
                    {
                        AutoScrollOverlay.HideHint();
                    }
                },
                TimeSpan.FromMilliseconds(3800));
        }
        else
        {
            AutoScrollOverlay.HideHint();
        }

        UpdateAutoScrollFeedback();
        if (_autoScrollTimer is { IsEnabled: false })
        {
            _autoScrollTimer.Start();
        }
    }

    private void HandleAutoScrollPointerMoved(PointerEventArgs e)
    {
        if (!_autoScroll.IsActive)
        {
            return;
        }

        if (_autoScrollPointer is not null && !ReferenceEquals(e.Pointer, _autoScrollPointer))
        {
            return;
        }

        var position = e.GetPosition(PagesList);
        _lastPointerPosition = e.GetPosition(this);

        if (!new Rect(PagesList.Bounds.Size).Contains(position))
        {
            EndAutoScroll();
            e.Handled = true;
            return;
        }

        if (_autoScroll.Move(position, _autoScrollClock.Elapsed))
        {
            AutoScrollOverlay.HideHint();
        }

        UpdateAutoScrollFeedback();
        e.Handled = true;
    }

    private void OnAutoScrollTick(object? sender, EventArgs e)
    {
        if (!_autoScroll.IsActive)
        {
            _autoScrollTimer?.Stop();
            return;
        }

        if (_presentationActive || !_viewModel.IsDocumentOpen || PagesList.Viewer is not { } viewer)
        {
            EndAutoScroll();
            return;
        }

        var result = _autoScroll.Tick(
            _autoScrollClock.Elapsed,
            viewer.Offset.Y,
            viewer.Extent.Height,
            viewer.Viewport.Height);

        if (result.OffsetChanged)
        {
            // Only the Y component belongs to autoscroll. Leaving X alone matters when the
            // reader is zoomed past the window width and has scrolled sideways.
            viewer.SetCurrentValue(
                ScrollViewer.OffsetProperty,
                new Vector(viewer.Offset.X, result.Offset));
        }

        UpdateAutoScrollFeedback();
    }

    private void EndAutoScroll()
    {
        if (!_autoScroll.IsActive)
        {
            return;
        }

        _autoScroll.End();
        _autoScrollTimer?.Stop();

        var pointer = _autoScrollPointer;
        _autoScrollPointer = null;
        pointer?.Capture(null);

        _linkCursorActive = false;
        RefreshPointerCursor();

        AutoScrollOverlay.Dismiss();
        AnnounceAutoScroll("L.AutoScrollEnded");
    }

    /// <summary>True when a key press was consumed by ending the gesture (Escape).</summary>
    private bool HandleAutoScrollKeyDown(KeyEventArgs e)
    {
        if (!_autoScroll.IsActive)
        {
            return false;
        }

        if (e.Key is Key.LeftShift or Key.RightShift or
            Key.LeftCtrl or Key.RightCtrl or
            Key.LeftAlt or Key.RightAlt or
            Key.LWin or Key.RWin)
        {
            return false;
        }

        var escape = e.Key == Key.Escape;
        if (escape)
        {
            e.Handled = true;
        }

        EndAutoScroll();
        return escape;
    }

    private void UpdateAutoScrollFeedback()
    {
        if (!_autoScroll.IsActive)
        {
            AutoScrollOverlay.Dismiss();
            AnnounceAutoScroll("L.AutoScrollEnded");
            return;
        }

        AutoScrollOverlay.Update(
            _autoScroll.Direction,
            _autoScroll.SpeedBand,
            _autoScroll.Edge,
            _autoScroll.IsHidden);

        var announcement = _autoScroll.Edge switch
        {
            AutoScrollEdge.Top => "L.AutoScrollAtTopAnnouncement",
            AutoScrollEdge.Bottom => "L.AutoScrollAtBottomAnnouncement",
            _ when _autoScroll.Direction == AutoScrollDirection.None => "L.AutoScrollOn",
            _ when _autoScroll.IsHidden && _autoScroll.Direction == AutoScrollDirection.Down => "L.AutoScrollHiddenDown",
            _ when _autoScroll.IsHidden => "L.AutoScrollHiddenUp",
            _ when _autoScroll.Direction == AutoScrollDirection.Down => "L.AutoScrollDown",
            _ => "L.AutoScrollUp"
        };
        AnnounceAutoScroll(announcement);
    }

    private void AnnounceAutoScroll(string key)
    {
        if (string.Equals(_autoScrollAnnouncementKey, key, StringComparison.Ordinal))
        {
            return;
        }

        _autoScrollAnnouncementKey = key;
        AutoScrollAnnouncement.Text = _services.Localization.T(key);
    }

    private static bool IsInsideScrollBar(object? source)
    {
        Visual? visual = source as Visual;
        while (visual is not null)
        {
            if (visual is ScrollBar)
            {
                return true;
            }

            visual = visual.GetVisualParent() as Visual;
        }

        return false;
    }
}
