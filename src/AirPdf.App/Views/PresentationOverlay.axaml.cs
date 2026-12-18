using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AirPdf.App.Services;
using AirPdf.App.ViewModels;
using AirPdf.App.Rendering;

namespace AirPdf.App.Views;

public enum PresentationStatus
{
    Manual,
    Playing,
    Paused,
    Ended
}

/// <summary>
/// Full-screen, single-page presentation with automatic page turning. The overlay owns the
/// presentation-only controls and state machine; the window is responsible for entering the
/// OS full-screen state, isolating reader input and restoring the previous window state.
/// </summary>
public partial class PresentationOverlay : UserControl
{
    public const int DefaultIntervalMilliseconds = 2000;

    private const int IdleHideMilliseconds = 2400;
    private const int InitialChromeMilliseconds = 4200;
    private const int TransitionOutMilliseconds = 150;
    private const int TransitionInDelayMilliseconds = 100;
    private const int TransitionInMilliseconds = 220;
    private const double HorizontalSlideDistance = 34;
    private const double OldPageSlideDistance = -22;

    private static readonly int[] SupportedIntervals = [2000, 5000, 10000, 15000];

    private readonly DispatcherTimer _tickTimer;
    private readonly Stopwatch _clock = new();
    private LocalizationService? _localization;
    private Func<int, PageViewModel?>? _pageFactory;
    private PresentationPageView _currentView;
    private PresentationPageView _incomingView;
    private PageViewModel? _currentPage;
    private PageViewModel? _incomingPage;
    private CancellationTokenSource? _transitionCancellation;
    private int _pageNumber;
    private int _pageCount;
    private int _intervalMilliseconds = DefaultIntervalMilliseconds;
    private double _remainingMilliseconds = DefaultIntervalMilliseconds;
    private double _deadlineMilliseconds;
    private PresentationStatus _status = PresentationStatus.Paused;
    private bool _isOpen;
    private bool _transitioning;
    private bool _intervalMenuOpen;
    private int _idleGeneration;
    private int _hintGeneration;
    private int _dockVisibilityGeneration;
    private int _transitionGeneration;
    private bool _localizationSubscribed;

