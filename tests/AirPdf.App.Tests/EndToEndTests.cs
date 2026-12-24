using Avalonia;
using AirPdf.App.Controls;
using AirPdf.App.Layout;
using AirPdf.App.Services;
using AirPdf.App.ViewModels;
using AirPdf.App.Views;
using AirPdf.Core.Printing;
using AirPdf.Core.Services;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace AirPdf.App.Tests;

/// <summary>
/// End-to-end coverage: a real window, real key events through Avalonia's input pipeline, and a
/// real document. The unit tests drive view models directly and cannot catch anything that
/// depends on routing, focus, bindings, or the visual tree, which is where the last several
/// defects lived.
/// </summary>
public sealed class EndToEndTests : IDisposable
{
    private static readonly string SamplePath =
        Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");

    private readonly string _settingsDirectory =
        Path.Combine(Path.GetTempPath(), $"airpdf-e2e-{Guid.NewGuid():N}");

    private readonly AppServices _services;
    private readonly MainWindow _window;
    private readonly MainWindowViewModel _home;
    private readonly StubDialogService _dialogs = new();
    private readonly StubWindowService _windows = new();
    private readonly FakePrintService _print = new();

    public EndToEndTests()
    {
        _services = new AppServices(_settingsDirectory);
        _window = new MainWindow(
            _services,
            _windows,
            null,
            restoreWindowPosition: false,
            _dialogs,
            _print);
        _window.Show();

        _home = Assert.IsType<MainWindowViewModel>(_window.DataContext);
        Assert.True(_home.IsHomeTab);
    }

    public void Dispose()
    {
        _window.Close();

        // Closing releases document sessions asynchronously. Pump until the window is gone so
        // the services are not disposed underneath that release.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (_window.IsVisible && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        _services.Dispose();

        if (Directory.Exists(_settingsDirectory))
        {
            Directory.Delete(_settingsDirectory, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task ControlP_PrintsTheActiveDocument()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        // Printing lives in the More menu and is enabled only for a document on a
        // platform that can print; the Ctrl+P shortcut is unchanged.
        var printItem = _window.FindControl<Button>("MorePrintItem");
        Assert.NotNull(printItem);
        Assert.True(printItem!.IsVisible);

        _window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control);

        await WaitAsync(() => _print.Calls == 1);
        Assert.Equal("sample.pdf", _print.DocumentName);
        Assert.Equal(8, _print.PageCount);

        // A finished job leaves the status bar alone again.
        await WaitAsync(() => !document.IsPrinting);
    }

    [AvaloniaFact]
    public async Task ZoomShortcuts_ResizeThePageAndReRenderIt()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0 && document.Pages[0].Image is not null);

        var fittedWidth = document.Pages[0].DisplayWidth;
        var fittedPixels = document.Pages[0].Image!.PixelSize.Width;

        // Ctrl+= : one step in.
        _window.KeyPressQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
        await WaitAsync(() => document.Pages[0].DisplayWidth > fittedWidth);
        Assert.True(document.Pages[0].DisplayWidth > fittedWidth);

        // The render has to follow the layout, not just the binding: the bitmap width is what
        // the reader actually looks at.
        var zoomedWidth = document.Pages[0].DisplayWidth;
        await WaitAsync(() => document.Pages[0].Image is { } image && image.PixelSize.Width != fittedPixels);
        Assert.NotEqual(fittedPixels, document.Pages[0].Image!.PixelSize.Width);

        // Ctrl+- twice: back below where it started.
        _window.KeyPressQwerty(PhysicalKey.Minus, RawInputModifiers.Control);
        _window.KeyPressQwerty(PhysicalKey.Minus, RawInputModifiers.Control);
        await WaitAsync(() => document.Pages[0].DisplayWidth < zoomedWidth);
        Assert.True(document.Pages[0].DisplayWidth < zoomedWidth);

