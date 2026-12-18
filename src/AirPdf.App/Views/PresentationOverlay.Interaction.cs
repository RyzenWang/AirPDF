using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using AirPdf.App.Services;
using AirPdf.App.ViewModels;
using Path = Avalonia.Controls.Shapes.Path;

namespace AirPdf.App.Views;

public enum PresentationTool
{
    Browse,
    Ink,
    Eraser
}

public partial class PresentationOverlay
{
    private const double MinZoom = 1.0;
    private const double MaxZoom = 4.0;
    private const double StrokeWidthPageUnits = 4.0;
    private const double SelectionPaddingPageUnits = 8.0;
    private const double SelectionHitPaddingPageUnits = 13.0;
    private const double StrokeHitTolerancePageUnits = 11.0;
    private const double EraserRadiusPageUnits = 24.0;
    private const double InkPointSpacingPageUnits = 0.45;
    private const int MaxInkUndo = 80;

    private static readonly double[] ZoomLevels = [1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0];
    private static readonly Cursor HiddenPresentationCursor = new(StandardCursorType.None);
    private static readonly Cursor HandPresentationCursor = new(StandardCursorType.Hand);
    private static readonly Cursor MovePresentationCursor = new(StandardCursorType.SizeAll);

    private enum PresentationGestureKind
    {
        Browse,
        Ink,
        Eraser,
        MoveStroke
    }

    private sealed class InkStroke
    {
        public InkStroke(IEnumerable<Point> points)
        {
            Points = new List<Point>(points);
        }

        public List<Point> Points { get; }

        public InkStroke Clone() => new(Points);
    }

    private sealed class PresentationGesture
    {
        public PresentationGestureKind Kind { get; init; }
        public IPointer Pointer { get; init; } = null!;
        public Point StartAreaPoint { get; init; }
        public Point? StartPagePoint { get; init; }
        public double StartPanX { get; init; }
        public double StartPanY { get; init; }
        public bool Moved { get; set; }
        public bool Changed { get; set; }
        public Dictionary<int, List<InkStroke>>? Before { get; init; }
        public InkStroke? Stroke { get; init; }
        public int StrokeIndex { get; init; } = -1;
        public List<Point>? StartPoints { get; init; }
    }

    private PresentationTool _tool = PresentationTool.Browse;
    private double _zoom = 1;
    private double _panX;
    private double _panY;
    private Dictionary<int, List<InkStroke>> _inkByPage = new();
    private readonly List<Dictionary<int, List<InkStroke>>> _inkUndo = new();
    private int _selectedInk = -1;
    private PresentationGesture? _gesture;
    private Point? _lastPointerAreaPoint;

    public PresentationTool Tool => _tool;

    public double ZoomFactor => _zoom;

    public double PanX => _panX;

    public double PanY => _panY;

    public int SelectedStrokeIndex => _selectedInk;

    public int TemporaryStrokeCount =>
        _inkByPage.Values.Sum(strokes => strokes.Count);

    /// <summary>The page rectangle relative to this overlay, including the current zoom and pan.</summary>
    public Rect CurrentPageBounds
    {
        get
        {
            var local = CurrentViewRectLocal();
            if (local.Width <= 0 || local.Height <= 0)
            {
                return default;
            }

            var origin = PageArea.TranslatePoint(new Point(local.X, local.Y), this) ?? default;
            return new Rect(origin, local.Size);
        }
    }

    private void ResetInteractionForStart()
    {
        _tool = PresentationTool.Browse;
        _zoom = 1;
        _panX = 0;
        _panY = 0;
        _selectedInk = -1;
        _gesture = null;
        _lastPointerAreaPoint = null;
        _inkByPage = new Dictionary<int, List<InkStroke>>();
        _inkUndo.Clear();

        InkLayer.Children.Clear();
        InkLayer.IsVisible = false;
        SelectionBox.IsVisible = false;
        SelectionToolbar.IsVisible = false;
        TempNote.IsVisible = false;
        EraserCursor.IsVisible = false;
        InkCursor.IsVisible = false;
        Cursor = Cursor.Default;
    }