    public PresentationOverlay()
    {
        InitializeComponent();
        _currentView = SlideA;
        _incomingView = SlideB;

        if (MotionSettings.AnimationsEnabled)
        {
            Dock.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(140),
                    Easing = new CubicEaseOut()
                }
            };
            KeyHint.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(180),
                    Easing = new CubicEaseOut()
                }
            };
        }

        _tickTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _tickTimer.Tick += OnTick;

        PageArea.SizeChanged += (_, _) => OnPageAreaSizeChanged();
        AddHandler(PointerMovedEvent, OnOverlayPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnOverlayPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnPresentationPointerReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, OnPresentationPointerCaptureLost, RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, OnPresentationPointerWheel, RoutingStrategies.Tunnel);
    }

    /// <summary>Raised when the user presses Exit, Esc or F11.</summary>
    public event EventHandler? ExitRequested;

    public bool IsOpen => _isOpen;

    public PresentationStatus Status => _status;

    public int CurrentPageNumber => _pageNumber;

    public int PageCount => _pageCount;

    public int IntervalMilliseconds => _intervalMilliseconds;

    public double RemainingMilliseconds => Math.Max(0, _remainingMilliseconds);

    public bool IsTransitioning => _transitioning;

    public bool IsIntervalMenuOpen => _intervalMenuOpen;

    public bool IsDockVisible => Dock.IsVisible;

    public bool IsKeyHintVisible => KeyHint.IsVisible;

    public PageViewModel? CurrentSlidePage => _currentPage;

    /// <summary>
    /// Starts a fresh presentation at <paramref name="startPage"/>. Interval options reset
    /// to the default 2 seconds. <paramref name="pageFactory"/> builds independent page view
    /// models, one page at a time; the overlay disposes those it no longer shows.
    /// </summary>
    public void Start(
        int startPage,
        int pageCount,
        Func<int, PageViewModel?> pageFactory,
        LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(pageFactory);
        ArgumentNullException.ThrowIfNull(localization);

        if (pageCount < 1)
        {
            return;
        }

        if (_isOpen)
        {
            Close();
        }

        UnsubscribeLocalization();
        _localization = localization;
        _localization.LanguageChanged += OnLanguageChanged;
        _localizationSubscribed = true;

        _pageFactory = pageFactory;
        _pageCount = pageCount;
        _pageNumber = Math.Clamp(startPage, 1, pageCount);
        _intervalMilliseconds = DefaultIntervalMilliseconds;
        _remainingMilliseconds = DefaultIntervalMilliseconds;
        _deadlineMilliseconds = 0;
        _status = PresentationStatus.Manual;
        _isOpen = true;
        _transitioning = false;
        _intervalMenuOpen = false;
        _idleGeneration++;
        _hintGeneration++;
        _transitionGeneration++;
        _transitionCancellation?.Cancel();
        _transitionCancellation?.Dispose();
        _transitionCancellation = null;

        IntervalPopover.IsVisible = false;
        Dock.IsVisible = false;
        KeyHint.IsVisible = false;
        SlideA.IsVisible = false;
        SlideB.IsVisible = false;
        SlideA.Opacity = 0;
        SlideB.Opacity = 0;
        SlideA.RenderTransform = null;
        SlideB.RenderTransform = null;
        SlideA.Transitions = new Transitions();
        SlideB.Transitions = new Transitions();
        ResetInteractionForStart();

        _currentView = SlideA;
        _incomingView = SlideB;
        IsVisible = true;

        // Realise the stage before sizing the first page so it renders at its final size
        // straight away (no first-frame zoom correction).
        UpdateLayout();
        UpdatePresentationDensity();
        LoadInitialPage();
        FitPages();
        RefreshLocalization();

        _clock.Restart();
        _tickTimer.Start();

        ShowDockNow();
        ShowInitialHint();

        UpdateUi();
        Focus();
    }

    /// <summary>Hides the overlay and releases timers and page bitmaps.</summary>
    public void Close()
    {
        if (!_isOpen)
        {
            IsVisible = false;
            return;
        }

        _isOpen = false;
        _tickTimer.Stop();
        _idleGeneration++;
        _hintGeneration++;
        _transitionGeneration++;
        _transitionCancellation?.Cancel();
        _transitionCancellation?.Dispose();
        _transitionCancellation = null;
        _transitioning = false;
        _intervalMenuOpen = false;
        IntervalPopover.IsVisible = false;
        HideHintNow();
        KeyHint.IsVisible = false;
        KeyHint.Opacity = 0;
        Dock.IsVisible = false;

        _currentView.DataContext = null;
        _incomingView.DataContext = null;
        _currentView.IsVisible = false;
        _incomingView.IsVisible = false;
        _currentView.RenderTransform = null;
        _incomingView.RenderTransform = null;
        _currentView.Transitions = new Transitions();
        _incomingView.Transitions = new Transitions();

        _currentPage?.Dispose();
        _incomingPage?.Dispose();
        _currentPage = null;
        _incomingPage = null;

        UnsubscribeLocalization();
        _pageFactory = null;
        ResetInteractionForClose();
        Cursor = Cursor.Default;
        IsVisible = false;
    }

    /// <summary>Requests that the window leave presentation mode (Exit button, Esc, F11).</summary>
    public void RequestExit()
    {
        if (_isOpen)
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Handles a key while the presentation owns input. Returns true when the key is consumed.
    /// While the interval popover is open, Tab / Enter / Space are left to the focused option
    /// so its radio list remains keyboard-operable; playback shortcuts stay inactive there.
    /// </summary>
    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (!_isOpen)
        {
            return false;
        }

        if (e.Key == Key.Escape)
        {
            if (_intervalMenuOpen)
            {
                CloseIntervalMenu();
            }
            else if (_selectedInk >= 0)
            {
                ClearSelection();
            }
            else if (_tool != PresentationTool.Browse)
            {
                SetTool(PresentationTool.Browse);
            }
            else
            {
                RequestExit();
            }

            return true;
        }

        if (e.Key == Key.F11)
        {
            RequestExit();
            return true;
        }

        if (_intervalMenuOpen)
        {
            if (e.Key is Key.Tab or Key.Enter or Key.Space)
            {
                return false;
            }

            return true;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (ctrl && e.Key == Key.Z)
        {
            UndoInk();
            return true;
        }

        if (e.Key is Key.Delete or Key.Back)
        {
            if (_selectedInk >= 0)
            {
                DeleteSelectedStroke();
            }

            return true;
        }

        switch (e.Key)
        {
            case Key.Space:
                TogglePause();
                return true;
            case Key.Enter when _status == PresentationStatus.Ended:
                Replay();
                return true;
            case Key.Left:
            case Key.PageUp:
                Navigate(-1);
                return true;
            case Key.Right:
            case Key.PageDown:
                Navigate(1);
                return true;
            case Key.P:
                SetTool(PresentationTool.Ink);
                return true;
            case Key.E:
                SetTool(PresentationTool.Eraser);
                return true;
            case Key.V:
                SetTool(PresentationTool.Browse);
                return true;
            case Key.OemPlus:
            case Key.Add:
                ZoomStep(1);
                return true;
            case Key.OemMinus:
            case Key.Subtract:
                ZoomStep(-1);
                return true;
            case Key.D0:
                ResetZoom();
                return true;
            default:
                // Swallow every other reader shortcut (zoom, search, open, save…) while the
                // presentation is running. F5 is deliberately not a re-entry key here.
                return true;
        }
    }

    /// <summary>Opens the interval popover and suspends the current countdown.</summary>
    public void OpenIntervalMenu()
    {
        if (!_isOpen || _status == PresentationStatus.Ended || _transitioning || _intervalMenuOpen)
        {
            return;
        }

        if (_status == PresentationStatus.Playing)
        {
            _remainingMilliseconds = Math.Max(0, _deadlineMilliseconds - _clock.Elapsed.TotalMilliseconds);
        }

        _intervalMenuOpen = true;
        _idleGeneration++;
        HideHintNow();
        UpdateRing();

        IntervalPopover.IsVisible = true;
        UpdateUi();
        UpdateLayout();
        PositionIntervalPopover();

        var button = OptionButtonFor(_intervalMilliseconds);
        button?.Focus();
    }

    /// <summary>Closes the interval popover and resumes from the frozen remaining time.</summary>
    public void CloseIntervalMenu()
    {
        if (!_intervalMenuOpen)
        {
            IntervalPopover.IsVisible = false;
            return;
        }

        _intervalMenuOpen = false;
        IntervalPopover.IsVisible = false;

        if (_status == PresentationStatus.Playing && !_transitioning)
        {
            _deadlineMilliseconds = _clock.Elapsed.TotalMilliseconds + _remainingMilliseconds;
        }

        UpdateUi();
        UpdateRing();

        if (_status == PresentationStatus.Playing && !_transitioning)
        {
            ArmDockHide(IdleHideMilliseconds);
        }

        Focus();
    }

    /// <summary>Changes the per-page dwell interval (2, 5, 10 or 15 seconds).</summary>
    public void SetIntervalMilliseconds(int milliseconds)
    {
        if (!_isOpen
            || _status == PresentationStatus.Ended
            || !SupportedIntervals.Contains(milliseconds))
        {
            return;
        }

        _intervalMilliseconds = milliseconds;
        _remainingMilliseconds = milliseconds;

        if (_intervalMenuOpen)
        {
            // Closing the popover restarts the countdown with the new interval when playing.
            CloseIntervalMenu();
        }
        else
        {
            if (_status == PresentationStatus.Playing && !_transitioning)
            {
                _deadlineMilliseconds = _clock.Elapsed.TotalMilliseconds + _remainingMilliseconds;
            }

            UpdateUi();
            UpdateRing();
            if (_status == PresentationStatus.Playing && !_transitioning)
            {
                ArmDockHide(IdleHideMilliseconds);
            }
        }
    }

    /// <summary>Pauses or resumes; at the end state it restarts from page 1.</summary>
    public void TogglePause()
    {
        if (!_isOpen || _transitioning || _intervalMenuOpen)
        {
            return;
        }

        if (_status == PresentationStatus.Ended
            || (_status == PresentationStatus.Manual && _pageNumber >= _pageCount))
        {
            Replay();
            return;
        }

        if (_status == PresentationStatus.Playing)
        {
            _remainingMilliseconds = Math.Max(0, _deadlineMilliseconds - _clock.Elapsed.TotalMilliseconds);
            _status = PresentationStatus.Paused;
            _idleGeneration++;
            HideHintNow();
            ShowDockNow();
            UpdateUi();
            UpdateRing();
        }
        else
        {
            ClearSelection();
            if (_tool != PresentationTool.Browse)
            {
                SetTool(PresentationTool.Browse);
            }

            _status = PresentationStatus.Playing;
            _deadlineMilliseconds = _clock.Elapsed.TotalMilliseconds + _remainingMilliseconds;
            HideHintNow();
            ShowDockNow();
            UpdateUi();
            UpdateRing();
            ArmDockHide(IdleHideMilliseconds);
        }
    }

    /// <summary>Moves one page forward or backward, resetting the dwell after it lands.</summary>
    public void Navigate(int delta)
    {
        if (!_isOpen || _transitioning || delta == 0)
        {
            return;
        }

        if (_intervalMenuOpen)
        {
            CloseIntervalMenu();
        }

        var target = _pageNumber + delta;
        if (target < 1 || target > _pageCount)
        {
            return;
        }

        if (_status == PresentationStatus.Ended)
        {
            _status = PresentationStatus.Paused;
            _remainingMilliseconds = _intervalMilliseconds;
        }

        HideHintNow();
        ShowDockNow();
        if (_status == PresentationStatus.Playing)
        {
            ArmDockHide(IdleHideMilliseconds);
        }

        _ = BeginTransitionAsync(target, delta < 0 ? -1 : 1, fromAuto: false);
    }

    /// <summary>Starts again from page 1 after the end state.</summary>
    public void Replay()
    {
        if (!_isOpen
            || _transitioning
            || _pageCount <= 1
            || _pageNumber < _pageCount
            || _status is not (PresentationStatus.Ended or PresentationStatus.Manual))
        {
            return;
        }

        ClearSelection();
        if (_tool != PresentationTool.Browse)
        {
            SetTool(PresentationTool.Browse);
        }

        _status = PresentationStatus.Playing;
        _remainingMilliseconds = _intervalMilliseconds;
        HideHintNow();
        ShowDockNow();
        UpdateUi();
        _ = BeginTransitionAsync(1, -1, fromAuto: false);
    }

    // ---------------------------------------------------------------------
    // Page loading, fitting and release
    // ---------------------------------------------------------------------

    private void LoadInitialPage()
    {
        if (_pageFactory is null)
        {
            return;
        }

        var page = _pageFactory(_pageNumber);
        _currentPage = page;
        if (page is not null)
        {
            FitPage(page, _currentView, _zoom);
            _currentView.DataContext = page;
            _currentView.Opacity = 1;
            _currentView.ZIndex = 10;
            _currentView.RenderTransform = null;
            _currentView.IsVisible = true;
        }

        if (_pageNumber < _pageCount && _status != PresentationStatus.Ended)
        {
            PrepareIncoming(_pageNumber + 1, 1);
        }
        else
        {
            _incomingView.IsVisible = false;
        }
    }

    private void PrepareIncoming(int pageNumber, int direction)
    {
        DiscardIncoming();

        if (_pageFactory is null || pageNumber < 1 || pageNumber > _pageCount)
        {
            _incomingView.IsVisible = false;
            return;
        }

        var page = _pageFactory(pageNumber);
        if (page is null)
        {
            _incomingView.IsVisible = false;
            return;
        }

        _incomingPage = page;
        FitPage(page, _incomingView, 1);
        _incomingView.DataContext = page;
        _incomingView.Opacity = 0;
        _incomingView.ZIndex = 0;
        _incomingView.RenderTransform = new TranslateTransform { X = direction * HorizontalSlideDistance };
        _incomingView.IsVisible = true;
    }

    private void DiscardIncoming()
    {
        _incomingView.DataContext = null;
        _incomingView.IsVisible = false;
        _incomingView.RenderTransform = null;
        _incomingPage?.Dispose();
        _incomingPage = null;
    }

    private void OnPageAreaSizeChanged()
    {
        if (!_isOpen)
        {
            return;
        }

        UpdatePresentationDensity();
        FitPages();
        if (_intervalMenuOpen)
        {
            PositionIntervalPopover();
        }
    }

    private void FitPages()
    {
        if (!_isOpen)
        {
            return;
        }

        if (_currentPage is not null)
        {
            FitPage(_currentPage, _currentView, _zoom);
        }

        if (_incomingPage is not null)
        {
            FitPage(_incomingPage, _incomingView, 1);
        }

        AfterPageLayoutChanged();
    }

    private void FitPage(PageViewModel page, PresentationPageView view, double zoomFactor)
    {
        var width = PageArea.Bounds.Width;
        var height = PageArea.Bounds.Height;
        if (width <= 1 || height <= 1)
        {
            return;
        }

        var pageWidth = page.WidthPoints * PageViewModel.PixelsPerPointAt100;
        var pageHeight = page.HeightPoints * PageViewModel.PixelsPerPointAt100;
        if (pageWidth <= 0 || pageHeight <= 0)
        {
            return;
        }

        var scale = Math.Min(width / pageWidth, height / pageHeight) * Math.Max(MinZoom, zoomFactor);
        if (double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0)
        {
            return;
        }

        page.ApplyZoom(scale);
        view.Width = page.DisplayWidth;
        view.Height = page.DisplayHeight;
        PositionPageView(view, 0, 0);
    }

    // ---------------------------------------------------------------------
    // Countdown and page transitions
    // ---------------------------------------------------------------------

    private void OnTick(object? sender, EventArgs e)
    {
        if (!_isOpen
            || _status != PresentationStatus.Playing
            || _intervalMenuOpen
            || _transitioning)
        {
            return;
        }

        _remainingMilliseconds = Math.Max(0, _deadlineMilliseconds - _clock.Elapsed.TotalMilliseconds);
        UpdateRing();

        if (_remainingMilliseconds > 0.001)
        {
            return;
        }

        _remainingMilliseconds = 0;
        UpdateRing();

        if (_pageNumber < _pageCount)
        {
            _ = BeginTransitionAsync(_pageNumber + 1, 1, fromAuto: true);
        }
        else
        {
            EnterEnded();
        }
    }

    private void EnterEnded()
    {
        if (!_isOpen)
        {
            return;
        }

        ClearSelection();
        _status = PresentationStatus.Ended;
        _remainingMilliseconds = 0;
        _idleGeneration++;
        _intervalMenuOpen = false;
        IntervalPopover.IsVisible = false;
        HideHintNow();
        ShowDockNow();
        UpdateUi();
        UpdateRing();
    }

    private async Task BeginTransitionAsync(int target, int direction, bool fromAuto)
    {
        if (!_isOpen
            || _transitioning
            || target < 1
            || target > _pageCount
            || target == _pageNumber)
        {
            return;
        }

        _transitioning = true;
        EnterInteractionPageTurn();
        var generation = ++_transitionGeneration;
        var cancellation = new CancellationTokenSource();
        _transitionCancellation = cancellation;
        var token = cancellation.Token;

        var outgoing = _currentView;
        var incoming = _incomingView;
        var oldPage = _currentPage;

        try
        {
            if (_incomingPage is null || _incomingPage.Number != target)
            {
                PrepareIncoming(target, direction);
            }

            var incomingPage = _incomingPage;
            if (incomingPage is null)
            {
                return;
            }

            // If the prefetched page is still rasterising, wait for its first bitmap rather
            // than fading a blank page in. The page indicator moves only once both are ready.
            await WaitForPageImageAsync(incomingPage, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();

            if (!_isOpen || generation != _transitionGeneration)
            {
                return;
            }

            _pageNumber = target;
            _remainingMilliseconds = _intervalMilliseconds;
            UpdateUi();

            ResetForTransition(outgoing);
            ResetForTransition(incoming);
            outgoing.ZIndex = 5;
            incoming.ZIndex = 4;

            var outTransform = new TranslateTransform { X = 0 };
            var inTransform = new TranslateTransform { X = direction * HorizontalSlideDistance };
            outgoing.RenderTransform = outTransform;
            incoming.RenderTransform = inTransform;
            incoming.Opacity = 0;
            outgoing.Opacity = 1;
            incoming.IsVisible = true;
            outgoing.IsVisible = true;

            if (!MotionSettings.AnimationsEnabled)
            {
                incoming.Opacity = 1;
                outTransform.X = 0;
                inTransform.X = 0;
                FinishTransition(generation, outgoing, incoming, oldPage, fromAuto);
                return;
            }

            var outEasing = new SplineEasing(0.40, 0.00, 0.80, 0.45);
            var inEasing = new SplineEasing(0.16, 0.82, 0.24, 1.00);

            outTransform.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = TranslateTransform.XProperty,
                    Duration = TimeSpan.FromMilliseconds(TransitionOutMilliseconds),
                    Easing = outEasing
                }
            };
            outgoing.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(TransitionOutMilliseconds),
                    Easing = outEasing
                }
            };
            inTransform.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = TranslateTransform.XProperty,
                    Duration = TimeSpan.FromMilliseconds(TransitionInMilliseconds),
                    Easing = inEasing
                }
            };
            incoming.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(TransitionInMilliseconds),
                    Easing = inEasing
                }
            };

            // The old page is pushed 22 px in the direction of travel while fading out.
            // The new page starts entering 100 ms later, from 34 px behind its resting place.
            outTransform.X = direction * OldPageSlideDistance;
            outgoing.Opacity = 0;

            await Task.Delay(TransitionInDelayMilliseconds, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            if (!_isOpen || generation != _transitionGeneration)
            {
                return;
            }

            inTransform.X = 0;
            incoming.Opacity = 1;

            await Task.Delay(TransitionInMilliseconds, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            if (!_isOpen || generation != _transitionGeneration)
            {
                return;
            }

            FinishTransition(generation, outgoing, incoming, oldPage, fromAuto);
        }
        catch (OperationCanceledException)
        {
            // Closing the overlay or leaving the window cancels an in-flight slide.
        }
        catch (Exception unexpected)
        {
            CrashLog.Write("PresentationTransition", unexpected);
            if (_isOpen && generation == _transitionGeneration && _incomingPage is not null)
            {
                try
                {
                    FinishTransition(generation, outgoing, incoming, oldPage, fromAuto);
                }
                catch (Exception fallback)
                {
                    CrashLog.Write("PresentationTransitionFallback", fallback);
                }
            }
        }
        finally
        {
            if (generation == _transitionGeneration)
            {
                _transitioning = false;
                if (ReferenceEquals(_transitionCancellation, cancellation))
                {
                    _transitionCancellation = null;
                }
            }

            cancellation.Dispose();
        }
    }

    private static void ResetForTransition(Control view)
    {
        view.Transitions = new Transitions();
        view.RenderTransform = null;
        view.Opacity = 0;
    }

    private static async Task WaitForPageImageAsync(PageViewModel page, CancellationToken cancellationToken)
    {
        if (page.Image is not null || page.HasRenderError)
        {
            return;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnPageChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(PageViewModel.Image)
                    or nameof(PageViewModel.HasRenderError)
                    or nameof(PageViewModel.RenderError)
                && (page.Image is not null || page.HasRenderError))
            {
                completion.TrySetResult();
            }
        }

        page.PropertyChanged += OnPageChanged;
        using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        try
        {
            await completion.Task.ConfigureAwait(true);
        }
        finally
        {
            page.PropertyChanged -= OnPageChanged;
        }
    }

    private void FinishTransition(
        int generation,
        PresentationPageView outgoing,
        PresentationPageView incoming,
        PageViewModel? oldPage,
        bool fromAuto)
    {
        if (!_isOpen || generation != _transitionGeneration)
        {
            return;
        }

        // Finish any running transition and put both layers at their resting values.
        outgoing.Transitions = new Transitions();
        incoming.Transitions = new Transitions();
        if (outgoing.RenderTransform is TranslateTransform outgoingTransform)
        {
            outgoingTransform.Transitions = new Transitions();
            outgoingTransform.X = 0;
        }

        if (incoming.RenderTransform is TranslateTransform incomingTransform)
        {
            incomingTransform.Transitions = new Transitions();
            incomingTransform.X = 0;
        }

        incoming.Opacity = 1;
        incoming.ZIndex = 10;
        outgoing.Opacity = 0;
        outgoing.ZIndex = 0;
        outgoing.RenderTransform = null;
        outgoing.IsVisible = false;
        outgoing.DataContext = null;

        oldPage?.Dispose();

        _currentPage = _incomingPage;
        _incomingPage = null;
        _currentView = incoming;
        _incomingView = outgoing;
        _remainingMilliseconds = _intervalMilliseconds;

        if (_status == PresentationStatus.Playing && !_intervalMenuOpen)
        {
            _deadlineMilliseconds = _clock.Elapsed.TotalMilliseconds + _intervalMilliseconds;
        }

        UpdateUi();
        UpdateRing();

        if (_pageNumber < _pageCount)
        {
            PrepareIncoming(_pageNumber + 1, 1);
        }

        _transitioning = false;
        FitPages();
        FinishInteractionPageTurn();

        if (!fromAuto && _status == PresentationStatus.Playing)
        {
            ArmDockHide(IdleHideMilliseconds);
        }
    }

    // ---------------------------------------------------------------------
    // Dock visibility, keyboard hint and cursor
    // ---------------------------------------------------------------------

    private void ShowDockNow()
    {
        _dockVisibilityGeneration++;
        var generation = _dockVisibilityGeneration;
        if (!Dock.IsVisible)
        {
            Dock.IsVisible = true;
            Dock.Opacity = 0;
            Dispatcher.UIThread.Post(
                () =>
                {
                    if (_isOpen && generation == _dockVisibilityGeneration && Dock.IsVisible)
                    {
                        Dock.Opacity = 1;
                    }
                },
                DispatcherPriority.Render);
        }
        else if (Dock.Opacity < 1)
        {
            Dock.Opacity = 1;
        }

        Cursor = Cursor.Default;
    }

    private void HideDockNow()
    {
        if (_status != PresentationStatus.Playing || _intervalMenuOpen)
        {
            return;
        }

        _dockVisibilityGeneration++;
        var generation = _dockVisibilityGeneration;
        Dock.Opacity = 0;
        HideHintNow();
        Cursor = new Cursor(StandardCursorType.None);
        DispatcherTimer.RunOnce(
            () =>
            {
                if (_isOpen && generation == _dockVisibilityGeneration && Dock.Opacity <= 0.01)
                {
                    Dock.IsVisible = false;
                }
            },
            TimeSpan.FromMilliseconds(160));
    }

    private void ShowInitialHint()
    {
        _hintGeneration++;
        var generation = _hintGeneration;
        if (!KeyHint.IsVisible)
        {
            KeyHint.IsVisible = true;
            KeyHint.Opacity = 0;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                if (_isOpen && generation == _hintGeneration && KeyHint.IsVisible)
                {
                    KeyHint.Opacity = 1;
                }
            },
            DispatcherPriority.Render);
        DispatcherTimer.RunOnce(
            () =>
            {
                if (_isOpen && generation == _hintGeneration)
                {
                    KeyHint.Opacity = 0;
                    DispatcherTimer.RunOnce(
                        () =>
                        {
                            if (_isOpen && generation == _hintGeneration)
                            {
                                KeyHint.IsVisible = false;
                            }
                        },
                        TimeSpan.FromMilliseconds(190));
                }
            },
            TimeSpan.FromMilliseconds(InitialChromeMilliseconds));
    }

    private void HideHintNow()
    {
        _hintGeneration++;
        if (!KeyHint.IsVisible)
        {
            return;
        }

        KeyHint.Opacity = 0;
        var generation = _hintGeneration;
        DispatcherTimer.RunOnce(
            () =>
            {
                if (_isOpen && generation == _hintGeneration)
                {
                    KeyHint.IsVisible = false;
                }
            },
            TimeSpan.FromMilliseconds(190));
    }

    private void ArmDockHide(int delayMilliseconds)
    {
        if (!_isOpen || _status != PresentationStatus.Playing || _intervalMenuOpen)
        {
            return;
        }

        _idleGeneration++;
        var generation = _idleGeneration;
        DispatcherTimer.RunOnce(
            () =>
            {
                if (!_isOpen
                    || generation != _idleGeneration
                    || _status != PresentationStatus.Playing
                    || _intervalMenuOpen)
                {
                    return;
                }

                if (Dock.IsPointerOver || IntervalPopover.IsPointerOver)
                {
                    // The pointer resting over the dock keeps it open. Leaving the dock
                    // starts a fresh delay (see OnDockPointerExited).
                    return;
                }

                if (_transitioning)
                {
                    ArmDockHide(360);
                    return;
                }

                HideDockNow();
            },
            TimeSpan.FromMilliseconds(delayMilliseconds));
    }

    private void OnOverlayPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isOpen)
        {
            return;
        }

        var handled = HandlePresentationPointerMoved(e);
        if (!_intervalMenuOpen && !handled)
        {
            if (!Dock.IsVisible || Dock.Opacity < 0.99)
            {
                ShowDockNow();
            }

            if (_status == PresentationStatus.Playing && !_transitioning && _gesture is null)
            {
                ArmDockHide(IdleHideMilliseconds);
            }
        }

        UpdatePresentationCursor(e);
        if (handled)
        {
            e.Handled = true;
        }
    }

    private void OnOverlayPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_isOpen)
        {
            return;
        }

        if (_intervalMenuOpen
            && e.Source is Visual source
            && !IsInside(source, IntervalPopover)
            && !IsInside(source, SpeedButton))
        {
            CloseIntervalMenu();
        }

        if (!Dock.IsVisible || Dock.Opacity < 0.99)
        {
            ShowDockNow();
            if (_status == PresentationStatus.Playing)
            {
                ArmDockHide(IdleHideMilliseconds);
            }
        }

        if (TryBeginPresentationPointer(e))
        {
            e.Handled = true;
            return;
        }

        UpdatePresentationCursor(e);
    }

    private void OnDockPointerEntered(object? sender, PointerEventArgs e)
    {
        _idleGeneration++;
    }

    private void OnDockPointerExited(object? sender, PointerEventArgs e)
    {
        if (_isOpen && _status == PresentationStatus.Playing && !_intervalMenuOpen)
        {
            ArmDockHide(IdleHideMilliseconds);
        }
    }

    private void OnPopoverPointerEntered(object? sender, PointerEventArgs e)
    {
        _idleGeneration++;
    }

    private void OnPopoverPointerExited(object? sender, PointerEventArgs e)
    {
        if (_isOpen && _status == PresentationStatus.Playing && !_intervalMenuOpen)
        {
            ArmDockHide(IdleHideMilliseconds);
        }
    }

    private static bool IsInside(Visual source, Visual container)
    {
        for (Visual? current = source; current is not null; current = current.GetVisualParent())
        {
            if (ReferenceEquals(current, container))
            {
                return true;
            }
        }

        return false;
    }

    // ---------------------------------------------------------------------
    // Buttons and popover
    // ---------------------------------------------------------------------

    private void OnPreviousClick(object? sender, RoutedEventArgs e) => Navigate(-1);

    private void OnNextClick(object? sender, RoutedEventArgs e) => Navigate(1);

    private void OnPlayPauseClick(object? sender, RoutedEventArgs e) => TogglePause();

    private void OnReplayClick(object? sender, RoutedEventArgs e) => Replay();

    private void OnExitClick(object? sender, RoutedEventArgs e) => RequestExit();

    private void OnSpeedClick(object? sender, RoutedEventArgs e)
    {
        if (_intervalMenuOpen)
        {
            CloseIntervalMenu();
        }
        else
        {
            OpenIntervalMenu();
        }
    }

    private void OnIntervalOptionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag }
            && int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var milliseconds))
        {
            SetIntervalMilliseconds(milliseconds);
        }
    }

    private Button? OptionButtonFor(int milliseconds) => milliseconds switch
    {
        5000 => Option5,
        10000 => Option10,
        15000 => Option15,
        _ => Option2
    };

    private void PositionIntervalPopover()
    {
        if (!_intervalMenuOpen || !IntervalPopover.IsVisible)
        {
            return;
        }

        var size = IntervalPopover.Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        var buttonOrigin = SpeedButton.TranslatePoint(new Point(0, 0), this) ?? default;
        var dockOrigin = Dock.TranslatePoint(new Point(0, 0), this) ?? default;
        var left = Math.Clamp(
            buttonOrigin.X + SpeedButton.Bounds.Width - size.Width + 10,
            12,
            Math.Max(12, Bounds.Width - size.Width - 12));
        var top = dockOrigin.Y - size.Height - 12;
        if (top < 46)
        {
            top = Math.Min(
                Math.Max(12, Bounds.Height - size.Height - 12),
                buttonOrigin.Y + SpeedButton.Bounds.Height + 10);
        }

        IntervalPopover.Margin = new Thickness(left, top, 0, 0);
    }

    // ---------------------------------------------------------------------
    // UI state and localization
    // ---------------------------------------------------------------------

    private void UpdateUi()
    {
        DockPlay.IsVisible = true;
        DockEnded.IsVisible = false;

        var page = _pageNumber.ToString(CultureInfo.InvariantCulture);
        var total = _pageCount.ToString(CultureInfo.InvariantCulture);
        CurrentPageText.Text = page;
        TotalPagesText.Text = total;

        PrevButton.IsEnabled = _pageNumber > 1;
        NextButton.IsEnabled = _pageNumber < _pageCount;

        PauseGlyph.IsVisible = _status == PresentationStatus.Playing;
        PlayGlyph.IsVisible = _status != PresentationStatus.Playing;
        SetClass(PlayPauseButton, "playing", _status == PresentationStatus.Playing);
        SetClass(PlayPauseButton, "paused", _status != PresentationStatus.Playing);

        if (SpeedChevron.RenderTransform is RotateTransform rotate)
        {
            rotate.Angle = _intervalMenuOpen ? 180 : 0;
        }

        if (_localization is { } localization)
        {
            var statusKey = _status switch
            {
                PresentationStatus.Playing => "L.PresentPlaying",
                PresentationStatus.Paused => "L.PresentPaused",
                PresentationStatus.Ended => "L.PresentLastPage",
                _ when _pageNumber >= _pageCount => "L.PresentLastPage",
                _ => "L.PresentManual"
            };
            StatusText.Text = localization.T(statusKey);
            RefreshIntervalLabels(localization);

            var playHint = localization.T(_status switch
            {
                PresentationStatus.Playing => "L.PresentPauseHint",
                PresentationStatus.Paused => "L.PresentResumeHint",
                PresentationStatus.Ended => "L.PresentReplayHint",
                _ when _pageNumber >= _pageCount => "L.PresentReplayHint",
                _ => "L.PresentStartHint"
            });
            ToolTip.SetTip(PlayPauseButton, playHint);
            AutomationProperties.SetName(PlayPauseButton, playHint);
            AutomationProperties.SetName(SpeedButton, localization.T("L.PresentIntervalTooltip"));
            AutomationProperties.SetName(Option2, localization.Format("L.PresentIntervalSecondsFormat", 2));
            AutomationProperties.SetName(Option5, localization.Format("L.PresentIntervalSecondsFormat", 5));
            AutomationProperties.SetName(Option10, localization.Format("L.PresentIntervalSecondsFormat", 10));
            AutomationProperties.SetName(Option15, localization.Format("L.PresentIntervalSecondsFormat", 15));
        }

        SelectOption(Option2, 2000);
        SelectOption(Option5, 5000);
        SelectOption(Option10, 10000);
        SelectOption(Option15, 15000);
        UpdateRing();
        UpdateInteractionUi();
    }

    private void SelectOption(Button option, int milliseconds)
    {
        var selected = _intervalMilliseconds == milliseconds;
        SetClass(option, "selected", selected);

        var check = milliseconds switch
        {
            5000 => Option5Check,
            10000 => Option10Check,
            15000 => Option15Check,
            _ => Option2Check
        };
        check.IsVisible = selected;
    }

    private void RefreshLocalization()
    {
        if (_localization is { } localization)
        {
            RefreshIntervalLabels(localization);
        }
    }

    private void RefreshIntervalLabels(LocalizationService localization)
    {
        var seconds = (_intervalMilliseconds / 1000).ToString(CultureInfo.InvariantCulture);
        SpeedLabel.Text = localization.Format("L.PresentIntervalButtonFormat", seconds);
        CurrentIntervalText.Text = localization.Format("L.PresentIntervalCurrentFormat", seconds);

        Option2Label.Text = localization.Format("L.PresentIntervalSecondsFormat", 2);
        Option5Label.Text = localization.Format("L.PresentIntervalSecondsFormat", 5);
        Option10Label.Text = localization.Format("L.PresentIntervalSecondsFormat", 10);
        Option15Label.Text = localization.Format("L.PresentIntervalSecondsFormat", 15);
    }

    private void UpdateRing()
    {
        var progress = _status is PresentationStatus.Ended or PresentationStatus.Manual
            || _intervalMilliseconds <= 0
            ? 0
            : Math.Clamp(_remainingMilliseconds / _intervalMilliseconds, 0, 1);
        if (_status == PresentationStatus.Manual)
        {
            progress = 1;
        }

        CountdownRing.Progress = progress;
        CountdownRing.Opacity = _intervalMenuOpen
            ? 0.26
            : _status == PresentationStatus.Paused
                ? 0.42
                : _status is PresentationStatus.Manual or PresentationStatus.Ended
                    ? 0.35
                    : 1;
    }

    private static void SetClass(StyledElement element, string name, bool enabled)
    {
        var contains = element.Classes.Contains(name);
        if (enabled && !contains)
        {
            element.Classes.Add(name);
        }
        else if (!enabled && contains)
        {
            element.Classes.Remove(name);
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (!_isOpen)
        {
            return;
        }

        RefreshLocalization();
        UpdateUi();
    }

    private void UnsubscribeLocalization()
    {
        if (_localizationSubscribed && _localization is not null)
        {
            _localization.LanguageChanged -= OnLanguageChanged;
        }

        _localizationSubscribed = false;
        _localization = null;
    }
}