        // Ctrl+1 : actual size, which is a known value rather than a relative one.
        _window.KeyPressQwerty(PhysicalKey.Digit1, RawInputModifiers.Control);
        await WaitAsync(() => Math.Abs(document.Zoom - 1) < 0.001);
        Assert.Equal(1d, document.Zoom, 3);
        Assert.Equal(
            document.Pages[0].WidthPoints * PageViewModel.PixelsPerPointAt100,
            document.Pages[0].DisplayWidth,
            1);
    }

    /// <summary>
    /// A page that is partly scrolled above the viewport still has a translated rectangle
    /// that reaches behind the toolbar. A toolbar click must be routed to the button, not
    /// treated as a text-selection press on that page.
    /// </summary>
    [AvaloniaFact]
    public async Task TwoPageMode_KeepsTheCurrentPageInView()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        document.NavigateToPage(8);
        await WaitAsync(() => document.CurrentPage == 8);

        var pages = _window.FindControl<PdfPageList>("PagesList");
        Assert.NotNull(pages);

        document.TogglePageLayoutCommand.Execute(null);
        await WaitAsync(
            () => pages!.Viewer?.Offset.Y > 0 &&
                  pages.GetRealizedContainers()
                      .OfType<ListBoxItem>()
                      .Select(item => item.DataContext)
                      .OfType<PageSpreadViewModel>()
                      .Any(spread => spread.LeftPage.Number == 8 ||
                                     spread.RightPage?.Number == 8),
            5_000);

        Assert.True(pages!.Viewer?.Offset.Y > 0);
        Assert.Contains(
            pages.GetRealizedContainers()
                .OfType<ListBoxItem>()
                .Select(item => item.DataContext)
                .OfType<PageSpreadViewModel>(),
            spread => spread.LeftPage.Number == 8 || spread.RightPage?.Number == 8);
    }

    [AvaloniaFact]
    public async Task SelectionToolbar_AddsAnUnderlineAndTheMarkupTabListsIt()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        _window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        await WaitAsync(() => document.HasSelection);

        var toolbar = _window.FindControl<Border>("SelectionToolbar");
        Assert.NotNull(toolbar);
        Assert.True(toolbar!.IsVisible);
        await WaitAsync(
            () => toolbar.Margin != new Thickness(16, 16, 0, 0),
            3_000);
        Assert.NotEqual(new Thickness(16, 16, 0, 0), toolbar.Margin);

        var underline = toolbar.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button =>
                AutomationProperties.GetName(button) == _services.Localization.T("L.Underline"));
        Assert.NotNull(underline);
        Assert.True(underline!.Command?.CanExecute(null));

        document.UnderlineSelectionCommand.Execute(null);
        await WaitAsync(() => document.HasUnsavedAnnotations);

        document.ShowAnnotationsTabCommand.Execute(null);
        await WaitAsync(
            () => !document.IsLoadingAnnotations && document.Annotations.Count > 0,
            10_000);

        Assert.Contains(
            document.Annotations,
            annotation => annotation.Kind == AirPdf.Core.Models.PdfMarkupKind.Underline);

        var annotationList = _window.FindControl<ListBox>("AnnotationList");
        Assert.NotNull(annotationList);
        Assert.True(annotationList!.IsVisible);
        Assert.NotEmpty(annotationList.ItemsSource!);

        var targetAnnotation = document.Annotations.First(
            annotation => annotation.PageNumber == 3);
        MarkupNavigationPoint? navigation = null;
        document.ScrollToMarkupRequested += (_, point) => navigation = point;

        await document.GoToAnnotationCommand.ExecuteAsync(targetAnnotation);
        await WaitAsync(() => document.CurrentPage == 3);

        var pageList = _window.FindControl<PdfPageList>("PagesList");
        Assert.NotNull(pageList?.Viewer);
        var viewer = pageList!.Viewer!;

        Assert.NotNull(navigation);
        var annotationCenter = new Point(
            (navigation!.Bounds.X + (navigation.Bounds.Width / 2)) * 1,
            (navigation.Bounds.Y + (navigation.Bounds.Height / 2)) * 1);

        PdfPageView? pageThreeView = null;
        await WaitAsync(
            () =>
            {
                pageThreeView = pageList.GetRealizedContainers()
                    .OfType<ListBoxItem>()
                    .SelectMany(item => item.GetVisualDescendants().OfType<PdfPageView>())
                    .FirstOrDefault(view => view.DataContext is PageViewModel { Number: 3 });
                return pageThreeView is not null;
            },
            5_000);

        var centerInPage = new Point(
            annotationCenter.X * pageThreeView!.Bounds.Width,
            annotationCenter.Y * pageThreeView.Bounds.Height);
        var centerInWindow = pageThreeView.TranslatePoint(centerInPage, _window);
        var targetInWindow = viewer.TranslatePoint(
            new Point(0, viewer.Viewport.Height * 0.40),
            _window);

        Assert.NotNull(centerInWindow);
        Assert.NotNull(targetInWindow);
        Assert.InRange(centerInWindow!.Value.Y, targetInWindow!.Value.Y - 5, targetInWindow.Value.Y + 5);
    }

    [AvaloniaFact]
    public async Task F11_HidesChromeAndSidebarForReading()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        if (!document.IsSidebarShown)
        {
            document.ToggleSidebarCommand.Execute(null);
        }

        var tabStrip = _window.FindControl<Border>("TabStrip");
        var toolbar = _window.FindControl<Border>("Toolbar");
        var statusBar = _window.FindControl<Border>("StatusBar");
        var sidebar = _window.FindControl<Border>("Sidebar");

        Assert.NotNull(tabStrip);
        Assert.NotNull(toolbar);
        Assert.NotNull(statusBar);
        Assert.NotNull(sidebar);
        Assert.True(tabStrip!.IsVisible);
        Assert.True(toolbar!.IsVisible);
        Assert.True(statusBar!.IsVisible);
        Assert.True(sidebar!.IsVisible);

        // The window applies its initial fit-width after the document-open post; let that
        // settle before recording the zoom that reading mode has to restore.
        await Task.Delay(250);
        Dispatcher.UIThread.RunJobs();

        var page = document.Pages[0];
        var widthBeforeReading = page.DisplayWidth;
        var zoomBeforeReading = document.Zoom;

        _window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
        await WaitAsync(() => _window.WindowState == WindowState.FullScreen);
        await WaitAsync(() => page.DisplayWidth > widthBeforeReading + 1, 5_000);

        Assert.True(document.IsReadingMode);
        Assert.False(tabStrip.IsVisible);
        Assert.False(toolbar.IsVisible);
        Assert.False(statusBar.IsVisible);
        Assert.False(sidebar.IsVisible);
        Assert.True(page.DisplayWidth > widthBeforeReading);

        // Moving to the hidden top edge reveals only the titlebar/toolbar; the sidebar and
        // status bar stay out of reading mode.
        _window.MouseMove(new Point(120, 4));
        await WaitAsync(() => document.IsReadingChromeRevealed, 5_000);
        Assert.True(tabStrip.IsVisible);
        Assert.True(toolbar.IsVisible);
        Assert.False(statusBar.IsVisible);
        Assert.False(sidebar.IsVisible);

        _window.MouseMove(new Point(120, 220));
        await WaitAsync(() => !document.IsReadingChromeRevealed, 5_000);
        Assert.False(tabStrip.IsVisible);
        Assert.False(toolbar.IsVisible);
        Assert.False(statusBar.IsVisible);
        Assert.False(sidebar.IsVisible);

        _window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
        await WaitAsync(() => _window.WindowState != WindowState.FullScreen);
        await WaitAsync(() => Math.Abs(page.DisplayWidth - widthBeforeReading) < 1, 5_000);

        Assert.False(document.IsReadingMode);
        Assert.True(tabStrip.IsVisible);
        Assert.True(toolbar.IsVisible);
        Assert.True(statusBar.IsVisible);
        Assert.True(sidebar.IsVisible);
        Assert.True(
            Math.Abs(page.DisplayWidth - widthBeforeReading) < 1,
             $"width before={widthBeforeReading:F2} zoom before={zoomBeforeReading:F3}, " +
             $"width after={page.DisplayWidth:F2} zoom after={document.Zoom:F3}");
    }

    [AvaloniaFact]
    public async Task Presentation_FromCurrentPage_AutoAdvancesPausesAndEndsWithReplay()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);
        document.NavigateToPage(2);
        await WaitAsync(() => document.CurrentPage == 2);
        if (!document.IsSidebarShown)
        {
            document.ToggleSidebarCommand.Execute(null);
            await WaitAsync(() => document.IsSidebarShown, 2_000);
        }

        var overlay = _window.FindControl<PresentationOverlay>("PresentationOverlay");
        var presentButton = _window.FindControl<Button>("PresentButton");
        Assert.NotNull(overlay);
        Assert.NotNull(presentButton);
        Assert.True(presentButton!.IsVisible);

        _window.KeyPressQwerty(PhysicalKey.F5, RawInputModifiers.None);
        await WaitAsync(() => overlay!.IsOpen && _window.WindowState == WindowState.FullScreen, 10_000);
        Assert.True(overlay!.IsOpen);
        Assert.Equal(PresentationStatus.Manual, overlay.Status);
        Assert.Equal(PresentationTool.Browse, overlay.Tool);
        Assert.Equal(2, overlay.CurrentPageNumber);
        Assert.Equal(PresentationOverlay.DefaultIntervalMilliseconds, overlay.IntervalMilliseconds);

        var tabStrip = _window.FindControl<Border>("TabStrip")!;
        var toolbar = _window.FindControl<Border>("Toolbar")!;
        var statusBar = _window.FindControl<Border>("StatusBar")!;
        var sidebar = _window.FindControl<Border>("Sidebar")!;
        Assert.True(document.IsReadingMode);
        Assert.False(tabStrip.IsVisible);
        Assert.False(toolbar.IsVisible);
        Assert.False(statusBar.IsVisible);
        Assert.False(sidebar.IsVisible);
        Assert.False(_window.FindControl<Border>("FullscreenHint")!.IsVisible);

        // The new default is manual browsing: nothing advances until the presenter asks
        // for autoplay.
        await Task.Delay(2_400);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, overlay.CurrentPageNumber);
        Assert.Equal(PresentationStatus.Manual, overlay.Status);
        Assert.True(overlay.IsDockVisible);

        _window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await WaitAsync(() => overlay.Status == PresentationStatus.Playing, 2_000);
        Assert.Equal(2, overlay.CurrentPageNumber);

        // Default two seconds per page, plus the 320 ms transition before the next dwell.
        await WaitForPresentationPageAsync(overlay, 3, 8_000);
        Assert.Equal(PresentationStatus.Playing, overlay.Status);

        // After the initial guide, the dock hides while playback keeps going. Moving the
        // pointer wakes it without pausing the show.
        await WaitAsync(() => !overlay.IsDockVisible && !overlay.IsTransitioning, 6_000);
        Assert.False(overlay.IsDockVisible);
        Assert.Equal(PresentationStatus.Playing, overlay.Status);
        _window.MouseMove(new Point(620, 430));
        await WaitAsync(() => overlay.IsDockVisible, 2_000);
        Assert.True(overlay.IsDockVisible);
        Assert.Equal(PresentationStatus.Playing, overlay.Status);

        // Pause freezes the page for longer than the interval and keeps the dock visible.
        _window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await WaitAsync(() => overlay.Status == PresentationStatus.Paused, 2_000);
        var pausedPage = overlay.CurrentPageNumber;
        await Task.Delay(2_300);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(pausedPage, overlay.CurrentPageNumber);
        Assert.True(overlay.IsDockVisible);

        // Resume restarts the countdown from the frozen remaining time.
        _window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await WaitAsync(() => overlay.Status == PresentationStatus.Playing, 2_000);
        await WaitForPresentationPageAsync(overlay, pausedPage + 1, 8_000);
        Assert.Equal(PresentationStatus.Playing, overlay.Status);

        // A manual next page uses the same transition and restarts the full dwell.
        var beforeManual = overlay.CurrentPageNumber;
        _window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        await WaitForPresentationPageAsync(overlay, beforeManual + 1, 4_000);
        Assert.Equal(PresentationStatus.Playing, overlay.Status);

        // Opening the interval popover suspends auto-advance; choosing an option changes the
        // dwell and closes the popup. Switch back to 2 s for the rest of the flow.
        var speed = overlay.FindControl<Button>("SpeedButton")!;
        var option15 = overlay.FindControl<Button>("Option15")!;
        var pageBeforeMenu = overlay.CurrentPageNumber;
        await ClickControlAsync(speed);
        await WaitAsync(() => overlay.IsIntervalMenuOpen, 2_000);
        Assert.True(overlay.IsIntervalMenuOpen);
        await Task.Delay(1_300);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(pageBeforeMenu, overlay.CurrentPageNumber);
        await ClickControlAsync(option15);
        await WaitAsync(() => !overlay.IsIntervalMenuOpen, 2_000);
        Assert.Equal(15_000, overlay.IntervalMilliseconds);
        overlay.SetIntervalMilliseconds(PresentationOverlay.DefaultIntervalMilliseconds);
        Assert.Equal(2_000, overlay.IntervalMilliseconds);

        // Walk to the last page, then wait for its full dwell to end the show.
        while (overlay.CurrentPageNumber < overlay.PageCount - 1)
        {
            var before = overlay.CurrentPageNumber;
            overlay.Navigate(1);
            await WaitForPresentationPageAsync(overlay, before + 1, 5_000);
        }

        overlay.Navigate(1);
        await WaitForPresentationPageAsync(overlay, overlay.PageCount, 5_000);
        Assert.Equal(PresentationStatus.Playing, overlay.Status);
        await WaitAsync(() => overlay.Status == PresentationStatus.Ended, 8_000);
        Assert.Equal(PresentationStatus.Ended, overlay.Status);
        Assert.True(overlay.IsDockVisible);
        Assert.True(overlay.FindControl<StackPanel>("DockPlay")!.IsVisible);
        Assert.False(overlay.FindControl<StackPanel>("DockEnded")!.IsVisible);

        // Space at the end state replays from page 1.
        _window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await WaitForPresentationPageAsync(overlay, 1, 4_000);
        Assert.Equal(PresentationStatus.Playing, overlay.Status);
        Assert.True(overlay.IsDockVisible);

        // Leaving restores the window/chrome and lands the normal reader on the shown page.
        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !overlay.IsOpen, 4_000);
        await WaitAsync(() => _window.WindowState != WindowState.FullScreen, 4_000);
        Assert.False(overlay.IsOpen);
        Assert.False(document.IsReadingMode);
        Assert.True(tabStrip.IsVisible);
        Assert.True(toolbar.IsVisible);
        Assert.True(statusBar.IsVisible);
        Assert.True(sidebar.IsVisible);
        await WaitAsync(() => document.CurrentPage == 1, 4_000);
        Assert.Equal(1, document.CurrentPage);
    }

    [AvaloniaFact]
    public async Task PresentationV2_KeepsInkTemporaryAndSupportsToolsSelectionMoveAndZoom()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);
        var annotationsBefore = document.HasUnsavedAnnotations;
        var overlay = _window.FindControl<PresentationOverlay>("PresentationOverlay")!;

        document.NavigateToPage(2);
        await WaitAsync(() => document.CurrentPage == 2);
        _window.KeyPressQwerty(PhysicalKey.F5, RawInputModifiers.None);
        await WaitAsync(() => overlay.IsOpen, 10_000);
        await WaitAsync(() => overlay.CurrentPageBounds.Width > 100, 2_000);
        Assert.Equal(PresentationStatus.Manual, overlay.Status);

        // Starting autoplay and then taking the ink tool pauses the countdown instead of
        // letting the page change under the stroke.
        _window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await WaitAsync(() => overlay.Status == PresentationStatus.Playing, 2_000);
        _window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
        Assert.Equal(PresentationTool.Ink, overlay.Tool);
        Assert.Equal(PresentationStatus.Paused, overlay.Status);
        await Task.Delay(2_300);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, overlay.CurrentPageNumber);

        var start = PresentationPagePoint(overlay, 0.25, 0.40);
        var end = PresentationPagePoint(overlay, 0.65, 0.40);
        _window.MouseMove(start);
        _window.MouseDown(start, MouseButton.Left);
        for (var i = 1; i <= 12; i++)
        {
            _window.MouseMove(new Point(
                start.X + (end.X - start.X) * i / 12,
                start.Y + (end.Y - start.Y) * i / 12));
        }

        _window.MouseUp(end, MouseButton.Left);
        await WaitAsync(() => overlay.TemporaryStrokeCount == 1, 2_000);
        Assert.True(overlay.FindControl<Button>("UndoToolButton")!.IsEnabled);
        Assert.True(overlay.FindControl<Border>("TempNote")!.IsVisible);

        _window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.None);
        Assert.Equal(PresentationTool.Browse, overlay.Tool);
        var middle = PresentationPagePoint(overlay, 0.45, 0.40);
        await ClickWindowPointAsync(middle);
        await WaitAsync(() => overlay.SelectedStrokeIndex == 0, 2_000);

        var toolbar = overlay.FindControl<Border>("SelectionToolbar")!;
        Assert.True(toolbar.IsVisible);
        var toolbarTexts = toolbar.GetVisualDescendants().OfType<TextBlock>()
            .Select(text => text.Text)
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToList();
        Assert.Equal(2, toolbarTexts.Count);
        Assert.Contains(_services.Localization.T("L.PresentSelectionMove"), toolbarTexts);
        Assert.Contains(_services.Localization.T("L.PresentSelectionDelete"), toolbarTexts);

        var selectionBox = overlay.FindControl<Border>("SelectionBox")!;
        var inkLayer = overlay.FindControl<Canvas>("InkLayer")!;
        var leftBefore = Canvas.GetLeft(selectionBox);
        var inkBefore = inkLayer.Children.OfType<Avalonia.Controls.Shapes.Path>()
            .Single().Data!.Bounds;

        _window.MouseDown(middle, MouseButton.Left);
        for (var i = 1; i <= 8; i++)
        {
            _window.MouseMove(new Point(middle.X + 50d * i / 8, middle.Y + 30d * i / 8));
        }

        _window.MouseUp(new Point(middle.X + 50, middle.Y + 30), MouseButton.Left);
        await WaitAsync(() => Canvas.GetLeft(selectionBox) > leftBefore + 20, 2_000);
        Assert.Equal(0, overlay.SelectedStrokeIndex);
        Assert.Equal(1, overlay.TemporaryStrokeCount);
        var inkAfter = inkLayer.Children.OfType<Avalonia.Controls.Shapes.Path>()
            .Single().Data!.Bounds;
        Assert.True(inkAfter.X > inkBefore.X + 20, "the ink itself should follow the selection");

        _window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        await WaitAsync(() => overlay.SelectedStrokeIndex == -1, 2_000);
        Assert.Equal(1, overlay.TemporaryStrokeCount);
        await ClickWindowPointAsync(middle);
        await WaitAsync(() => overlay.SelectedStrokeIndex == 0, 2_000);
        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => overlay.SelectedStrokeIndex == -1, 2_000);
        Assert.True(overlay.IsOpen);

        await ClickWindowPointAsync(middle);
        await WaitAsync(() => overlay.SelectedStrokeIndex == 0, 2_000);
        var deleteButton = overlay.FindControl<Button>("SelectionDeleteButton")!;
        await ClickControlAsync(deleteButton);
        await WaitAsync(() => overlay.TemporaryStrokeCount == 0, 2_000);
        Assert.Equal(-1, overlay.SelectedStrokeIndex);
        _window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        await WaitAsync(() => overlay.TemporaryStrokeCount == 1, 2_000);

        _window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.None);
        Assert.Equal(PresentationTool.Eraser, overlay.Tool);
        _window.MouseDown(middle, MouseButton.Left);
        _window.MouseMove(new Point(middle.X + 10, middle.Y));
        _window.MouseUp(new Point(middle.X + 10, middle.Y), MouseButton.Left);
        await WaitAsync(() => overlay.TemporaryStrokeCount == 0, 2_000);
        _window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        await WaitAsync(() => overlay.TemporaryStrokeCount == 1, 2_000);

        _window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.None);
        var pageCenter = PresentationPagePoint(overlay, 0.5, 0.5);
        _window.MouseMove(pageCenter);
        _window.MouseWheel(pageCenter, new Vector(0, 1), RawInputModifiers.None);
        await WaitAsync(() => overlay.ZoomFactor > 1.05, 2_000);
        Assert.Contains("%", overlay.FindControl<TextBlock>("ZoomReadoutText")!.Text);

        var panBefore = overlay.PanY;
        _window.MouseDown(pageCenter, MouseButton.Left);
        for (var i = 1; i <= 6; i++)
        {
            _window.MouseMove(new Point(pageCenter.X, pageCenter.Y + 30d * i / 6));
        }

        _window.MouseUp(new Point(pageCenter.X, pageCenter.Y + 30), MouseButton.Left);
        await WaitAsync(() => Math.Abs(overlay.PanY - panBefore) > 10, 2_000);

        _window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        await WaitForPresentationPageAsync(overlay, 3, 5_000);
        Assert.Equal(1, overlay.ZoomFactor);
        Assert.Equal(0, overlay.PanY);

        _window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
        Assert.Equal(PresentationTool.Ink, overlay.Tool);
        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal(PresentationTool.Browse, overlay.Tool);
        Assert.True(overlay.IsOpen);
        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !overlay.IsOpen, 4_000);
        Assert.Equal(0, overlay.TemporaryStrokeCount);
        Assert.Equal(annotationsBefore, document.HasUnsavedAnnotations);
        Assert.True(_window.FindControl<Border>("PresentationExitToast")!.IsVisible);
        Assert.Contains(
            "1",
            _window.FindControl<TextBlock>("PresentationExitToastText")!.Text);
    }

    private Point PresentationPagePoint(PresentationOverlay overlay, double xFraction, double yFraction)
    {
        var rect = overlay.CurrentPageBounds;
        var origin = overlay.TranslatePoint(new Point(rect.X, rect.Y), _window);
        Assert.NotNull(origin);
        return new Point(
            origin!.Value.X + rect.Width * xFraction,
            origin.Value.Y + rect.Height * yFraction);
    }

    private async Task ClickWindowPointAsync(Point point)
    {
        _window.MouseMove(point);
        await Task.Delay(20);
        _window.MouseDown(point, MouseButton.Left);
        _window.MouseUp(point, MouseButton.Left);
        await Task.Delay(80);
    }

    [AvaloniaFact]
    public async Task PresentationV2_DockFitsAtTheMinimumWindowWidth()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);
        _window.Width = 920;
        _window.Height = 620;
        await Task.Delay(150);
        Dispatcher.UIThread.RunJobs();
        _window.UpdateLayout();

        _window.KeyPressQwerty(PhysicalKey.F5, RawInputModifiers.None);
        var overlay = _window.FindControl<PresentationOverlay>("PresentationOverlay")!;
        await WaitAsync(() => overlay.IsOpen, 10_000);
        Dispatcher.UIThread.RunJobs();
        _window.UpdateLayout();
        var dock = overlay.FindControl<Border>("Dock")!;
        Assert.True(
            dock.Bounds.Width <= overlay.Bounds.Width,
            $"The presentation dock is {dock.Bounds.Width:F0}px wide in a {overlay.Bounds.Width:F0}px overlay.");
        Assert.False(overlay.FindControl<TextBlock>("BrowseToolLabel")!.IsVisible);
    }

    [AvaloniaFact]
    public async Task Presentation_FromFullscreenReading_DoesNotRevealReaderChrome_AndF11LeavesOnlyTheShow()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        _window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
        await WaitAsync(
            () => _window.WindowState == WindowState.FullScreen && document.IsReadingMode,
            5_000);

        var overlay = _window.FindControl<PresentationOverlay>("PresentationOverlay")!;
        _window.KeyPressQwerty(PhysicalKey.F5, RawInputModifiers.None);
        await WaitAsync(() => overlay.IsOpen, 4_000);
        Assert.True(overlay.IsOpen);
        Assert.False(document.IsReadingChromeRevealed);

        // Moving to the hidden top edge must not reveal the ordinary reading toolbar while
        // the presentation owns the window.
        _window.MouseMove(new Point(120, 4));
        await Task.Delay(120);
        Dispatcher.UIThread.RunJobs();
        Assert.False(document.IsReadingChromeRevealed);
        Assert.False(_window.FindControl<Border>("Toolbar")!.IsVisible);

        // F11 leaves only the presentation, returning to the prior full-screen reading state.
        _window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
        await WaitAsync(() => !overlay.IsOpen, 4_000);
        Assert.False(overlay.IsOpen);
        Assert.Equal(WindowState.FullScreen, _window.WindowState);
        Assert.True(document.IsReadingMode);
        Assert.False(_window.FindControl<Border>("Toolbar")!.IsVisible);
        Assert.True(_window.FindControl<Border>("FullscreenHint")!.IsVisible);

        // A second F11 is the normal reading-mode exit.
        _window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
        await WaitAsync(() => _window.WindowState != WindowState.FullScreen, 4_000);
        Assert.False(document.IsReadingMode);
    }

    [AvaloniaFact]
    public async Task PresentationEntry_KeepsTheToolbarInsideTheWindowAtNarrowWidths()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);
        var toolbar = _window.FindControl<Border>("Toolbar")!;
        var present = _window.FindControl<Button>("PresentButton")!;
        var more = _window.FindControl<Button>("MoreButton")!;
        var fitWidth = _window.FindControl<Button>("FitWidthButton")!;
        Assert.True(present.IsVisible);

        _window.Width = 920;
        _window.Height = 620;
        await Task.Delay(150);
        Dispatcher.UIThread.RunJobs();
        _window.UpdateLayout();

        Assert.Contains("compact", toolbar.Classes);
        Assert.False(fitWidth.IsVisible);
        var moreRight = more.TranslatePoint(new Point(more.Bounds.Width, 0), _window)?.X;
        Assert.NotNull(moreRight);
        Assert.True(
            moreRight <= _window.ClientSize.Width,
            $"At the minimum width the More button ends at {moreRight:F1}, past the window width {_window.ClientSize.Width:F1}.");

        // The snug band keeps the shortcuts visible and still fits.
        _window.Width = 1100;
        _window.Height = 700;
        await Task.Delay(150);
        Dispatcher.UIThread.RunJobs();
        _window.UpdateLayout();

        Assert.Contains("snug", toolbar.Classes);
        Assert.True(fitWidth.IsVisible);
        moreRight = more.TranslatePoint(new Point(more.Bounds.Width, 0), _window)?.X;
        Assert.NotNull(moreRight);
        Assert.True(
            moreRight <= _window.ClientSize.Width,
            $"At the snug width the More button ends at {moreRight:F1}, past the window width {_window.ClientSize.Width:F1}.");
    }

    [AvaloniaFact]
    public async Task MoreMenu_HoldsTheFiveLowFrequencyEntriesAndLeavesReaderToolsInTheToolbar()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        Assert.Null(_window.FindControl<Button>("PrintButton"));
        Assert.Null(_window.FindControl<Button>("InfoButton"));
        Assert.True(_window.FindControl<Button>("OcrButton")!.IsVisible);
        Assert.True(_window.FindControl<Button>("OcrMenuButton")!.IsVisible);
        Assert.True(_window.FindControl<Button>("PresentButton")!.IsVisible);
        Assert.True(_window.FindControl<Button>("PageLayoutButton")!.IsVisible);

        var layer = _window.FindControl<Grid>("MoreMenuLayer")!;
        var more = _window.FindControl<Button>("MoreButton")!;
        Assert.True(more.IsVisible);
        Assert.False(layer.IsVisible);

        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        Assert.True(_window.FindControl<Button>("MorePrintItem")!.IsVisible);
        Assert.True(_window.FindControl<Button>("MoreSidebarItem")!.IsVisible);
        Assert.True(_window.FindControl<Button>("MoreLanguageItem")!.IsVisible);
        Assert.True(_window.FindControl<Button>("MoreThemeItem")!.IsVisible);
        Assert.True(_window.FindControl<Button>("MoreDetailsItem")!.IsVisible);
        Assert.False(_window.FindControl<StackPanel>("MoreLanguageOptions")!.IsVisible);

        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !layer.IsVisible);
        Assert.True(more.IsFocused);
    }

    [AvaloniaFact]
    public async Task MoreMenu_ActionsKeepExistingBehaviorAndCloseTheMenu()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);
        document.SetLanguageCommand.Execute(LocalizationService.ChineseSimplified);
        await WaitAsync(() => document.IsChineseLanguage);

        var layer = _window.FindControl<Grid>("MoreMenuLayer")!;
        var more = _window.FindControl<Button>("MoreButton")!;
        var sidebarItem = _window.FindControl<Button>("MoreSidebarItem")!;
        var sidebarLabel = _window.FindControl<TextBlock>("MoreSidebarLabel")!;
        var printItem = _window.FindControl<Button>("MorePrintItem")!;
        var detailsItem = _window.FindControl<Button>("MoreDetailsItem")!;

        Assert.True(document.IsSidebarShown);
        Assert.Equal("隐藏侧栏", sidebarLabel.Text);
        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        await ClickControlAsync(sidebarItem);
        await WaitAsync(() => !document.IsSidebarShown && !layer.IsVisible);
        Assert.False(document.IsSidebarShown);
        Assert.True(_window.FindControl<Border>("Sidebar")!.IsVisible == false);

        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        await WaitAsync(() => sidebarLabel.Text == "显示侧栏");
        Assert.Equal("显示侧栏", sidebarLabel.Text);
        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !layer.IsVisible);

        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        await ClickControlAsync(printItem);
        await WaitAsync(() => _print.Calls == 1 && !layer.IsVisible);
        Assert.Equal(1, _print.Calls);
        Assert.Equal("sample.pdf", _print.DocumentName);

        var details = Assert.IsType<Flyout>(_window.Resources["DocumentDetailsFlyout"]);
        Assert.False(details.IsOpen);
        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        await ClickControlAsync(detailsItem);
        await WaitAsync(() => details.IsOpen && !layer.IsVisible);
        Assert.True(details.IsOpen);
        Assert.True(document.IsDetailsLoaded);
        details.Hide();
    }

    [AvaloniaFact]
    public async Task MoreMenu_LanguageAndThemeSubmenusSelectDirectlyAndClose()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);
        document.SetLanguageCommand.Execute(LocalizationService.ChineseSimplified);
        await WaitAsync(() => document.IsChineseLanguage);

        var layer = _window.FindControl<Grid>("MoreMenuLayer")!;
        var more = _window.FindControl<Button>("MoreButton")!;
        var languageItem = _window.FindControl<Button>("MoreLanguageItem")!;
        var themeItem = _window.FindControl<Button>("MoreThemeItem")!;
        var languageOptions = _window.FindControl<StackPanel>("MoreLanguageOptions")!;
        var themeOptions = _window.FindControl<StackPanel>("MoreThemeOptions")!;
        var english = _window.FindControl<Button>("MoreEnglishOption")!;
        var chinese = _window.FindControl<Button>("MoreChineseOption")!;
        var system = _window.FindControl<Button>("MoreSystemThemeOption")!;
        var light = _window.FindControl<Button>("MoreLightThemeOption")!;
        var dark = _window.FindControl<Button>("MoreDarkThemeOption")!;

        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        await ClickControlAsync(languageItem);
        await WaitAsync(() => languageOptions.IsVisible);
        Assert.True(_window.FindControl<Border>("MoreSubmenuPanel")!.IsVisible);
        await WaitAsync(() => chinese.IsFocused && chinese.Classes.Contains("selected"));
        Assert.True(english.Classes.Contains("selected") == false);

        await ClickControlAsync(english);
        await WaitAsync(() => _services.Settings.Language == LocalizationService.English && !layer.IsVisible);
        Assert.Equal(LocalizationService.English, _services.Settings.Language);
        Assert.Equal("English", document.LanguageMenuValue);

        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        await ClickControlAsync(languageItem);
        await WaitAsync(() => languageOptions.IsVisible);
        await WaitAsync(() => english.Classes.Contains("selected"));
        Assert.Contains("selected", english.Classes);
        await ClickControlAsync(chinese);
        await WaitAsync(() => _services.Settings.Language == LocalizationService.ChineseSimplified && !layer.IsVisible);

        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        await ClickControlAsync(themeItem);
        await WaitAsync(() => themeOptions.IsVisible);
        await WaitAsync(() => system.IsFocused && system.Classes.Contains("selected"));
        await ClickControlAsync(dark);
        await WaitAsync(() => _services.Theme.Mode == ThemeService.DarkMode && !layer.IsVisible);
        Assert.True(document.IsDarkTheme);
        Assert.Equal("深色", document.ThemeMenuValue);

        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        await ClickControlAsync(themeItem);
        await WaitAsync(() => themeOptions.IsVisible);
        await WaitAsync(() => dark.Classes.Contains("selected"));
        Assert.Contains("selected", dark.Classes);
        Assert.DoesNotContain("selected", light.Classes);
        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !themeOptions.IsVisible && themeItem.IsFocused);
        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !layer.IsVisible && more.IsFocused);
    }

    [AvaloniaFact]
    public async Task MoreMenu_KeyboardNavigationAndOutsideClickWork()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        var layer = _window.FindControl<Grid>("MoreMenuLayer")!;
        var more = _window.FindControl<Button>("MoreButton")!;
        var print = _window.FindControl<Button>("MorePrintItem")!;
        var sidebar = _window.FindControl<Button>("MoreSidebarItem")!;
        var language = _window.FindControl<Button>("MoreLanguageItem")!;
        var languageOptions = _window.FindControl<StackPanel>("MoreLanguageOptions")!;
        var chinese = _window.FindControl<Button>("MoreChineseOption")!;
        var english = _window.FindControl<Button>("MoreEnglishOption")!;

        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        await WaitAsync(() => print.IsFocused);

        _window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        await WaitAsync(() => sidebar.IsFocused);
        _window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        await WaitAsync(() => language.IsFocused);
        _window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await WaitAsync(() => languageOptions.IsVisible && chinese.IsFocused);
        _window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        await WaitAsync(() => english.IsFocused);
        _window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        await WaitAsync(() => !languageOptions.IsVisible && language.IsFocused);
        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !layer.IsVisible && more.IsFocused);

        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        _window.MouseMove(new Point(120, 300));
        _window.MouseDown(new Point(120, 300), MouseButton.Left);
        _window.MouseUp(new Point(120, 300), MouseButton.Left);
        await WaitAsync(() => !layer.IsVisible);
        Assert.False(layer.IsVisible);
        Assert.True(more.IsFocused);
    }

    [AvaloniaFact]
    public async Task MoreMenu_OnHomeKeepsPreferencesAccessibleWithoutDocumentRows()
    {
        var layer = _window.FindControl<Grid>("MoreMenuLayer")!;
        var more = _window.FindControl<Button>("MoreButton")!;
        Assert.True(_home.IsHomeTab);
        Assert.True(more.IsVisible);

        await ClickControlAsync(more);
        await WaitAsync(() => layer.IsVisible);
        Assert.False(_window.FindControl<Button>("MorePrintItem")!.IsVisible);
        Assert.False(_window.FindControl<Button>("MoreSidebarItem")!.IsVisible);
        Assert.False(_window.FindControl<Button>("MoreDetailsItem")!.IsVisible);
        Assert.True(_window.FindControl<Button>("MoreLanguageItem")!.IsVisible);
        Assert.True(_window.FindControl<Button>("MoreThemeItem")!.IsVisible);

        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !layer.IsVisible);
        Assert.True(more.IsFocused);
    }

    [AvaloniaFact]
    public async Task ToolbarButton_WorksWhenAPageIsScrolledUnderIt()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        var pages = _window.FindControl<PdfPageList>("PagesList");
        var viewer = pages!.Viewer;
        Assert.NotNull(viewer);
        viewer!.Offset = new Vector(0, document.Pages[0].DisplayHeight * 0.8);
        await Task.Delay(200);

        var fitPage = _window.FindControl<Button>("FitPageButton");
        Assert.NotNull(fitPage);
        var center = fitPage!.TranslatePoint(
            new Point(fitPage.Bounds.Width / 2, fitPage.Bounds.Height / 2),
            _window);
        Assert.NotNull(center);

        var zoomBefore = document.Zoom;
        _window.MouseDown(center!.Value, MouseButton.Left);
        _window.MouseUp(center.Value, MouseButton.Left);

        await WaitAsync(() => Math.Abs(document.Zoom - zoomBefore) > 0.001);
        Assert.NotEqual(zoomBefore, document.Zoom);
    }

    [AvaloniaFact]
    public async Task ZoomThenEnd_LastPageUsesTheCurrentZoom()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        await FocusFirstPageAsync();
        _window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
        await WaitAsync(() => document.CurrentPage == document.PageCount);

        _window.KeyPressQwerty(PhysicalKey.Digit1, RawInputModifiers.Control);
        await WaitAsync(() => Math.Abs(document.Zoom - 1) < 0.001);

        var last = document.Pages[^1];
        await WaitAsync(() =>
            last.Image is not null &&
            Math.Abs(last.DisplayWidth - (last.WidthPoints * PageViewModel.PixelsPerPointAt100)) < 1);

        Assert.Equal(
            last.WidthPoints * PageViewModel.PixelsPerPointAt100,
            last.DisplayWidth,
            1);
    }

    [AvaloniaFact]
    public async Task DocumentDetails_LoadOnlyWhenRequested()
    {
        var document = await OpenSampleAsync();

        Assert.False(document.IsDetailsLoaded);
        await document.EnsureDocumentDetailsAsync();

        Assert.True(document.IsDetailsLoaded);
        Assert.Contains(document.Metadata, row => row.Value == "AirPDF Field Notes");

        // Asking again is a no-op, not a second parse.
        await document.EnsureDocumentDetailsAsync();
        Assert.True(document.IsDetailsLoaded);
    }

    [AvaloniaFact]
    public async Task SearchShortcut_TypesIntoThePanelAndFindsTextOnThePage()
    {
        var document = await OpenSampleAsync();
        Assert.True(await document.EnsureTextLayerAsync(1));
        await WaitAsync(() => document.Pages.Count > 0);

        var word = document.Pages[0].Words
            .Select(entry => entry.Text.Trim())
            .First(text => text.Length >= 4 && text.All(char.IsLetter));

        // Ctrl+F opens the panel and focuses the box; the text has to land there for the query
        // to be set at all.
        _window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        await WaitAsync(() => document.IsSearchOpen);

        _window.KeyTextInput(word);
        await WaitAsync(() => string.Equals(document.SearchQuery, word, StringComparison.Ordinal));
        Assert.Equal(word, document.SearchQuery);
        Assert.False(document.ShowSearchNavigation);

        // Enter in the search box runs the search.
        _window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await WaitAsync(() => document.HasSearched && !document.IsSearching);

        Assert.True(document.HasSearchResults, $"no results for '{word}'");
        Assert.NotEmpty(document.SearchResults);
        Assert.True(document.ShowSearchNavigation);

        document.IsSearching = true;
        Assert.False(document.ShowSearchNavigation);
        document.IsSearching = false;
        Assert.True(document.ShowSearchNavigation);

        // Highlights are pushed into the page view models, which is what the overlay draws.
        await WaitAsync(() => document.Pages.Any(page => page.HighlightRects.Count > 0));
        Assert.Contains(document.Pages, page => page.HighlightRects.Count > 0);

        // F3 steps to the next hit and moves the current page.
        var before = document.CurrentPage;
        _window.KeyPressQwerty(PhysicalKey.F3, RawInputModifiers.None);
        await WaitAsync(() => document.CurrentPage != before || document.SearchResults.Count == 1);
    }

    [AvaloniaFact]
    public void CtrlN_OpensANewWindow()
    {
        _window.KeyPressQwerty(PhysicalKey.N, RawInputModifiers.Control);

        Assert.Single(_windows.NewWindows);
    }

    [AvaloniaFact]
    public async Task ClosingTheWindow_WhenThePromptFails_KeepsTheWindowOpen()
    {
        var document = await OpenSampleAsync();
        await document.AddInkAtAsync(1, [(0.2, 0.5), (0.8, 0.5)]);
        Assert.True(document.HasUnsavedAnnotations);

        _dialogs.ConfirmThrows = true;
        _window.Close();
        await WaitAsync(() => document.HasError, 10_000);

        // The prompt exists to protect unsaved markup, so a failure on that path must neither
        // lose it nor end the process through the async void handler.
        Assert.True(_window.IsVisible);
        Assert.True(document.HasUnsavedAnnotations);
        Assert.Equal(_services.Localization.T("L.ErrorCloseAborted"), document.ErrorMessage);

        // Let the fixture's own dispose close the window for real.
        _dialogs.ConfirmThrows = false;
        _dialogs.NextUnsavedChoice = UnsavedChangesChoice.Discard;
        _window.Close();
        await WaitAsync(() => !_window.IsVisible, 10_000);
    }

    /// <summary>
    /// The whole placement path through the real window: the page menu arms text mode, a click on
    /// the page opens the inline editor there, and Escape writes the annotation. The mode is
    /// sticky, so it stays armed afterwards.
    /// </summary>
    [AvaloniaFact]
    public async Task PageMenuAddText_PlacesTextWhereThePageIsClicked()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        var page = document.Pages[0];
        PdfPageView? pageView = null;
        await WaitAsync(() =>
        {
            pageView = _window.GetVisualDescendants().OfType<PdfPageView>()
                .FirstOrDefault(view => ReferenceEquals(view.DataContext, page) && view.Bounds.Width > 1);
            return pageView is not null;
        });
        Assert.NotNull(pageView);

        var center = pageView!.TranslatePoint(
            new Point(pageView.Bounds.Width / 2, pageView.Bounds.Height / 2),
            _window);
        Assert.NotNull(center);

        // Right-click opens the page menu at the point; "Add text" arms the mode.
        _window.MouseDown(center!.Value, MouseButton.Right);
        _window.MouseUp(center.Value, MouseButton.Right);
        await Task.Delay(100);

        var pageList = _window.FindControl<PdfPageList>("PagesList");
        Assert.NotNull(pageList);
        var menu = pageList!.ContextMenu;
        Assert.NotNull(menu);
        menu!.Open(pageList);
        Dispatcher.UIThread.RunJobs();

        var addText = menu.Items.OfType<MenuItem>()
            .FirstOrDefault(item => Equals(item.Header, _services.Localization.T("L.AddText")));
        Assert.NotNull(addText);

        addText!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, addText));
        await WaitAsync(() => document.IsTextMode);
        Assert.True(document.IsTextMode);

        // A real menu closes itself when an item is invoked; raising the event does not, and the
        // next press would only dismiss it.
        menu.Close();
        Dispatcher.UIThread.RunJobs();

        // A left click on the page opens the editor exactly there.
        _window.MouseDown(center.Value, MouseButton.Left);
        _window.MouseUp(center.Value, MouseButton.Left);

        var editor = _window.FindControl<TextBox>("TextEditor");
        Assert.NotNull(editor);
        await WaitAsync(() => editor!.IsVisible, 5_000);
        Assert.True(editor!.IsVisible);
        Assert.True(document.IsTextEditing);

        // The editor has to look like text on the page. The Fluent template paints a focused
        // background and a 2px accent ring on its border element; both are suppressed by the
        // textInline style, so this proves the style is still applied.
        var borderElement = editor.GetVisualDescendants()
            .OfType<Border>()
            .FirstOrDefault(border => border.Name == "PART_BorderElement");
        Assert.NotNull(borderElement);
        Assert.Equal(0, borderElement!.BorderThickness.Left);

        // Page 1 of the sample is a dark cover, so the contrast default has to pick white text
        // instead of the invisible black default.
        Assert.Equal("White", document.TextColor.Name);

        editor.Text = "Typed on the page";
        Dispatcher.UIThread.RunJobs();

        // The editor has to size itself to its content: an unmeasured box would place a
        // zero-width annotation.
        Assert.True(editor.Bounds.Width > 20, $"editor width was {editor.Bounds.Width}");
        Assert.True(editor.Bounds.Height > 8, $"editor height was {editor.Bounds.Height}");

        // Escape places the text; the sticky mode stays armed for the next click.
        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !editor.IsVisible && document.HasUnsavedAnnotations, 5_000);

        Assert.False(editor.IsVisible);
        Assert.True(document.IsTextMode);
        Assert.True(document.HasUnsavedAnnotations);

        document.ShowAnnotationsTabCommand.Execute(null);
        await WaitAsync(() => !document.IsLoadingAnnotations && document.Annotations.Count > 0, 10_000);
        Assert.Contains(
            document.Annotations,
            annotation => annotation.Kind == AirPdf.Core.Models.PdfMarkupKind.FreeText &&
                          annotation.Detail == "Typed on the page");
    }

    /// <summary>
    /// The inline editor belongs to its page. When the page scrolls under it, the editor has to
    /// move with the page: left where it was on the screen, the words land on a different part of
    /// the page and the commit writes them there.
    /// </summary>
    [AvaloniaFact]
    public async Task TextEditor_MovesWithItsPageWhenThePageScrolls()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        var page = document.Pages[0];
        var pageList = _window.FindControl<PdfPageList>("PagesList");
        var layer = _window.FindControl<Canvas>("TextLayer");
        var editor = _window.FindControl<TextBox>("TextEditor");
        Assert.NotNull(pageList);
        Assert.NotNull(layer);
        Assert.NotNull(editor);

        Assert.True(await document.BeginTextModeAsync());

        await WaitAsync(() => FindPageView(page) is not null);
        var view = FindPageView(page)!;
        var click = view.TranslatePoint(new Point(view.Bounds.Width * 0.3, view.Bounds.Height * 0.3), _window);
        Assert.NotNull(click);
        _window.MouseDown(click!.Value, MouseButton.Left);
        _window.MouseUp(click.Value, MouseButton.Left);
        await WaitAsync(() => editor!.IsVisible, 5_000);

        var before = EditorOffsetFromPage(page, layer!, editor!);

        pageList!.ScrollToVerticalOffset(pageList.Viewer!.Offset.Y + 120);

        // The draft is placed on a layout pass after the scroll, so wait for that pass to settle
        // instead of for a fixed time. A draft that never follows its page runs out the deadline.
        var after = before;
        var deadline = DateTime.UtcNow.AddSeconds(3);
        do
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
            after = EditorOffsetFromPage(page, layer!, editor!);
        }
        while (DateTime.UtcNow < deadline &&
               (Math.Abs(after.X - before.X) >= 1 || Math.Abs(after.Y - before.Y) >= 1));

        Assert.True(
            Math.Abs(after.X - before.X) < 1 && Math.Abs(after.Y - before.Y) < 1,
            $"the editor moved {after.X - before.X:0.#},{after.Y - before.Y:0.#} px against its page");
    }

    /// <summary>The realised view of a page, or null while it is scrolled out of the list.</summary>
    private PdfPageView? FindPageView(object page) =>
        _window.GetVisualDescendants().OfType<PdfPageView>()
            .FirstOrDefault(view => ReferenceEquals(view.DataContext, page) && view.Bounds.Width > 1);

    /// <summary>The editor's canvas position measured from its page's top-left corner.</summary>
    private Point EditorOffsetFromPage(object page, Canvas layer, TextBox editor)
    {
        var view = FindPageView(page);
        Assert.NotNull(view);
        var origin = view!.TranslatePoint(new Point(0, 0), layer);
        Assert.NotNull(origin);
        return new Point(Canvas.GetLeft(editor) - origin!.Value.X, Canvas.GetTop(editor) - origin.Value.Y);
    }

    /// <summary>
    /// Text mode is sticky, so a press on the words of an existing note used to start a new box on
    /// top of them, and the note could not be reopened without leaving the mode. A press on the
    /// note reopens it for editing instead.
    /// </summary>
    [AvaloniaFact]
    public async Task TextMode_PressOnAnExistingNoteReopensIt()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        var page = document.Pages[0];
        await WaitAsync(() => FindPageView(page) is not null);
        var view = FindPageView(page)!;

        Assert.True(await document.BeginTextModeAsync());
        Assert.True(await document.CommitTextAsync(1, "Existing note", new AirPdf.Core.Models.PdfSearchRect(0.3, 0.3, 0.3, 0.06)));

        var editor = _window.FindControl<TextBox>("TextEditor");
        Assert.NotNull(editor);

        var press = view.TranslatePoint(new Point(view.Bounds.Width * 0.35, view.Bounds.Height * 0.33), _window);
        Assert.NotNull(press);
        _window.MouseDown(press!.Value, MouseButton.Left);
        _window.MouseUp(press.Value, MouseButton.Left);

        await WaitAsync(() => editor!.IsVisible, 5_000);
        Assert.True(document.IsReediting);
        Assert.Equal("Existing note", editor.Text);
    }

    /// <summary>
    /// Zoom changes the page's size on screen. An open draft keeps its place on the page, which
    /// means the same fraction of the page rather than the same number of screen pixels.
    /// </summary>
    [AvaloniaFact]
    public async Task TextEditor_KeepsItsPlaceOnThePageWhenTheZoomChanges()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        var page = document.Pages[0];
        var layer = _window.FindControl<Canvas>("TextLayer");
        var editor = _window.FindControl<TextBox>("TextEditor");
        Assert.NotNull(layer);
        Assert.NotNull(editor);

        Assert.True(await document.BeginTextModeAsync());

        await WaitAsync(() => FindPageView(page) is not null);
        var view = FindPageView(page)!;
        var click = view.TranslatePoint(new Point(view.Bounds.Width * 0.3, view.Bounds.Height * 0.3), _window);
        Assert.NotNull(click);
        _window.MouseDown(click!.Value, MouseButton.Left);
        _window.MouseUp(click.Value, MouseButton.Left);
        await WaitAsync(() => editor!.IsVisible, 5_000);

        var before = EditorOffsetFromPage(page, layer!, editor!);
        var fractionBefore = new Point(before.X / view.Bounds.Width, before.Y / view.Bounds.Height);

        document.Zoom *= 1.5;

        var fractionAfter = fractionBefore;
        var deadline = DateTime.UtcNow.AddSeconds(3);
        do
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
            var current = FindPageView(page);
            if (current is not null && current.Bounds.Width > 0)
            {
                var offset = EditorOffsetFromPage(page, layer!, editor!);
                fractionAfter = new Point(offset.X / current.Bounds.Width, offset.Y / current.Bounds.Height);
            }
        }
        while (DateTime.UtcNow < deadline &&
               (Math.Abs(fractionAfter.X - fractionBefore.X) >= 0.01 ||
                Math.Abs(fractionAfter.Y - fractionBefore.Y) >= 0.01));

        Assert.True(
            Math.Abs(fractionAfter.X - fractionBefore.X) < 0.01 && Math.Abs(fractionAfter.Y - fractionBefore.Y) < 0.01,
            $"the editor sits at {fractionAfter.X:0.###},{fractionAfter.Y:0.###} of the page, was {fractionBefore.X:0.###},{fractionBefore.Y:0.###}");
    }

    /// <summary>
    /// A note being re-edited stops being drawn on the page, so the editor is the only place its
    /// words appear. Cancelling the edit puts the note back.
    /// </summary>
    [AvaloniaFact]
    public async Task ReeditingANote_HidesItOnThePageUntilTheEditEnds()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        var page = document.Pages[0];
        Assert.True(await document.CommitTextAsync(
            1,
            "Edit me",
            new AirPdf.Core.Models.PdfSearchRect(0.3, 0.3, 0.3, 0.06)));
        await WaitForRevisionToSettleAsync(page);
        var beforeReedit = page.ImageRevision;

        var existing = Assert.Single(await document.GetFreeTextsAsync(1));
        Assert.True(await document.BeginReeditAsync(existing));

        // Hiding the note is a change to the document, so the page is drawn again without it.
        await WaitAsync(() => page.ImageRevision > beforeReedit, 10_000);
        Assert.True(page.ImageRevision > beforeReedit, "the page was not drawn again after the note was hidden");
        Assert.True(document.IsReediting);
        Assert.Single(await document.GetFreeTextsAsync(1));

        var afterHide = page.ImageRevision;
        document.CancelTextEditing();

        await WaitAsync(() => page.ImageRevision > afterHide, 10_000);
        Assert.True(page.ImageRevision > afterHide, "the page was not drawn again after the note was shown again");
        Assert.False(document.IsReediting);
        Assert.Single(await document.GetFreeTextsAsync(1));
    }
    /// The bin removes the words from the document and the page is drawn again without them. A page
    /// that is not repainted keeps showing the deleted words, which is how the delete looked broken.
    /// </summary>
    [AvaloniaFact]
    public async Task DeletingAReeditedText_RepaintsThePageWithoutTheWords()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        var page = document.Pages[0];
        var beforeAdd = page.ImageRevision;

        Assert.True(await document.CommitTextAsync(
            1,
            "Delete me",
            new AirPdf.Core.Models.PdfSearchRect(0.3, 0.3, 0.3, 0.06)));
        await WaitAsync(() => page.ImageRevision > beforeAdd, 10_000);
        Assert.True(page.ImageRevision > beforeAdd, "the page was not drawn again after the text was added");

        // Let any follow-up render settle, so the revision taken here only moves for the delete.
        await WaitForRevisionToSettleAsync(page);
        var afterAdd = page.ImageRevision;

        var existing = Assert.Single(await document.GetFreeTextsAsync(1));
        Assert.True(await document.BeginReeditAsync(existing));
        Assert.True(await document.DeleteReeditTargetAsync());

        await WaitAsync(() => page.ImageRevision > afterAdd, 10_000);
        Assert.True(page.ImageRevision > afterAdd, "the page was not drawn again after the text was deleted");
        Assert.Empty(await document.GetFreeTextsAsync(1));
    }

    /// <summary>Waits until the page has stopped being redrawn, so a revision taken after it is stable.</summary>
    private static async Task WaitForRevisionToSettleAsync(PageViewModel page)
    {
        var revision = page.ImageRevision;
        var unchangedSince = DateTime.UtcNow;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
            if (page.ImageRevision != revision)
            {
                revision = page.ImageRevision;
                unchangedSince = DateTime.UtcNow;
            }
            else if ((DateTime.UtcNow - unchangedSince).TotalMilliseconds > 300)
            {
                return;
            }
        }
    }

    /// <summary>
    /// The text tool is offered: its toolbar button shows while a document is open, and the page
    /// menu carries the Add text item. Hiding either of them again should be a deliberate change.
    /// </summary>
    [AvaloniaFact]
    public async Task TextModeEntryPoints_AreOffered()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        var toolbarButton = _window.FindControl<Button>("TextToolButton");
        Assert.NotNull(toolbarButton);
        await WaitAsync(() => toolbarButton!.IsVisible, 5_000);
        Assert.True(toolbarButton!.IsVisible);

        var pageList = _window.FindControl<PdfPageList>("PagesList");
        Assert.NotNull(pageList);
        var menu = pageList!.ContextMenu;
        Assert.NotNull(menu);

        // The headers are DynamicResources, so they only resolve once the menu is opened.
        menu!.Open(pageList);
        Dispatcher.UIThread.RunJobs();

        var addText = menu.Items.OfType<MenuItem>()
            .FirstOrDefault(item => Equals(item.Header, _services.Localization.T("L.AddText")));
        Assert.NotNull(addText);
        Assert.True(addText!.IsVisible);
        menu.Close();
    }

    /// <summary>A second Escape, with no editor open, is the only way out of the sticky mode.</summary>
    [AvaloniaFact]
    public async Task TextMode_LeavesWhenEscapeIsPressedWithNoEditorOpen()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        Assert.True(await document.BeginTextModeAsync());
        Assert.True(document.IsTextMode);

        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !document.IsTextMode, 5_000);
        Assert.False(document.IsTextMode);
    }

    [AvaloniaFact]
    public async Task ClosingTheWindow_WithUnsavedMarkup_AsksFirst()
    {
        var document = await OpenSampleAsync();
        await document.AddInkAtAsync(1, [(0.2, 0.5), (0.8, 0.5)]);
        Assert.True(document.HasUnsavedAnnotations);
        _dialogs.NextUnsavedChoice = UnsavedChangesChoice.Discard;

        _window.Close();
        await WaitAsync(() => !_window.IsVisible, 10_000);

        Assert.Equal(1, _dialogs.UnsavedPrompts);
        Assert.False(_window.IsVisible);
    }

    [AvaloniaFact]
    public async Task LanguageShortcut_ChangesWhatTheWindowShowsAndRemembersIt()
    {
        // The sidebar only exists once a document is open, and that is where the tab headers
        // come from, so the switch is checked against strings the reader can actually see.
        await OpenSampleAsync();
        await WaitAsync(() => _window.GetVisualDescendants().OfType<TextBlock>()
            .Any(block => block.Text == "Bookmarks"));

        Assert.Equal("Bookmarks", _services.Localization.T("L.Bookmarks"));
        Assert.Contains(
            _window.GetVisualDescendants().OfType<TextBlock>(),
            block => block.Text == "Bookmarks");

        _window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Control | RawInputModifiers.Shift);
        await WaitAsync(() => _services.Localization.IsChinese);
        Assert.True(_services.Localization.IsChinese);

        // The strings are resources, so the visual tree has to have been refreshed, not just
        // the view model properties.
        await WaitAsync(() => _window.GetVisualDescendants().OfType<TextBlock>()
            .Any(block => block.Text == "书签"));
        Assert.Contains(
            _window.GetVisualDescendants().OfType<TextBlock>(),
            block => block.Text == "书签");

        // The choice is written to the settings file, so a new window starts in it.
        Assert.Equal(LocalizationService.ChineseSimplified, _services.Settings.Language);
        Assert.Contains(
            "\"language\": \"zh-CN\"",
            File.ReadAllText(Path.Combine(_settingsDirectory, "settings.json")));
    }

    [AvaloniaFact]
    public async Task HighlightShortcut_RendersTheHighlightWithoutSavingACopy()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages[0].Image is not null);

        _window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        await WaitAsync(() => document.HasSelection);

        var page = document.Pages[0];
        var revision = page.ImageRevision;

        _window.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        await WaitAsync(() => document.HasUnsavedAnnotations);

        // The page already had a bitmap at this width, and a render that skips that case leaves
        // the highlight invisible until the reader saves a copy and reopens it - which is exactly
        // what was reported.
        await WaitAsync(() => page.ImageRevision > revision);
        Assert.True(page.ImageRevision > revision);
    }
    [AvaloniaFact]
    public async Task UndoShortcut_TakesBackTheHighlightAndReRenders()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages[0].Image is not null);

        _window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        await WaitAsync(() => document.HasSelection);
        _window.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        await WaitAsync(() => document.CanUndoAnnotation);

        var page = document.Pages[0];
        var revision = page.ImageRevision;

        _window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);

        // The flags flip before the async work finishes, so wait for the status line the command
        // writes when it is done; otherwise the fixture can dispose the service mid-flight.
        await WaitAsync(() => !document.CanUndoAnnotation && document.StatusMessage == _services.Localization.T("L.Undone"));

        Assert.False(document.CanUndoAnnotation);

        // Undoing is also a document change, so the page has to be redrawn to show the highlight
        // disappear.
        await WaitAsync(() => page.ImageRevision > revision);
        Assert.True(page.ImageRevision > revision);
    }
    [AvaloniaFact]
    public async Task RedoShortcut_AppliesTheHighlightAgain()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        _window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        await WaitAsync(() => document.HasSelection);
        _window.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        await WaitAsync(() => document.CanUndoAnnotation);

        _window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        await WaitAsync(() => document.CanRedoAnnotation && !document.CanUndoAnnotation);
        Assert.False(document.CanUndoAnnotation);

        _window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        await WaitAsync(() => document.CanUndoAnnotation && document.StatusMessage == _services.Localization.T("L.Redone"));

        Assert.True(document.CanUndoAnnotation);
        Assert.False(document.CanRedoAnnotation);
    }
    [AvaloniaFact]
    public async Task EscapeAfterSelectAll_ClearsTheSelection()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        _window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        await WaitAsync(() => document.HasSelection);
        Assert.True(document.HasSelection);

        // Until now a select-all could not be undone without selecting something else.
        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !document.HasSelection);

        Assert.False(document.HasSelection);
        Assert.DoesNotContain(document.Pages, page => page.SelectionRects.Count > 0);
    }

    /// <summary>
    /// Escape is the keyboard way out of a tool. It left drawing mode but not erasing mode, so
    /// the eraser could only be turned off with the button.
    /// </summary>
    [AvaloniaFact]
    public async Task Escape_LeavesDrawingAndErasingModes()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0);

        document.ToggleInkModeCommand.Execute(null);
        Assert.True(document.IsInkMode);

        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !document.IsInkMode);
        Assert.False(document.IsInkMode);

        document.ToggleEraserModeCommand.Execute(null);
        Assert.True(document.IsEraserMode);

        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !document.IsEraserMode);
        Assert.False(document.IsEraserMode);
    }

    /// <summary>
    /// The tool cursor must follow a shortcut or menu command immediately. Waiting for another
    /// PointerMoved left the ordinary arrow underneath a stationary pointer even though the
    /// tool was already active.
    /// </summary>
    [AvaloniaFact]
    public async Task ToolCursors_FollowModeChangesWithoutMovingTheMouse()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0 && document.Pages[0].Image is not null);
        var view = _window.GetVisualDescendants().OfType<PdfPageView>().First(candidate => candidate.Bounds.Width > 1);
        var center = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), _window)!.Value;
        _window.MouseMove(center);
        await Task.Delay(50);
        Assert.True(IsDefaultCursor(_window.Cursor));
        Assert.True(IsDefaultCursor(PointerOverCursor()));

        _window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Shift);
        await WaitAsync(() => document.IsInkMode);
        await Task.Delay(50);
        var penCursor = _window.Cursor;
        Assert.False(
            IsDefaultCursor(penCursor),
            "the pen cursor was not applied after the keyboard toggle");
        Assert.False(
            IsDefaultCursor(PointerOverCursor()),
            "the pointer-over control did not receive the pen cursor");
        Assert.Same(penCursor, PointerOverCursor());

        document.ToggleEraserModeCommand.Execute(null);
        await WaitAsync(() => document.IsEraserMode);
        await Task.Delay(50);
        var eraserCursor = _window.Cursor;
        Assert.False(IsDefaultCursor(eraserCursor), "the eraser cursor was not applied");
        Assert.NotSame(penCursor, eraserCursor);
        Assert.Same(eraserCursor, PointerOverCursor());

        document.ToggleEraserModeCommand.Execute(null);
        await WaitAsync(() => !document.IsEraserMode);
        await Task.Delay(50);
        Assert.True(IsDefaultCursor(_window.Cursor), "leaving the tool did not restore the pointer");
        Assert.True(IsDefaultCursor(PointerOverCursor()), "the pointer-over control kept the eraser cursor");
    }

    /// <summary>
    /// Each tab owns its mode, so switching tabs has to recompute the cursor from the newly
    /// active tab without requiring the mouse to move first.
    /// </summary>
    [AvaloniaFact]
    public async Task ToolCursors_FollowTheActiveTabWithoutWaitingForPointerMovement()
    {
        var first = await OpenSampleAsync();
        await WaitAsync(() => first.Pages.Count > 0 && first.Pages[0].Image is not null);
        var view = _window.GetVisualDescendants().OfType<PdfPageView>().First(candidate => candidate.Bounds.Width > 1);
        var center = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), _window)!.Value;
        _window.MouseMove(center);
        await Task.Delay(50);

        first.ToggleEraserModeCommand.Execute(null);
        await WaitAsync(() => first.IsEraserMode);
        await Task.Delay(50);
        var firstEraser = _window.Cursor;
        Assert.False(IsDefaultCursor(firstEraser));
        Assert.Same(firstEraser, PointerOverCursor());

        _window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.Control);
        await WaitAsync(() => !ReferenceEquals(_window.DataContext, first));
        await Task.Delay(100);
        var second = Assert.IsType<MainWindowViewModel>(_window.DataContext);
        Assert.True(IsDefaultCursor(_window.Cursor), "the new empty tab inherited the old tool cursor");
        Assert.True(IsDefaultCursor(PointerOverCursor()));

        var secondPath = Path.Combine(_settingsDirectory, "sample-second.pdf");
        Directory.CreateDirectory(_settingsDirectory);
        File.Copy(SamplePath, secondPath);
        await second.OpenPathAsync(secondPath);
        await WaitAsync(() => second.Pages.Count > 0 && second.Pages[0].Image is not null);
        await Task.Delay(150);

        _window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Shift);
        await WaitAsync(() => second.IsInkMode);
        await Task.Delay(50);
        var secondPen = _window.Cursor;
        Assert.False(IsDefaultCursor(secondPen), "the new tab did not show the pen cursor");
        Assert.NotSame(firstEraser, secondPen);
        Assert.Same(secondPen, PointerOverCursor());

        var tabList = _window.FindControl<ListBox>("TabList")!;
        tabList.SelectedItem = first;
        await WaitAsync(() => ReferenceEquals(_window.DataContext, first));
        await Task.Delay(100);
        Assert.False(IsDefaultCursor(_window.Cursor), "returning to the old tab lost its eraser cursor");
        Assert.NotSame(secondPen, _window.Cursor);
        Assert.Same(_window.Cursor, PointerOverCursor());

        tabList.SelectedItem = second;
        await WaitAsync(() => ReferenceEquals(_window.DataContext, second));
        await Task.Delay(100);
        Assert.False(IsDefaultCursor(_window.Cursor), "returning to the pen tab lost its cursor");
        Assert.NotSame(firstEraser, _window.Cursor);
        Assert.Same(_window.Cursor, PointerOverCursor());
    }

    [AvaloniaFact]
    public async Task ToolCursors_StayOnTopOfLinksAndReturnToHandAfterLeavingToolMode()
    {
        var document = await OpenAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "links.pdf"));
        await WaitAsync(() => document.Pages.Count > 0 && document.Pages[0].Image is not null);
        await document.EnsureLinksAsync(1);
        await WaitAsync(() => document.Pages[0].Links.Count > 0);

        PdfPageView? view = null;
        await WaitAsync(() =>
        {
            view = _window.GetVisualDescendants().OfType<PdfPageView>()
                .FirstOrDefault(candidate =>
                    ReferenceEquals(candidate.DataContext, document.Pages[0]) && candidate.Bounds.Width > 1);
            return view is not null;
        });
        Assert.NotNull(view);

        var link = document.Pages[0].Links[0];
        var local = new Point(
            (link.Bounds.X + (link.Bounds.Width / 2)) * view!.Bounds.Width,
            (link.Bounds.Y + (link.Bounds.Height / 2)) * view.Bounds.Height);
        var point = view.TranslatePoint(local, _window);
        Assert.NotNull(point);

        _window.MouseMove(point!.Value);
        await Task.Delay(50);
        var handCursor = _window.Cursor;
        Assert.False(IsDefaultCursor(handCursor), "hovering a link did not show the hand cursor");
        Assert.Same(handCursor, PointerOverCursor());

        _window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Shift);
        await WaitAsync(() => document.IsInkMode);
        await Task.Delay(50);
        var penCursor = _window.Cursor;
        Assert.False(IsDefaultCursor(penCursor), "entering pen mode over a link did not show the pen");
        Assert.NotSame(handCursor, penCursor);
        Assert.Same(penCursor, PointerOverCursor());

        _window.MouseMove(point.Value);
        await Task.Delay(50);
        Assert.Same(penCursor, _window.Cursor);
        Assert.Same(penCursor, PointerOverCursor());

        document.ToggleInkModeCommand.Execute(null);
        await WaitAsync(() => !document.IsInkMode);
        await Task.Delay(50);
        Assert.Same(handCursor, _window.Cursor);
        Assert.Same(handCursor, PointerOverCursor());
    }

    [AvaloniaFact]
    public async Task DiagnosticShortcut_WritesAProbeBlockOnDemand()
    {
        // The report of blank pages has to be captured where it happens, so the shortcut has to
        // work in a normal build without any environment variable.
        var log = Path.Combine(Path.GetTempPath(), "airpdf-render-probe.txt");
        if (File.Exists(log))
        {
            File.Delete(log);
        }

        try
        {
            var document = await OpenSampleAsync();
            await WaitAsync(() => document.Pages.Count > 0);

            _window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Shift);
            await WaitAsync(() => File.Exists(log));

            Assert.True(File.Exists(log), "the shortcut did not write the diagnostic file");
            var text = File.ReadAllText(log);
            Assert.Contains("manual", text);
            Assert.Contains("realized=", text);
        }
        finally
        {
            if (File.Exists(log))
            {
                File.Delete(log);
            }
        }
    }
    [AvaloniaFact]
    public async Task UpdateCheck_OnABuildThatIsNotInstalled_ShowsNoBanner()
    {
        // The test build is a folder build, so Velopack reports it as not installed and the
        // reader must not advertise an update it cannot apply.
        Assert.False(_services.Updates.IsInstalled);

        var document = await OpenSampleAsync();

        Assert.Null(await _services.Updates.CheckForUpdatesAsync());

        // No phantom update affordance: no banner, no button, nothing to apply.
        Assert.False(document.HasUpdate);
        Assert.False(document.IsUpdateReady);
        Assert.False(document.CanApplyUpdate);

        // The command stays executable because it falls back to a check, so what matters is
        // that invoking it on a build that cannot install updates starts nothing.
        await document.ApplyUpdateCommand.ExecuteAsync(null);
        Assert.False(document.IsUpdating);
        Assert.False(document.HasUpdate);
        Assert.False(document.IsUpdateReady);
    }

    /// <summary>
    /// The reported path end to end: draw, look at the page, erase, undo, save. Rendering the
    /// page is what used to strip the annotation's colour, so the restored stroke came back
    /// black. This goes through the real window and the real document so the render is part of
    /// the test rather than simulated.
    /// </summary>
    [AvaloniaFact]
    public async Task ErasingAndUndoingAStroke_KeepsItsColour()
    {
        var target = Path.Combine(Path.GetTempPath(), $"airpdf-e2e-erase-{Guid.NewGuid():N}.pdf");
        File.Copy(SamplePath, target);

        try
        {
            var document = await OpenAsync(target);
            var page = document.Pages[0];
            await WaitAsync(() => page.Image is not null);

            var blue = document.Palette.Single(colour => colour.Name == "Blue");
            document.SetInkColor(blue);

            var revision = page.ImageRevision;
            await document.AddInkAtAsync(1, [(0.2, 0.5), (0.8, 0.5)]);

            // Wait for the page to be drawn with the stroke, because that render is what makes
            // PDFium discard the standard colour entries.
            await WaitAsync(() => page.ImageRevision > revision);

            document.ToggleEraserModeCommand.Execute(null);
            document.BeginErase();
            Assert.True(await document.EraseAtAsync(1, 0.5, 0.5));
            document.EndErase();

            await document.UndoAnnotationCommand.ExecuteAsync(null);
            await document.SaveDocumentCommand.ExecuteAsync(null);

            using var probe = new PdfDocumentService();
            await probe.OpenAsync(target);
            var ink = Assert.Single(await probe.GetInksAsync(target, 1));
            Assert.Equal(blue.Red, ink.Red);
            Assert.Equal(blue.Green, ink.Green);
            Assert.Equal(blue.Blue, ink.Blue);

            // Let go of the file so the temporary copy can be removed.
            document.CloseDocumentCommand.Execute(null);
        }
        finally
        {
            try
            {
                File.Delete(target);
            }
            catch (IOException)
            {
                // A leftover temporary file must not fail the test.
            }
        }
    }

    /// <summary>
    /// Closing a tab has to leave the window on Home, and a document opened from Home's recent
    /// list has to render. Removing the selected item clears the tab strip's two-way selection
    /// before the close code used to check it, so the window kept the closed tab as its
    /// DataContext: Home appeared because that view model reported no document, but opening the
    /// file from its recent list ran on the disposed view model. Every page stayed blank at the
    /// right reading position, and the next click crashed on the disposed document service.
    /// </summary>
    [AvaloniaFact]
    public async Task ClosingATabThenOpeningItFromRecent_RendersTheDocumentAgain()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0 && document.Pages[0].Image is not null);

        // Remember a position away from page one, because the report was about reopening at
        // the last reading position rather than at the top.
        document.UpdateCurrentPageFromScroll(2, 0.1);
        document.SaveReadingPositionNow();
        await Task.Delay(300);

        _window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.Control);
        await WaitAsync(() => Tabs().All(tab => tab.IsHomeTab), 10_000);

        // The window itself must be showing Home, not the disposed document view model.
        var home = Assert.IsType<MainWindowViewModel>(_window.DataContext);
        Assert.True(home.IsHomeTab);
        Assert.Same(Tabs().Single(tab => tab.IsHomeTab), home);

        var recent = home.RecentFiles.FirstOrDefault(
            item => string.Equals(item.FilePath, SamplePath, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(recent);

        recent!.OpenCommand.Execute(null);

        MainWindowViewModel? reopened = null;
        await WaitAsync(() =>
        {
            reopened = Tabs().FirstOrDefault(tab => !tab.IsHomeTab && tab.IsDocumentOpen);
            return reopened is not null;
        }, 10_000);

        Assert.NotNull(reopened);
        Assert.NotSame(document, reopened);

        // It has to return to the remembered page, and that page has to be rendered.
        await WaitAsync(() => reopened!.CurrentPage == 2, 10_000);
        Assert.Equal(2, reopened.CurrentPage);

        await WaitAsync(() => reopened.Pages.Count > 1 && reopened.Pages[1].Image is not null, 20_000);

        var page = reopened.Pages[1];
        Assert.NotNull(page.Image);
        Assert.False(page.HasRenderError, page.RenderError);
        Assert.True(HasInk(page.Image!), "the reopened page rendered blank");
    }

    /// <summary>
    /// Opening a file that already has a tab selects that tab instead of starting a second
    /// document session over the same file. With two sessions, saving in either failed because
    /// the other still held the file open, and the reader saw "the change could not be applied".
    /// </summary>
    [AvaloniaFact]
    public async Task OpeningTheSameFileFromRecent_SelectsItsTabAndSavingStillWorks()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"airpdf-e2e-same-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, "same.pdf");
        File.Copy(SamplePath, target);

        try
        {
            var document = await OpenAsync(target);
            await WaitAsync(() => document.Pages.Count > 0 && document.Pages[0].Image is not null);

            document.GoHomeCommand.Execute(null);
            await WaitAsync(() => _window.DataContext is MainWindowViewModel { IsHomeTab: true }, 10_000);
            var home = Assert.IsType<MainWindowViewModel>(_window.DataContext);

            var recent = home.RecentFiles.FirstOrDefault(
                item => string.Equals(item.FilePath, target, StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(recent);

            recent!.OpenCommand.Execute(null);
            await Task.Delay(800);

            // The existing tab must be selected, not a second session created.
            Assert.Same(document, _window.DataContext);
            Assert.Same(document, Assert.Single(Tabs(), tab => !tab.IsHomeTab));

            // Saving has to land now that no other session holds the file.
            await document.AddInkAtAsync(1, [(0.2, 0.5), (0.8, 0.5)]);
            await document.SaveDocumentCommand.ExecuteAsync(null);
            Assert.False(document.HasError, document.ErrorMessage);

            using var probe = new PdfDocumentService();
            await probe.OpenAsync(target);
            Assert.Single(await probe.GetInksAsync(target, 1));

            document.CloseDocumentCommand.Execute(null);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory must not fail the test.
            }
        }
    }

    /// <summary>
    /// Issue #3: the canvas is a list, so its own keyboard handling moved the selection by one
    /// item on every arrow press - and with one page per item that is a whole page, which threw
    /// the reader off the line they were following. An arrow press has to scroll a small step,
    /// and one press must not be able to reach the next page.
    /// </summary>
    [AvaloniaFact]
    public async Task ArrowKeys_ScrollASmallStepInsteadOfTurningThePage()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 0 && document.Pages[0].Image is not null);

        var (_, viewer) = await FocusFirstPageAsync();

        var before = viewer.Offset.Y;
        var step = ScrollNavigation.LineStep(viewer.Viewport.Height);

        _window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        await WaitAsync(() => viewer.Offset.Y > before);
        Assert.Equal(before + step, viewer.Offset.Y, 1);

        // One page is far taller than one step, so the press cannot cross into the next page.
        var pageHeight = document.Pages[0].DisplayHeight;
        Assert.True(step < pageHeight);
        Assert.True(
            viewer.Offset.Y < pageHeight,
            $"one arrow press moved {viewer.Offset.Y:F0}px, which is a page");
        Assert.Equal(1, document.CurrentPage);

        _window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        await WaitAsync(() => viewer.Offset.Y > before + step);
        Assert.Equal(before + step * 2, viewer.Offset.Y, 1);
        Assert.Equal(1, document.CurrentPage);

        _window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        await WaitAsync(() => viewer.Offset.Y < before + step * 2);
        Assert.Equal(before + step, viewer.Offset.Y, 1);
    }

    /// <summary>
    /// Home and End belong to the same canvas scrolling as the arrows. The list used to answer
    /// them by selecting the first or last page, which is a page-level jump; they now reach the
    /// document's ends without touching the selection.
    /// </summary>
    [AvaloniaFact]
    public async Task HomeAndEnd_ScrollToTheEndsOfTheDocument()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        var (_, viewer) = await FocusFirstPageAsync();
        var last = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);

        _window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
        await WaitAsync(() => viewer.Offset.Y > 0);
        Assert.Equal(last, viewer.Offset.Y, 1);

        _window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
        await WaitAsync(() => viewer.Offset.Y <= 0.5);
        Assert.Equal(0, viewer.Offset.Y, 1);
    }

    /// <summary>
    /// The full middle-button gesture through Avalonia's real pointer pipeline: middle press
    /// anchors, moving below it scrolls, two quiet seconds sleep the HUD without stopping the
    /// scroll, a move wakes it, and Escape ends it.
    /// </summary>
    [AvaloniaFact]
    public async Task MiddleClickAutoscroll_Scrolls_Sleeps_AndWakes()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        var pages = _window.FindControl<PdfPageList>("PagesList");
        Assert.NotNull(pages);
        var viewer = pages!.Viewer;
        Assert.NotNull(viewer);
        var hud = _window.FindControl<AutoScrollHud>("AutoScrollOverlay");
        Assert.NotNull(hud);

        await WaitAsync(() => pages.Bounds.Width > 100 && pages.Bounds.Height > 100 && viewer!.Viewport.Height > 100);
        _window.UpdateLayout();

        var start = pages.TranslatePoint(
            new Point(pages.Bounds.Width * 0.55, pages.Bounds.Height * 0.42),
            _window)!.Value;
        var down = start + new Vector(0, 120);
        var session = _window.AutoScrollSession;
        var before = viewer!.Offset.Y;

        _window.MouseMove(start);
        _window.MouseDown(start, MouseButton.Middle);
        _window.MouseUp(start, MouseButton.Middle);
        await WaitAsync(() => session.IsActive);
        Assert.True(session.IsActive);
        Assert.True(hud!.IsVisible);
        Assert.Equal(AutoScrollDirection.None, session.Direction);
        var hint = hud.FindControl<Canvas>("HintLayer");
        Assert.NotNull(hint);
        Assert.True(hint!.Opacity > 0.5, $"first-use hint should be visible, opacity={hint.Opacity}");

        // A middle press alone must not move the page.
        await Task.Delay(180);
        Assert.Equal(before, viewer.Offset.Y, 1);

        _window.MouseMove(down);
        await WaitAsync(() => session.Direction == AutoScrollDirection.Down);
        await WaitAsync(() => viewer.Offset.Y > before + 20, 3_000);
        var anchor = session.Anchor;
        Assert.False(session.IsHidden);

        // Two seconds of pointer silence hide the HUD but keep the gesture and the page moving.
        await WaitAsync(() => session.IsHidden, 4_000);
        Assert.True(session.IsActive);
        var hiddenAt = viewer.Offset.Y;
        await WaitAsync(() => viewer.Offset.Y > hiddenAt + 10, 1_500);
        Assert.True(session.IsActive);

        // Moving beyond the 2 DIP jitter threshold wakes the HUD without moving the anchor.
        _window.MouseMove(down + new Vector(6, 0));
        await WaitAsync(() => !session.IsHidden);
        Assert.Equal(anchor, session.Anchor);
        Assert.True(session.IsActive);

        // The boundary label is a real localized HUD child, and reaching the bottom wakes it.
        var maxOffset = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
        viewer.Offset = new Vector(viewer.Offset.X, maxOffset);
        await WaitAsync(() => session.Edge == AutoScrollEdge.Bottom);
        var edgeTag = hud.FindControl<Border>("EdgeTag");
        var edgeText = hud.FindControl<TextBlock>("EdgeText");
        Assert.NotNull(edgeTag);
        Assert.NotNull(edgeText);
        Assert.True(edgeTag!.IsVisible);
        Assert.False(string.IsNullOrWhiteSpace(edgeText!.Text));
        Assert.False(session.IsHidden);

        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitAsync(() => !session.IsActive);
        Assert.False(session.IsActive);
        Assert.False(hud.IsVisible);
    }

    [AvaloniaFact]
    public async Task MiddleClickAutoscroll_EndsOnWheelAndWhenLeavingTheCanvas()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        var pages = _window.FindControl<PdfPageList>("PagesList");
        Assert.NotNull(pages);
        var viewer = pages!.Viewer;
        Assert.NotNull(viewer);
        await WaitAsync(() => pages.Bounds.Width > 100 && pages.Bounds.Height > 100 && viewer!.Viewport.Height > 100);
        _window.UpdateLayout();

        var start = pages.TranslatePoint(
            new Point(pages.Bounds.Width * 0.55, pages.Bounds.Height * 0.42),
            _window)!.Value;
        var down = start + new Vector(0, 100);
        var session = _window.AutoScrollSession;

        // A wheel event ends autoscroll and belongs to normal scrolling.
        _window.MouseMove(start);
        _window.MouseDown(start, MouseButton.Middle);
        _window.MouseUp(start, MouseButton.Middle);
        await WaitAsync(() => session.IsActive);
        _window.MouseMove(down);
        await WaitAsync(() => session.Direction == AutoScrollDirection.Down);
        _window.MouseWheel(down, new Vector(0, -1), RawInputModifiers.None);
        await WaitAsync(() => !session.IsActive);
        Assert.False(session.IsActive);

        // Moving the captured pointer out of the reader also ends the gesture.
        _window.MouseMove(start);
        _window.MouseDown(start, MouseButton.Middle);
        _window.MouseUp(start, MouseButton.Middle);
        await WaitAsync(() => session.IsActive);
        _window.MouseMove(down);
        await WaitAsync(() => session.Direction == AutoScrollDirection.Down);
        _window.MouseMove(pages.TranslatePoint(new Point(-40, pages.Bounds.Height / 2), _window)!.Value);
        await WaitAsync(() => !session.IsActive);
        Assert.False(session.IsActive);
    }

    /// <summary>
    /// Puts keyboard focus where a reader's click puts it: on the page under the pointer. The
    /// list itself is not focusable, so its items are what receive the keys, and focusing one
    /// scrolls it into view - that has to settle before a step is measured.
    /// </summary>
    private async Task<(PdfPageList Pages, ScrollViewer Viewer)> FocusFirstPageAsync()
    {
        var pages = _window.FindControl<PdfPageList>("PagesList");
        Assert.NotNull(pages);
        var viewer = pages!.Viewer;
        Assert.NotNull(viewer);

        var page = pages.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault();
        Assert.NotNull(page);
        Assert.True(page!.Focus(), "the page never took keyboard focus");
        await WaitAsync(() => page.IsFocused);
        Assert.True(page.IsFocused, "the page never took keyboard focus");

        // The bring-into-view request from the focus change lands on the next layout pass.
        await Task.Delay(250);

        return (pages, viewer!);
    }

    /// <summary>
    /// The whole pointer path, not just the selection controller: pressing inside a word and
    /// dragging over part of it has to copy only the characters under the drag. The press
    /// handler awaits the document service before it starts selecting, so the test pumps until
    /// the selection exists instead of assuming the press finished synchronously.
    /// </summary>
    [AvaloniaFact]
    public async Task DraggingInsideAWord_SelectsOnlyTheCharactersCovered()
    {
        var document = await OpenSampleAsync();
        await WaitAsync(() => document.Pages.Count > 1 && document.Pages[0].Image is not null);

        // Page 2 is the body text, so its words have several characters to drag across.
        Assert.True(await document.EnsureTextLayerAsync(2));
        document.NavigateToPage(2);

        var page = document.Pages[1];
        var word = page.Words.First(candidate =>
            candidate.CharCount >= 5 && candidate.Chars.All(character => character.Text.Length == 1));

        PdfPageView? pageView = null;
        await WaitAsync(() =>
        {
            pageView = _window.GetVisualDescendants().OfType<PdfPageView>()
                .FirstOrDefault(view => ReferenceEquals(view.DataContext, page) && view.Bounds.Width > 1);
            return pageView is not null;
        });
        Assert.NotNull(pageView);

        var start = PagePoint(pageView!, word, 1);
        var end = PagePoint(pageView!, word, 3);

        _window.MouseDown(start, MouseButton.Left);

        // The press handler is async: it checks for a note under the pointer first.
        await Task.Delay(200);
        _window.MouseMove(end);
        await Task.Delay(100);
        _window.MouseUp(end, MouseButton.Left);

        await WaitAsync(() => document.HasSelection);
        Assert.Equal(word.Text[1..4], document.GetSelectedText());

        Point PagePoint(PdfPageView view, AirPdf.Core.Models.PdfTextWord textWord, int index)
        {
            var bounds = textWord.Chars[index].Bounds;
            var local = new Point(
                (bounds.X + (bounds.Width / 2)) * view.Bounds.Width,
                (bounds.Y + (bounds.Height / 2)) * view.Bounds.Height);
            var point = view.TranslatePoint(local, _window);
            Assert.NotNull(point);
            return point!.Value;
        }
    }

    private static bool IsDefaultCursor(Cursor? cursor) =>
        cursor is null || ReferenceEquals(cursor, Cursor.Default);

    private Cursor? PointerOverCursor() =>
        (((IInputRoot)_window).PointerOverElement as InputElement)?.Cursor;

    /// <summary>True when a rendered page carries anything other than paper white.</summary>
    private static bool HasInk(Avalonia.Media.Imaging.WriteableBitmap bitmap)
    {
        using var buffer = bitmap.Lock();
        var pixels = new byte[buffer.RowBytes * buffer.Size.Height];
        System.Runtime.InteropServices.Marshal.Copy(buffer.Address, pixels, 0, pixels.Length);

        for (var y = 4; y < buffer.Size.Height; y += 12)
        {
            for (var x = 4; x < buffer.Size.Width; x += 12)
            {
                var offset = (y * buffer.RowBytes) + (x * 4);
                if (pixels[offset] < 245 || pixels[offset + 1] < 245 || pixels[offset + 2] < 245)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Opens the sample from the home tab, which is how a reader gets a document: the open lands
    /// in a new tab and that tab becomes active.
    /// </summary>
    private Task<MainWindowViewModel> OpenSampleAsync() => OpenAsync(SamplePath);

    private async Task<MainWindowViewModel> OpenAsync(string path)
    {
        await _home.OpenPathAsync(path);

        MainWindowViewModel? document = null;
        await WaitAsync(() =>
        {
            document = Tabs().FirstOrDefault(tab => !tab.IsHomeTab && tab.IsDocumentOpen && tab.Pages.Count > 0);
            return document is not null;
        });

        if (document is null)
        {
            // A bare timeout says nothing; carry the state that explains it.
            throw new InvalidOperationException(
                $"The sample never opened. busy={_home.IsBusy} hasError={_home.HasError} " +
                $"error='{_home.ErrorMessage}' tabs={Tabs().Count} open={_home.IsDocumentOpen}");
        }

        Assert.Same(document, _window.DataContext);
        return document;
    }

    private IReadOnlyList<MainWindowViewModel> Tabs()
    {
        var list = _window.FindControl<ListBox>("TabList");
        Assert.NotNull(list);

        return list!.ItemsSource is IEnumerable<MainWindowViewModel> tabs ? tabs.ToList() : [];
    }

    private static async Task WaitAsync(Func<bool> condition, int timeoutMs = 20_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(50);
        }
    }

    private async Task ClickControlAsync(Control control)
    {
        _window.UpdateLayout();
        var center = control.TranslatePoint(
            new Point(control.Bounds.Width / 2, control.Bounds.Height / 2),
            _window);
        Assert.NotNull(center);
        _window.MouseMove(center!.Value);
        await Task.Delay(30);
        _window.MouseDown(center.Value, MouseButton.Left);
        _window.MouseUp(center.Value, MouseButton.Left);
        await Task.Delay(60);
    }

    private static async Task WaitForPresentationPageAsync(
        PresentationOverlay overlay,
        int pageNumber,
        int timeoutMs)
    {
        await WaitAsync(
            () => overlay.CurrentPageNumber == pageNumber && !overlay.IsTransitioning,
            timeoutMs);
        Assert.Equal(pageNumber, overlay.CurrentPageNumber);
        Assert.False(overlay.IsTransitioning);
    }

    /// <summary>
    /// Stands in for the Win32 print dialog: records what the view model asked to print and
    /// completes immediately, so Ctrl+P can be exercised without a printer.
    /// </summary>
    private sealed class FakePrintService : IPrintService
    {
        public bool IsSupported => true;

        public int Calls { get; private set; }

        public string? DocumentName { get; private set; }

        public int PageCount { get; private set; }

        public Task<PrintOutcome?> PrintAsync(
            PrintJobRequest request,
            IProgress<PrintProgress>? progress,
            CancellationToken cancellationToken)
        {
            Calls++;
            DocumentName = request.DocumentName;
            PageCount = request.PageCount;
            return Task.FromResult<PrintOutcome?>(new PrintOutcome("Test queue", 1, request.PageCount));
        }
    }

    private sealed class StubDialogService : IUserDialogService
    {
        public Task<string?> PickPdfAsync() => Task.FromResult<string?>(null);

        public Task<string?> PromptPasswordAsync(string fileName, bool isRetry) =>
            Task.FromResult<string?>(null);

        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;

        public Task<string?> PickSavePathAsync(string suggestedName) => Task.FromResult<string?>(null);

        public Task<string?> PromptTextAsync(string title, string heading, string fieldLabel, string initialValue) =>
            Task.FromResult(NextText);

        /// <summary>Text the next text prompt returns, or null to cancel it.</summary>
        public string? NextText { get; set; }

        public UnsavedChangesChoice NextUnsavedChoice { get; set; } = UnsavedChangesChoice.Discard;

        /// <summary>Makes the unsaved-changes prompt fail, as a broken dialog would.</summary>
        public bool ConfirmThrows { get; set; }

        public int UnsavedPrompts { get; private set; }

        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(string fileName)
        {
            UnsavedPrompts++;

            if (ConfirmThrows)
            {
                throw new InvalidOperationException("The unsaved-changes prompt failed.");
            }

            return Task.FromResult(NextUnsavedChoice);
        }
    }

    private sealed class StubWindowService : IWindowService
    {
        public List<string?> NewWindows { get; } = [];

        public void OpenNewWindow(string? filePath = null) => NewWindows.Add(filePath);

        public void OpenInNewWindow(string filePath) => NewWindows.Add(filePath);
    }
}