    private void ResetInteractionForClose()
    {
        _gesture = null;
        _lastPointerAreaPoint = null;
        _tool = PresentationTool.Browse;
        _zoom = 1;
        _panX = 0;
        _panY = 0;
        _selectedInk = -1;
        _inkByPage = new Dictionary<int, List<InkStroke>>();
        _inkUndo.Clear();

        InkLayer.Children.Clear();
        InkLayer.IsVisible = false;
        SelectionBox.IsVisible = false;
        SelectionToolbar.IsVisible = false;
        TempNote.IsVisible = false;
        EraserCursor.IsVisible = false;
        InkCursor.IsVisible = false;
    }

    private Dictionary<int, List<InkStroke>> CaptureInkState()
    {
        var copy = new Dictionary<int, List<InkStroke>>();
        foreach (var (page, strokes) in _inkByPage)
        {
            copy[page] = strokes.Select(stroke => stroke.Clone()).ToList();
        }

        return copy;
    }

    private void PushInkUndo()
    {
        PushInkUndo(CaptureInkState());
    }

    private void PushInkUndo(Dictionary<int, List<InkStroke>> snapshot)
    {
        _inkUndo.Add(snapshot);
        if (_inkUndo.Count > MaxInkUndo)
        {
            _inkUndo.RemoveAt(0);
        }
    }

    private List<InkStroke> CurrentInkStrokes()
    {
        if (!_inkByPage.TryGetValue(_pageNumber, out var strokes))
        {
            strokes = new List<InkStroke>();
            _inkByPage[_pageNumber] = strokes;
        }

        return strokes;
    }

    private void UndoInk()
    {
        if (_inkUndo.Count == 0)
        {
            return;
        }

        ClearSelection();
        _inkByPage = _inkUndo[^1];
        _inkUndo.RemoveAt(_inkUndo.Count - 1);
        RefreshInkLayer();
        UpdateUi();
    }

    private void DeleteSelectedStroke()
    {
        if (_selectedInk < 0 || _currentPage is null)
        {
            return;
        }

        var strokes = CurrentInkStrokes();
        if (_selectedInk >= strokes.Count)
        {
            ClearSelection();
            return;
        }

        PushInkUndo();
        strokes.RemoveAt(_selectedInk);
        ClearSelection();
        RefreshInkLayer();
        UpdateUi();
    }

    public void SetTool(PresentationTool tool)
    {
        if (!_isOpen || _transitioning || tool == _tool)
        {
            return;
        }

        if (_status == PresentationStatus.Playing && tool != PresentationTool.Browse)
        {
            PausePlaybackForInteraction();
        }

        _tool = tool;
        if (tool != PresentationTool.Browse)
        {
            ClearSelection();
        }

        UpdateUi();
        UpdateRing();
        RefreshPresentationCursorFromLast();
    }

    private void PausePlaybackForInteraction()
    {
        if (_status != PresentationStatus.Playing)
        {
            return;
        }

        _remainingMilliseconds = Math.Max(0, _deadlineMilliseconds - _clock.Elapsed.TotalMilliseconds);
        _status = PresentationStatus.Paused;
        _idleGeneration++;
        HideHintNow();
        ShowDockNow();
    }

    private void OnToolClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag }
            && Enum.TryParse<PresentationTool>(tag, true, out var tool))
        {
            SetTool(tool);
        }
    }

    private void OnUndoToolClick(object? sender, RoutedEventArgs e) => UndoInk();

    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => ZoomStep(-1);

    private void OnZoomInClick(object? sender, RoutedEventArgs e) => ZoomStep(1);

    private void OnZoomReadoutClick(object? sender, RoutedEventArgs e) => ResetZoom();

    private void OnSelectionDeleteClick(object? sender, RoutedEventArgs e) => DeleteSelectedStroke();

    private void ZoomStep(int direction)
    {
        if (!_isOpen || _transitioning || direction == 0)
        {
            return;
        }

        var index = -1;
        if (direction > 0)
        {
            for (var i = 0; i < ZoomLevels.Length; i++)
            {
                if (ZoomLevels[i] > _zoom + 0.005)
                {
                    index = i;
                    break;
                }
            }
        }
        else
        {
            for (var i = ZoomLevels.Length - 1; i >= 0; i--)
            {
                if (ZoomLevels[i] < _zoom - 0.005)
                {
                    index = i;
                    break;
                }
            }
        }

        if (index < 0)
        {
            return;
        }

        ZoomAt(ZoomLevels[index], new Point(PageArea.Bounds.Width / 2, PageArea.Bounds.Height / 2));
    }

    private void ZoomAt(double nextZoom, Point anchorAreaPoint)
    {
        if (!_isOpen || _transitioning || _currentPage is null || _currentView.Width <= 0)
        {
            return;
        }

        nextZoom = Math.Clamp(nextZoom, MinZoom, MaxZoom);
        if (Math.Abs(nextZoom - _zoom) < 0.0005)
        {
            return;
        }

        var areaWidth = PageArea.Bounds.Width;
        var areaHeight = PageArea.Bounds.Height;
        var oldRect = CurrentViewRectLocal();
        var pageWidth = _currentPage.WidthPoints;
        var pageHeight = _currentPage.HeightPoints;
        if (areaWidth <= 0 || areaHeight <= 0 || pageWidth <= 0 || pageHeight <= 0
            || oldRect.Width <= 0 || oldRect.Height <= 0)
        {
            return;
        }

        var anchorX = (anchorAreaPoint.X - oldRect.X) / oldRect.Width * pageWidth;
        var anchorY = (anchorAreaPoint.Y - oldRect.Y) / oldRect.Height * pageHeight;
        _zoom = nextZoom;
        FitPage(_currentPage, _currentView, _zoom);

        _panX = anchorAreaPoint.X - anchorX / pageWidth * _currentView.Width
                - (areaWidth - _currentView.Width) / 2;
        _panY = anchorAreaPoint.Y - anchorY / pageHeight * _currentView.Height
                - (areaHeight - _currentView.Height) / 2;
        AfterPageLayoutChanged();
        UpdateUi();
    }

    private void ResetZoom()
    {
        if (!_isOpen || _transitioning || _currentPage is null)
        {
            return;
        }

        _zoom = 1;
        _panX = 0;
        _panY = 0;
        FitPage(_currentPage, _currentView, 1);
        AfterPageLayoutChanged();
        UpdateUi();
    }

    private void AfterPageLayoutChanged()
    {
        if (!_isOpen)
        {
            return;
        }

        var width = PageArea.Bounds.Width;
        var height = PageArea.Bounds.Height;
        if (width <= 1 || height <= 1)
        {
            return;
        }

        InkLayer.Width = width;
        InkLayer.Height = height;
        ClampPanToViewport();

        if (_currentPage is not null)
        {
            PositionPageView(_currentView, _panX, _panY);
        }

        if (_incomingPage is not null)
        {
            PositionPageView(_incomingView, 0, 0);
        }

        if (_transitioning)
        {
            InkLayer.IsVisible = false;
            SelectionBox.IsVisible = false;
            SelectionToolbar.IsVisible = false;
            return;
        }

        RefreshInkLayer();
        UpdateSelectionVisuals();
    }

    private void ClampPanToViewport()
    {
        if (_currentPage is null)
        {
            _panX = 0;
            _panY = 0;
            return;
        }

        var maxX = Math.Max(0, (_currentView.Width - PageArea.Bounds.Width) / 2);
        var maxY = Math.Max(0, (_currentView.Height - PageArea.Bounds.Height) / 2);
        _panX = Math.Clamp(_panX, -maxX, maxX);
        _panY = Math.Clamp(_panY, -maxY, maxY);
    }

    private void PositionPageView(PresentationPageView view, double panX, double panY)
    {
        var areaWidth = PageArea.Bounds.Width;
        var areaHeight = PageArea.Bounds.Height;
        Canvas.SetLeft(view, (areaWidth - view.Width) / 2 + panX);
        Canvas.SetTop(view, (areaHeight - view.Height) / 2 + panY);
    }

    private Rect CurrentViewRectLocal()
    {
        if (_currentPage is null || _currentView.Width <= 0 || _currentView.Height <= 0)
        {
            return default;
        }

        return new Rect(
            (PageArea.Bounds.Width - _currentView.Width) / 2 + _panX,
            (PageArea.Bounds.Height - _currentView.Height) / 2 + _panY,
            _currentView.Width,
            _currentView.Height);
    }

    private Point? TryGetPagePoint(Point areaPoint)
    {
        if (_currentPage is null)
        {
            return null;
        }

        var rect = CurrentViewRectLocal();
        if (rect.Width <= 0 || rect.Height <= 0
            || areaPoint.X < rect.X || areaPoint.Y < rect.Y
            || areaPoint.X > rect.Right || areaPoint.Y > rect.Bottom)
        {
            return null;
        }

        return new Point(
            (areaPoint.X - rect.X) / rect.Width * _currentPage.WidthPoints,
            (areaPoint.Y - rect.Y) / rect.Height * _currentPage.HeightPoints);
    }

    private Point PagePointToArea(Point pagePoint)
    {
        var rect = CurrentViewRectLocal();
        return new Point(
            rect.X + pagePoint.X * rect.Width / Math.Max(1, _currentPage?.WidthPoints ?? 1),
            rect.Y + pagePoint.Y * rect.Height / Math.Max(1, _currentPage?.HeightPoints ?? 1));
    }

    private void RefreshInkLayer()
    {
        InkLayer.Children.Clear();
        if (!_isOpen || _transitioning || _currentPage is null)
        {
            InkLayer.IsVisible = false;
            return;
        }

        var rect = CurrentViewRectLocal();
        var pageWidth = _currentPage.WidthPoints;
        var pageHeight = _currentPage.HeightPoints;
        if (rect.Width <= 0 || rect.Height <= 0 || pageWidth <= 0 || pageHeight <= 0)
        {
            InkLayer.IsVisible = false;
            return;
        }

        var brush = this.FindResource("AccentBrush") as IBrush ?? Brushes.OrangeRed;
        var scale = rect.Width / pageWidth;
        var thickness = StrokeWidthPageUnits * scale;
        var strokes = CurrentInkStrokes();

        foreach (var stroke in strokes)
        {
            if (stroke.Points.Count == 0)
            {
                continue;
            }

            var first = PagePointToArea(stroke.Points[0]);
            if (stroke.Points.Count == 1)
            {
                var dot = new Ellipse
                {
                    Width = thickness,
                    Height = thickness,
                    Fill = brush,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(dot, first.X - thickness / 2);
                Canvas.SetTop(dot, first.Y - thickness / 2);
                InkLayer.Children.Add(dot);
                continue;
            }

            var geometry = new StreamGeometry();
            using (var sink = geometry.Open())
            {
                sink.BeginFigure(first, isFilled: false);
                for (var i = 1; i < stroke.Points.Count; i++)
                {
                    sink.LineTo(PagePointToArea(stroke.Points[i]));
                }

                sink.EndFigure(false);
            }

            InkLayer.Children.Add(new Path
            {
                Data = geometry,
                Stroke = brush,
                StrokeThickness = thickness,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            });
        }

        InkLayer.IsVisible = true;
    }

    private static Rect GetStrokeBounds(IReadOnlyList<Point> points)
    {
        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;
        foreach (var point in points)
        {
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
        }

        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    private static double DistanceSquaredToStroke(IReadOnlyList<Point> points, Point p)
    {
        var best = double.PositiveInfinity;
        foreach (var point in points)
        {
            var dx = point.X - p.X;
            var dy = point.Y - p.Y;
            best = Math.Min(best, dx * dx + dy * dy);
        }

        for (var i = 1; i < points.Count; i++)
        {
            var ax = points[i - 1].X;
            var ay = points[i - 1].Y;
            var vx = points[i].X - ax;
            var vy = points[i].Y - ay;
            var length = vx * vx + vy * vy;
            var t = length > 0.000001 ? ((p.X - ax) * vx + (p.Y - ay) * vy) / length : 0;
            t = Math.Clamp(t, 0, 1);
            var dx = ax + vx * t - p.X;
            var dy = ay + vy * t - p.Y;
            best = Math.Min(best, dx * dx + dy * dy);
        }

        return best;
    }

    private int HitStroke(Point pagePoint)
    {
        var strokes = CurrentInkStrokes();
        for (var i = strokes.Count - 1; i >= 0; i--)
        {
            if (DistanceSquaredToStroke(strokes[i].Points, pagePoint)
                <= StrokeHitTolerancePageUnits * StrokeHitTolerancePageUnits)
            {
                return i;
            }
        }

        return -1;
    }

    private bool RemoveStrokesAt(Point pagePoint)
    {
        var strokes = CurrentInkStrokes();
        var changed = false;
        for (var i = strokes.Count - 1; i >= 0; i--)
        {
            if (DistanceSquaredToStroke(strokes[i].Points, pagePoint)
                <= EraserRadiusPageUnits * EraserRadiusPageUnits)
            {
                strokes.RemoveAt(i);
                changed = true;
            }
        }

        return changed;
    }

    private bool IsInsideSelection(Point pagePoint)
    {
        if (_selectedInk < 0)
        {
            return false;
        }

        var strokes = CurrentInkStrokes();
        if (_selectedInk >= strokes.Count)
        {
            return false;
        }

        var bounds = GetStrokeBounds(strokes[_selectedInk].Points);
        bounds = bounds.Inflate(SelectionHitPaddingPageUnits);
        return bounds.Contains(pagePoint);
    }

    private void UpdateSelectionVisuals()
    {
        if (!_isOpen || _transitioning || _currentPage is null || _selectedInk < 0)
        {
            SelectionBox.IsVisible = false;
            SelectionToolbar.IsVisible = false;
            return;
        }

        var strokes = CurrentInkStrokes();
        if (_selectedInk >= strokes.Count)
        {
            ClearSelection();
            return;
        }

        var rect = CurrentViewRectLocal();
        if (rect.Width <= 0 || rect.Height <= 0 || _currentPage.WidthPoints <= 0)
        {
            SelectionBox.IsVisible = false;
            SelectionToolbar.IsVisible = false;
            return;
        }

        var bounds = GetStrokeBounds(strokes[_selectedInk].Points);
        var scale = rect.Width / _currentPage.WidthPoints;
        var padding = SelectionPaddingPageUnits * scale;
        var left = rect.X + bounds.X * scale - padding;
        var top = rect.Y + bounds.Y * scale - padding;
        var width = Math.Max(12, bounds.Width * scale + padding * 2);
        var height = Math.Max(12, bounds.Height * scale + padding * 2);
        SelectionBox.Width = width;
        SelectionBox.Height = height;
        Canvas.SetLeft(SelectionBox, left);
        Canvas.SetTop(SelectionBox, top);
        SelectionBox.IsVisible = true;

        SelectionToolbar.IsVisible = true;
        SelectionToolbar.Measure(Size.Infinity);
        var toolbarSize = SelectionToolbar.DesiredSize;
        var toolbarWidth = toolbarSize.Width > 0 ? toolbarSize.Width : 130;
        var toolbarHeight = toolbarSize.Height > 0 ? toolbarSize.Height : 38;
        var areaWidth = PageArea.Bounds.Width;
        var areaHeight = PageArea.Bounds.Height;
        var toolbarLeft = Math.Clamp(left + width / 2 - toolbarWidth / 2, 8, Math.Max(8, areaWidth - toolbarWidth - 8));
        var toolbarTop = top + height + 8;
        if (toolbarTop + toolbarHeight > areaHeight - 4)
        {
            toolbarTop = Math.Max(4, top - toolbarHeight - 8);
        }

        Canvas.SetLeft(SelectionToolbar, toolbarLeft);
        Canvas.SetTop(SelectionToolbar, toolbarTop);
    }

    private void ClearSelection()
    {
        if (_selectedInk < 0 && !SelectionBox.IsVisible && !SelectionToolbar.IsVisible)
        {
            return;
        }

        _selectedInk = -1;
        SelectionBox.IsVisible = false;
        SelectionToolbar.IsVisible = false;
        UpdateInteractionHint();
    }

    private void SelectStroke(int index)
    {
        var strokes = CurrentInkStrokes();
        if (index < 0 || index >= strokes.Count)
        {
            ClearSelection();
            return;
        }

        _selectedInk = index;
        UpdateSelectionVisuals();
        UpdateInteractionHint();
    }

    private void UpdateInteractionHint()
    {
        if (_localization is not { } localization)
        {
            return;
        }

        HintSpaceText.Text = localization.T(_status switch
        {
            PresentationStatus.Playing => "L.PresentHintPause",
            PresentationStatus.Paused => "L.PresentHintResume",
            _ => "L.PresentHintAutoPlay"
        });
        HintEscText.Text = localization.T(_selectedInk >= 0
            ? "L.PresentHintCancelSelection"
            : _tool != PresentationTool.Browse
                ? "L.PresentHintBack"
                : "L.PresentHintExit");
    }

    private void UpdateInteractionUi()
    {
        SetClass(BrowseToolButton, "active", _tool == PresentationTool.Browse);
        SetClass(InkToolButton, "active", _tool == PresentationTool.Ink);
        SetClass(EraserToolButton, "active", _tool == PresentationTool.Eraser);
        UndoToolButton.IsEnabled = _inkUndo.Count > 0;
        TempNote.IsVisible = _isOpen && _tool != PresentationTool.Browse && !_transitioning;
        ZoomReadoutText.Text = Math.Round(_zoom * 100).ToString(CultureInfo.InvariantCulture) + "%";
        ZoomOutButton.IsEnabled = _zoom > 1.001;
        ZoomInButton.IsEnabled = _zoom < MaxZoom - 0.001;
        UpdateInteractionHint();
    }

    private void UpdatePresentationDensity()
    {
        var compact = Bounds.Width < 1000;
        BrowseToolLabel.IsVisible = !compact;
        InkToolLabel.IsVisible = !compact;
        EraserToolLabel.IsVisible = !compact;
        UndoToolLabel.IsVisible = !compact;
    }

    private bool TryBeginPresentationPointer(PointerPressedEventArgs e)
    {
        if (!_isOpen || _transitioning || _intervalMenuOpen)
        {
            return false;
        }

        if (e.Source is Visual source
            && (IsInside(source, Dock) || IsInside(source, IntervalPopover) || IsInside(source, SelectionToolbar)))
        {
            return false;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return false;
        }

        var areaPoint = e.GetPosition(PageArea);
        if (areaPoint.X < 0 || areaPoint.Y < 0
            || areaPoint.X > PageArea.Bounds.Width || areaPoint.Y > PageArea.Bounds.Height)
        {
            return false;
        }

        _lastPointerAreaPoint = areaPoint;
        var pagePoint = TryGetPagePoint(areaPoint);
        PresentationGesture? gesture = null;

        if (_tool == PresentationTool.Ink)
        {
            if (pagePoint is not { } p)
            {
                return false;
            }

            PushInkUndo();
            var stroke = new InkStroke(new[] { p });
            CurrentInkStrokes().Add(stroke);
            gesture = new PresentationGesture
            {
                Kind = PresentationGestureKind.Ink,
                Pointer = e.Pointer,
                StartAreaPoint = areaPoint,
                StartPagePoint = p,
                Stroke = stroke
            };
            RefreshInkLayer();
        }
        else if (_tool == PresentationTool.Eraser)
        {
            if (pagePoint is not { } p)
            {
                return false;
            }

            gesture = new PresentationGesture
            {
                Kind = PresentationGestureKind.Eraser,
                Pointer = e.Pointer,
                StartAreaPoint = areaPoint,
                StartPagePoint = p,
                Before = CaptureInkState()
            };
            if (RemoveStrokesAt(p))
            {
                gesture.Changed = true;
                RefreshInkLayer();
            }
        }
        else
        {
            if (_selectedInk >= 0 && pagePoint is { } selectedPoint && IsInsideSelection(selectedPoint))
            {
                var selected = CurrentInkStrokes()[_selectedInk];
                gesture = new PresentationGesture
                {
                    Kind = PresentationGestureKind.MoveStroke,
                    Pointer = e.Pointer,
                    StartAreaPoint = areaPoint,
                    StartPagePoint = selectedPoint,
                    Before = CaptureInkState(),
                    StrokeIndex = _selectedInk,
                    StartPoints = selected.Points.ToList()
                };
            }
            else
            {
                gesture = new PresentationGesture
                {
                    Kind = PresentationGestureKind.Browse,
                    Pointer = e.Pointer,
                    StartAreaPoint = areaPoint,
                    StartPagePoint = pagePoint,
                    StartPanX = _panX,
                    StartPanY = _panY
                };
            }
        }

        _gesture = gesture;
        e.Pointer.Capture(this);
        UpdateUi();
        ApplyPresentationCursor(areaPoint);
        return true;
    }

    private bool HandlePresentationPointerMoved(PointerEventArgs e)
    {
        if (_gesture is null || !ReferenceEquals(e.Pointer, _gesture.Pointer))
        {
            return false;
        }

        var areaPoint = e.GetPosition(PageArea);
        var pagePoint = TryGetPagePoint(areaPoint);
        switch (_gesture.Kind)
        {
            case PresentationGestureKind.Ink when pagePoint is { } inkPoint:
            {
                var stroke = _gesture.Stroke;
                if (stroke is not null)
                {
                    var last = stroke.Points[^1];
                    if (Math.Sqrt(
                            (inkPoint.X - last.X) * (inkPoint.X - last.X)
                            + (inkPoint.Y - last.Y) * (inkPoint.Y - last.Y)) >= InkPointSpacingPageUnits)
                    {
                        stroke.Points.Add(inkPoint);
                        RefreshInkLayer();
                    }
                }

                break;
            }
            case PresentationGestureKind.Eraser when pagePoint is { } eraserPoint:
                if (RemoveStrokesAt(eraserPoint))
                {
                    _gesture.Changed = true;
                    RefreshInkLayer();
                }

                break;
            case PresentationGestureKind.Browse:
            {
                if (!_gesture.Moved
                    && Math.Sqrt(
                        (areaPoint.X - _gesture.StartAreaPoint.X) * (areaPoint.X - _gesture.StartAreaPoint.X)
                        + (areaPoint.Y - _gesture.StartAreaPoint.Y) * (areaPoint.Y - _gesture.StartAreaPoint.Y)) > 4)
                {
                    _gesture.Moved = true;
                }

                if (_gesture.Moved && _zoom > 1.001)
                {
                    _panX = _gesture.StartPanX + (areaPoint.X - _gesture.StartAreaPoint.X);
                    _panY = _gesture.StartPanY + (areaPoint.Y - _gesture.StartAreaPoint.Y);
                    ClampPanToViewport();
                    PositionPageView(_currentView, _panX, _panY);
                    RefreshInkLayer();
                    UpdateSelectionVisuals();
                }

                break;
            }
            case PresentationGestureKind.MoveStroke:
            {
                var strokes = CurrentInkStrokes();
                if (_gesture.StrokeIndex < 0 || _gesture.StrokeIndex >= strokes.Count || _gesture.StartPoints is null)
                {
                    break;
                }

                var scale = CurrentViewRectLocal().Width / Math.Max(1, _currentPage?.WidthPoints ?? 1);
                if (scale <= 0)
                {
                    break;
                }

                var rawDx = (areaPoint.X - _gesture.StartAreaPoint.X) / scale;
                var rawDy = (areaPoint.Y - _gesture.StartAreaPoint.Y) / scale;
                var bounds = GetStrokeBounds(_gesture.StartPoints);
                var dx = Math.Max(-bounds.X, Math.Min((_currentPage?.WidthPoints ?? 0) - (bounds.X + bounds.Width), rawDx));
                var dy = Math.Max(-bounds.Y, Math.Min((_currentPage?.HeightPoints ?? 0) - (bounds.Y + bounds.Height), rawDy));
                var stroke = strokes[_gesture.StrokeIndex];
                for (var i = 0; i < stroke.Points.Count && i < _gesture.StartPoints.Count; i++)
                {
                    stroke.Points[i] = new Point(
                        _gesture.StartPoints[i].X + dx,
                        _gesture.StartPoints[i].Y + dy);
                }

                if (Math.Sqrt(
                        (areaPoint.X - _gesture.StartAreaPoint.X) * (areaPoint.X - _gesture.StartAreaPoint.X)
                        + (areaPoint.Y - _gesture.StartAreaPoint.Y) * (areaPoint.Y - _gesture.StartAreaPoint.Y)) > 2)
                {
                    _gesture.Moved = true;
                }

                if (_gesture.Moved)
                {
                    RefreshInkLayer();
                    UpdateSelectionVisuals();
                }

                break;
            }
        }

        return true;
    }

    private void CompleteGesture()
    {
        var gesture = _gesture;
        if (gesture is null)
        {
            return;
        }

        _gesture = null;
        switch (gesture.Kind)
        {
            case PresentationGestureKind.Eraser when gesture.Changed && gesture.Before is not null:
                PushInkUndo(gesture.Before);
                break;
            case PresentationGestureKind.Browse when !gesture.Moved:
            {
                var hit = gesture.StartPagePoint is { } p ? HitStroke(p) : -1;
                if (hit >= 0)
                {
                    SelectStroke(hit);
                }
                else
                {
                    ClearSelection();
                }

                break;
            }
            case PresentationGestureKind.MoveStroke when gesture.Moved && gesture.Before is not null:
                PushInkUndo(gesture.Before);
                break;
        }

        UpdateUi();
        RefreshPresentationCursorFromLast();
    }

    private void OnPresentationPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_gesture is null || !ReferenceEquals(e.Pointer, _gesture.Pointer))
        {
            return;
        }

        CompleteGesture();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnPresentationPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        var gesture = _gesture;
        if (gesture is null)
        {
            return;
        }

        _gesture = null;
        var shouldRecord = gesture.Kind switch
        {
            PresentationGestureKind.Eraser => gesture.Changed,
            PresentationGestureKind.MoveStroke => gesture.Moved,
            _ => false
        };
        if (shouldRecord && gesture.Before is not null)
        {
            // Keep completed movement/erase work undoable even if capture was lost before release.
            PushInkUndo(gesture.Before);
        }

        UpdateUi();
        RefreshPresentationCursorFromLast();
    }

    private void OnPresentationPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!_isOpen || _transitioning || _intervalMenuOpen || _currentPage is null)
        {
            return;
        }

        if (e.Source is Visual source
            && (IsInside(source, Dock) || IsInside(source, IntervalPopover) || IsInside(source, SelectionToolbar)))
        {
            return;
        }

        if (Math.Abs(e.Delta.Y) < 0.001)
        {
            return;
        }

        var factor = e.Delta.Y > 0 ? 1.12 : 1 / 1.12;
        ZoomAt(_zoom * factor, e.GetPosition(PageArea));
        e.Handled = true;
    }

    private void UpdatePresentationCursor(PointerEventArgs e)
    {
        var source = e.Source as Visual;
        var overUi = source is not null
                     && (IsInside(source, Dock)
                         || IsInside(source, IntervalPopover)
                         || IsInside(source, SelectionToolbar));
        var areaPoint = e.GetPosition(PageArea);
        var insideArea = !overUi
                         && areaPoint.X >= 0 && areaPoint.Y >= 0
                         && areaPoint.X <= PageArea.Bounds.Width
                         && areaPoint.Y <= PageArea.Bounds.Height;
        _lastPointerAreaPoint = insideArea ? areaPoint : null;
        if (!insideArea)
        {
            InkCursor.IsVisible = false;
            EraserCursor.IsVisible = false;
            Cursor = Cursor.Default;
            return;
        }

        ApplyPresentationCursor(areaPoint);
    }

    private void ApplyPresentationCursor(Point areaPoint)
    {
        InkCursor.IsVisible = false;
        EraserCursor.IsVisible = false;

        if (_tool == PresentationTool.Ink)
        {
            Cursor = HiddenPresentationCursor;
            InkCursor.IsVisible = true;
            Canvas.SetLeft(InkCursor, areaPoint.X - 4);
            Canvas.SetTop(InkCursor, areaPoint.Y - 20);
            return;
        }

        if (_tool == PresentationTool.Eraser)
        {
            Cursor = HiddenPresentationCursor;
            EraserCursor.IsVisible = true;
            Canvas.SetLeft(EraserCursor, areaPoint.X - 26);
            Canvas.SetTop(EraserCursor, areaPoint.Y - 26);
            return;
        }

        var pagePoint = TryGetPagePoint(areaPoint);
        if (_selectedInk >= 0 && pagePoint is { } p && IsInsideSelection(p))
        {
            Cursor = MovePresentationCursor;
            return;
        }

        Cursor = _zoom > 1.001 ? HandPresentationCursor : Cursor.Default;
    }

    private void RefreshPresentationCursorFromLast()
    {
        if (_lastPointerAreaPoint is { } point)
        {
            ApplyPresentationCursor(point);
        }
        else
        {
            InkCursor.IsVisible = false;
            EraserCursor.IsVisible = false;
            Cursor = Cursor.Default;
        }
    }

    private void EnterInteractionPageTurn()
    {
        ClearSelection();
        _zoom = 1;
        _panX = 0;
        _panY = 0;
        InkLayer.IsVisible = false;
        SelectionBox.IsVisible = false;
        SelectionToolbar.IsVisible = false;
        if (_currentPage is not null)
        {
            FitPage(_currentPage, _currentView, 1);
            PositionPageView(_currentView, 0, 0);
        }
    }

    private void FinishInteractionPageTurn()
    {
        AfterPageLayoutChanged();
        UpdateInteractionUi();
    }
}
