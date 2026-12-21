using AirPdf.App.Controls;
using AirPdf.App.Rendering;
using AirPdf.App.Services;
using AirPdf.App.ViewModels;
using AirPdf.Core.Models;
using AirPdf.Core.Services;
using AirPdf.App.Views;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace AirPdf.App.Tests;

/// <summary>
/// Builds the real window so XAML regressions (bad property, missing resource, broken
/// template) fail the test suite instead of failing at startup.
/// </summary>
public sealed class MainWindowXamlTests : IDisposable
{
    private readonly string _settingsDirectory =
        Path.Combine(Path.GetTempPath(), $"airpdf-xaml-{Guid.NewGuid():N}");

    private static readonly string SamplePath =
        Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");

    public void Dispose()
    {
        if (Directory.Exists(_settingsDirectory))
        {
            Directory.Delete(_settingsDirectory, recursive: true);
        }
    }

    [AvaloniaFact]
    public void MainWindow_BuildsItsXaml()
    {
        var window = CreateWindow();

        // Windows are deliberately not closed: Closing writes window state to the
        // settings file, and these tests use a throwaway directory.
        Assert.NotNull(window.Content);
        Assert.NotNull(window.DataContext);
    }

    [AvaloniaFact]
    public void UnsavedChangesDialog_BuildsItsXaml()
    {
        var dialog = new UnsavedChangesDialog("sample.pdf", new LocalizationService());

        Assert.NotNull(dialog.Content);
        Assert.False(string.IsNullOrWhiteSpace(dialog.Title));
    }

    /// <summary>
    /// Two windows over one <see cref="AppServices"/> is what the app does. They must build
    /// independently and share the settings instance.
    /// </summary>
    [AvaloniaFact]
    public void TwoWindows_ShareServices_ButNotViewModels()
    {
        var services = new AppServices(_settingsDirectory);
        var windows = new StubWindowService();

        var first = new MainWindow(services, windows, null, restoreWindowPosition: true);
        var second = new MainWindow(services, windows, null, restoreWindowPosition: false);

        var firstModel = Assert.IsType<MainWindowViewModel>(first.DataContext);
        var secondModel = Assert.IsType<MainWindowViewModel>(second.DataContext);

        Assert.NotSame(firstModel, secondModel);
        Assert.Same(firstModel.Settings, secondModel.Settings);
    }

    /// <summary>
    /// The context menu lives in a popup, outside the window's compiled-binding scope,
    /// so it is worth asserting that its items really reach the view model commands.
    /// </summary>
    [AvaloniaFact]
    public void PageCanvasContextMenu_ReachesTheViewModelCommands()
    {
        var window = CreateWindow();
        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);
        var pages = window.FindControl<PdfPageList>("PagesList");
        Assert.NotNull(pages);
        Assert.NotNull(pages!.ContextMenu);

        pages.ContextMenu!.Open(pages);

        var items = pages.ContextMenu.Items.OfType<MenuItem>().ToList();
        var commands = items
            .Select(item => item.Command)
            .Where(command => command is not null)
            .ToList();

        Assert.NotEmpty(commands);
        Assert.Contains(commands, command => ReferenceEquals(command, viewModel.CopySelectionCommand));
        Assert.Contains(commands, command => ReferenceEquals(command, viewModel.OpenContainingFolderCommand));
        Assert.Contains(commands, command => ReferenceEquals(command, viewModel.OpenInNewWindowCommand));

        // "Open in new tab" is a Click handler rather than a command: the tab host lives on
        // the window, not on the document view model the menu binds to.
        Assert.Contains(items, item => item.Command is null);
    }

    /// <summary>
    /// The tab strip binds to the tab host rather than to the document, so it declares its
    /// own data type instead of opting out of compiled bindings. This asserts those bindings
    /// resolve at runtime, since a wrong data type fails silently rather than at build time.
    /// </summary>
    [AvaloniaFact]
    public void TabStrip_BindsToTheTabHost()
    {
        var window = CreateWindow();
        var list = window.FindControl<ListBox>("TabList");

        Assert.NotNull(list);
        var tabs = Assert.IsAssignableFrom<IEnumerable<MainWindowViewModel>>(list!.ItemsSource);
        var home = Assert.Single(tabs);
        Assert.True(home.IsHomeTab);
        Assert.Same(home, list.SelectedItem);
        Assert.Equal(
            ScrollBarVisibility.Auto,
            ScrollViewer.GetHorizontalScrollBarVisibility(list));
    }

    /// <summary>
    /// Page navigation has its own left-hand group above the thumbnail rail; the document
    /// tools stay in the centred group. A regression here would silently move the page box
    /// back into the middle of the toolbar.
    /// </summary>
    [AvaloniaFact]
    public void ToolbarNavigation_StaysAtTheLeftWithThePageBox()
    {
        var window = CreateWindow();
        var navigation = window.FindControl<StackPanel>("ToolbarNavigation");
        var pageBox = window.FindControl<TextBox>("PageNumberBox");

        Assert.NotNull(navigation);
        Assert.NotNull(pageBox);
        Assert.Equal(0, Grid.GetColumn(navigation!));
        Assert.Equal(HorizontalAlignment.Left, navigation!.HorizontalAlignment);
        Assert.Contains(pageBox, navigation.GetVisualDescendants().OfType<TextBox>());
    }

    /// <summary>
    /// Windows 11 only shows Snap Layouts when the custom maximize button participates in
    /// non-client hit testing as HTMAXBUTTON. This pins the marker so the button cannot
    /// silently fall back to a plain client button.
    /// </summary>
    [AvaloniaFact]
    public void WindowsCustomChrome_MarksMaximizeAsNonClient()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var window = CreateWindow();
        var button = window.FindControl<Button>("MaximizeWindowButton");

        Assert.NotNull(button);
        Assert.Equal(
            Win32Properties.Win32HitTestValue.MaxButton,
            Win32Properties.GetNonClientHitTestResult(button!));
    }

    /// <summary>
    /// An indeterminate ProgressBar keeps its animation clock running after its parent is
    /// hidden. The busy spinner therefore has to stop being indeterminate when the document
    /// finishes opening, otherwise the closed welcome screen repaints at 60 fps forever.
    /// </summary>
    [AvaloniaFact]
    public void BusyProgressBar_OnlyAnimatesWhileBusy()
    {
        var window = CreateWindow();
        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);
        var bar = window.FindControl<ProgressBar>("BusyProgressBar");

        Assert.NotNull(bar);
        Assert.False(bar!.IsIndeterminate);

        viewModel.IsBusy = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(bar.IsIndeterminate);

        viewModel.IsBusy = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(bar.IsIndeterminate);
    }

    [AvaloniaFact]
    public void Fullscreen_ShowsExitControlInsteadOfMaximize()
    {
        var window = CreateWindow();
        var maximize = window.FindControl<Button>("MaximizeWindowButton");
        var exitFullScreen = window.FindControl<Button>("ExitFullScreenButton");
        var hint = window.FindControl<Border>("FullscreenHint");
        var tabStrip = window.FindControl<Border>("TabStrip");
        var toolbar = window.FindControl<Border>("Toolbar");
        var statusBar = window.FindControl<Border>("StatusBar");
        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);

        Assert.NotNull(maximize);
        Assert.NotNull(exitFullScreen);
        Assert.NotNull(hint);
        Assert.NotNull(tabStrip);
        Assert.NotNull(toolbar);
        Assert.NotNull(statusBar);
        Assert.True(maximize!.IsVisible);
        Assert.False(exitFullScreen!.IsVisible);
        Assert.False(hint!.IsVisible);
        Assert.True(tabStrip!.IsVisible);
        Assert.True(toolbar!.IsVisible);
        Assert.True(statusBar!.IsVisible);
        Assert.False(viewModel.IsReadingMode);

        window.WindowState = WindowState.FullScreen;

        Assert.False(maximize.IsVisible);
        Assert.True(exitFullScreen.IsVisible);
        Assert.True(hint.IsVisible);
        Assert.False(tabStrip.IsVisible);
        Assert.False(toolbar.IsVisible);
        Assert.False(statusBar.IsVisible);
        Assert.True(viewModel.IsReadingMode);

        window.WindowState = WindowState.Normal;

        Assert.True(maximize.IsVisible);
        Assert.False(exitFullScreen.IsVisible);
        Assert.False(hint.IsVisible);
        Assert.True(tabStrip.IsVisible);
        Assert.True(toolbar.IsVisible);
        Assert.True(statusBar.IsVisible);
        Assert.False(viewModel.IsReadingMode);
    }

    /// <summary>
    /// The high-contrast palette is compiled into a class rather than loaded by resource URI,
    /// because the URI form is annotated as requiring unreferenced code and a trimmed build
    /// cannot guarantee it. Constructing it has to yield the full brush set: a missing key
    /// falls through to the light/dark palette and produces unreadable combinations.
    /// </summary>
    [AvaloniaFact]
    public void HighContrastPalette_IsCompiledWithEveryBrush()
    {
        var palette = new AirPdf.App.Styles.HighContrastPalette();

        string[] required =
        [
            "AppBackgroundBrush", "ToolbarBackgroundBrush", "TabBarBackgroundBrush",
            "TabActiveBackgroundBrush", "TabActiveBorderBrush", "TabActiveIconBrush",
            "TabCloseBrush", "StatusBackgroundBrush",
            "SidebarBackgroundBrush", "SurfaceBrush", "SurfaceAltBrush", "SurfaceHoverBrush",
            "SurfacePressedBrush", "PagePlaceholderBrush", "BorderBrush", "BorderStrongBrush",
            "DialogFrameBorderBrush",
            "TextPrimaryBrush", "TextSecondaryBrush", "TextTertiaryBrush", "InverseTextBrush",
            "AccentBrush", "AccentHoverBrush", "AccentSoftBrush", "AccentTextBrush",
            "TealBrush", "TealSoftBrush", "ShadowBrush", "PageShadowBrush", "OverlayScrimBrush",
            "SearchHighlightBrush", "SearchActiveBrush", "DangerBrush", "DangerSoftBrush",
            "SystemAccentColor", "SystemAccentColorBrush", "TextFillColorPrimaryBrush",
            "TextFillColorSecondaryBrush", "TextFillColorTertiaryBrush",
            "TextControlBackground", "TextControlBackgroundPointerOver",
            "TextControlBackgroundFocused", "TextControlBorderBrush",
            "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused",
            "TextControlForeground",
            // The scrollbar floats over a white page as well as the black chrome, so its
            // palette cannot fall through to the light one.
            "ScrollBarThumbBrush", "ScrollBarThumbHoverBrush", "ScrollBarThumbPressedBrush",
            "ScrollBarThumbBorderBrush", "ScrollBarThumbBorderThickness"
        ];

        foreach (var key in required)
        {
            Assert.True(palette.TryGetResource(key, null, out var value), $"missing brush: {key}");
            Assert.NotNull(value);
        }

        Assert.Equal(required.Length, palette.Count);
    }

    /// <summary>
    /// Selecting high contrast merges the palette; leaving it removes the same instance.
    /// </summary>
    [AvaloniaFact]
    public void HighContrastMode_MergesAndRemovesTheCompiledPalette()
    {
        var application = Application.Current!;
        var services = new AppServices(_settingsDirectory);

        services.Theme.Set(ThemeService.HighContrastMode, persist: false);

        var merged = application.Resources.MergedDictionaries;
        Assert.Contains(merged, dictionary => dictionary is AirPdf.App.Styles.HighContrastPalette);

        services.Theme.Set(ThemeService.DarkMode, persist: false);

        Assert.DoesNotContain(merged, dictionary => dictionary is AirPdf.App.Styles.HighContrastPalette);
    }
    /// <summary>
    /// The bookmark panel binds to the view model's own list and starts empty, which is what a
    /// document without bookmarks shows. A wrong x:DataType would fail silently here.
    /// </summary>
    [AvaloniaFact]
    public void BookmarksPanel_BindsToTheViewModelList()
    {
        var window = CreateWindow();
        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);
        var list = window.FindControl<ListBox>("BookmarkList");

        Assert.NotNull(list);
        Assert.Same(viewModel.Bookmarks, list!.ItemsSource);
        Assert.True(viewModel.HasNoBookmarks);
        Assert.False(viewModel.IsBookmarksTabSelected);
    }

    [AvaloniaFact]
    public async Task BookmarksPanel_StretchesRowsOnTheSameLeftAxisAndShowsDefaultPageOnce()
    {
        var services = new AppServices(_settingsDirectory);
        services.Theme.Set(ThemeService.LightMode, persist: false);
        services.Settings.OpenTabs = [SamplePath];
        services.Settings.SelectedTabPath = SamplePath;
        var pageOne = services.Localization.Format("L.BookmarkPageFormat", 1);
        var pageFive = services.Localization.Format("L.BookmarkPageFormat", 5);
        services.SettingsService.AddBookmark(services.Settings, SamplePath, 1, 0, pageOne);
        services.SettingsService.AddBookmark(services.Settings, SamplePath, 5, 0, "Chapter 5");
        services.SettingsService.Save(services.Settings);

        var window = new MainWindow(services, new StubWindowService(), null, restoreWindowPosition: true);
        window.Show();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (window.DataContext is not MainWindowViewModel { IsHomeTab: false }
               || window.FindControl<ListBox>("TabList")?.ItemsSource is not
                   IEnumerable<MainWindowViewModel> tabs
               || tabs.Count(tab => !tab.IsHomeTab) < 1
               || tabs.First(tab => !tab.IsHomeTab).Pages.Count == 0)
        {
            if (DateTime.UtcNow >= deadline)
            {
                break;
            }

            await Task.Delay(20);
        }

        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);
        Assert.False(viewModel.IsHomeTab);
        viewModel.IsBookmarksTabSelected = true;
        await Task.Delay(30);
        var list = window.FindControl<ListBox>("BookmarkList");
        var addButton = window.FindControl<Button>("AddBookmarkButton");
        Assert.NotNull(list);
        Assert.NotNull(addButton);
        list!.UpdateLayout();
        addButton!.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var containers = list.GetRealizedContainers().OfType<ListBoxItem>().ToList();
        Assert.Equal(2, containers.Count);
        var unnamed = containers.Single(item => item.DataContext is UserBookmarkViewModel { PageNumber: 1 });
        var named = containers.Single(item => item.DataContext is UserBookmarkViewModel { PageNumber: 5 });

        var unnamedContent = unnamed
            .GetVisualDescendants()
            .OfType<Border>()
            .Single(border => border.Classes.Contains("bookmarkRowContent"));
        var namedContent = named
            .GetVisualDescendants()
            .OfType<Border>()
            .Single(border => border.Classes.Contains("bookmarkRowContent"));
        Assert.Equal(HorizontalAlignment.Stretch, unnamed.HorizontalContentAlignment);
        Assert.True(
            unnamedContent.Bounds.Width > list.Bounds.Width - 24,
            $"bookmark row narrowed to {unnamedContent.Bounds.Width} inside a {list.Bounds.Width} list");
        Assert.Equal(unnamedContent.Bounds.Width, namedContent.Bounds.Width, 1);
        Assert.True(addButton.Bounds.Width > list.Bounds.Width - 24);

        var addLabel = addButton
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .Single(block => block.Text == services.Localization.T("L.AddBookmarkLabel"));
        var unnamedTitle = unnamed
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .Single(block => block.IsVisible && block.Text == pageOne);
        var namedTitle = named
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .Single(block => block.IsVisible && block.Text == "Chapter 5");
        var namedPage = named
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .Single(block => block.IsVisible && block.Text == pageFive);

        var addX = addLabel.TranslatePoint(new Point(0, 0), window)!.Value.X;
        var unnamedX = unnamedTitle.TranslatePoint(new Point(0, 0), window)!.Value.X;
        var namedX = namedTitle.TranslatePoint(new Point(0, 0), window)!.Value.X;
        var namedPageX = namedPage.TranslatePoint(new Point(0, 0), window)!.Value.X;
        Assert.InRange(Math.Abs(addX - unnamedX), 0, 0.5);
        Assert.InRange(Math.Abs(unnamedX - namedX), 0, 0.5);
        Assert.InRange(Math.Abs(namedX - namedPageX), 0, 0.5);

        // The generated page title is rendered once; the subtitle is reserved for custom names.
        Assert.Single(
            unnamed.GetVisualDescendants().OfType<TextBlock>(),
            block => block.IsVisible && block.Text == pageOne);

        var rowRoot = unnamed
            .GetVisualDescendants()
            .OfType<Border>()
            .Single(border => border.Name == "ItemRoot");
        var rowCenter = unnamed
            .TranslatePoint(new Point(unnamed.Bounds.Width / 2, unnamed.Bounds.Height / 2), window)!.Value;
        window.MouseMove(rowCenter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(30);
        Dispatcher.UIThread.RunJobs();
        Assert.True(unnamed.IsPointerOver);
        Assert.Equal(Color.Parse("#EDE7DD"), Assert.IsType<SolidColorBrush>(rowRoot.Background).Color);

        var remove = unnamed
            .GetVisualDescendants()
            .OfType<Button>()
            .Single(button => button.Classes.Contains("bookmarkRemove"));
        var removeCenter = remove
            .TranslatePoint(new Point(remove.Bounds.Width / 2, remove.Bounds.Height / 2), window)!.Value;
        window.MouseMove(removeCenter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(30);
        Dispatcher.UIThread.RunJobs();
        Assert.True(remove.IsPointerOver);
        Assert.True(unnamed.IsPointerOver);
        Assert.Equal(Color.Parse("#EDE7DD"), Assert.IsType<SolidColorBrush>(rowRoot.Background).Color);
        var removeChrome = remove
            .GetVisualDescendants()
            .OfType<ContentPresenter>()
            .Single(presenter => presenter.Name == "PART_ContentPresenter");
        Assert.Equal(Color.Parse("#F8E2DD"), Assert.IsType<SolidColorBrush>(removeChrome.Background).Color);

        Assert.True(unnamed.Focus(NavigationMethod.Tab, KeyModifiers.None));
        Dispatcher.UIThread.RunJobs();
        var focusRing = unnamed
            .GetVisualDescendants()
            .OfType<Border>()
            .Single(border => border.Name == "FocusRing");
        Assert.True(focusRing.IsVisible);
        Assert.Equal(Color.Parse("#E3563B"), Assert.IsType<SolidColorBrush>(focusRing.BorderBrush).Color);

        Assert.True(named.Focus(NavigationMethod.Tab, KeyModifiers.None));
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(30);
        Assert.Equal(5, viewModel.CurrentPage);

        window.Close();
    }
    /// <summary>The logo in the toolbar is the way back to the welcome screen.</summary>
    [AvaloniaFact]
    public void HomeButton_IsBoundToTheGoHomeCommand()
    {
        var window = CreateWindow();
        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);
        var button = window.FindControl<Button>("HomeButton");

        Assert.NotNull(button);
        Assert.Same(viewModel.GoHomeCommand, button!.Command);
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)));
    }
    /// <summary>
    /// Item containers are reused when the page list switches documents. The previous page used
    /// to stay active, keeping its bitmap and rendering in the background, which is what made
    /// switching tabs and scrolling creep upwards in memory.
    /// </summary>
    [AvaloniaFact]
    public void PdfPageView_ReleasesThePreviousPageWhenItsDataContextChanges()
    {
        using var documents = new PdfDocumentService();
        var localization = new LocalizationService();
        var sample = Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");
        var renderer = new PdfPageRenderer(documents, sample, null);
        var first = new PageViewModel(renderer, new PdfPageInfo(1, 612, 792), localization);
        var second = new PageViewModel(renderer, new PdfPageInfo(2, 612, 792), localization);

        var view = new PdfPageView { DataContext = first };
        var window = new Window { Content = view, Width = 420, Height = 620 };

        try
        {
            window.Show();
            Assert.True(first.IsActive);

            view.DataContext = second;

            Assert.False(first.IsActive);
            Assert.True(second.IsActive);
        }
        finally
        {
            window.Close();
            first.Dispose();
            second.Dispose();
        }
    }
    /// <summary>
    /// The thumbnail rail reuses containers too. The old thumbnail must be deactivated when the
    /// container is rebound, or it keeps its bitmap and can keep rendering off-screen.
    /// </summary>
    [AvaloniaFact]
    public void ThumbnailView_ReleasesThePreviousThumbnailWhenItsDataContextChanges()
    {
        using var documents = new PdfDocumentService();
        var localization = new LocalizationService();
        var sample = Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");
        var renderer = new PdfPageRenderer(documents, sample, null);
        var first = new ThumbnailViewModel(renderer, new PdfPageInfo(1, 612, 792));
        var second = new ThumbnailViewModel(renderer, new PdfPageInfo(2, 612, 792));

        var view = new ThumbnailView { DataContext = first };
        var window = new Window { Content = view, Width = 420, Height = 620 };

        try
        {
            window.Show();
            Assert.True(first.IsActive);

            view.DataContext = second;

            Assert.False(first.IsActive);
            Assert.True(second.IsActive);
        }
        finally
        {
            window.Close();
            first.Dispose();
            second.Dispose();
        }
    }

    /// <summary>
    /// The pen and its palette arrow have to read as one control: the arrow used to be a tiny
    /// separate button with its own hover and height, which is what made the pair look unrelated.
    /// </summary>
    [AvaloniaFact]
    public void ThePenAndItsPalette_AreOneSegmentedControl()
    {
        var window = CreateWindow();
        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);
        var group = window.FindControl<Border>("InkToolGroup");
        var pen = window.FindControl<Button>("InkButton");
        var palette = window.FindControl<Button>("InkPaletteButton");

        Assert.NotNull(group);
        Assert.NotNull(pen);
        Assert.NotNull(palette);

        Assert.Same(viewModel.ToggleInkModeCommand, pen!.Command);
        Assert.NotNull(palette!.Flyout);
        Assert.Contains("toolGroup", group!.Classes);
        Assert.Contains("toolMain", pen.Classes);
        Assert.Contains("toolCaret", palette.Classes);

        // Both buttons live in the one group, so the group owns the hover and active background.
        var stack = Assert.IsType<StackPanel>(group.Child);
        Assert.Contains(pen, stack.Children);
        Assert.Contains(palette, stack.Children);

        viewModel.IsInkMode = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("active", group.Classes);
    }

    /// <summary>
    /// A text note carries one colour, so picking a colour with a few words selected changes the
    /// whole note. The palette says so, because finding that out by doing it reads as a bug.
    /// </summary>
    [AvaloniaFact]
    public void TheTextPalette_SaysTheColourCoversTheWholeText()
    {
        var window = CreateWindow();

        var hint = window.FindControl<TextBlock>("TextColourHint");
        Assert.NotNull(hint);

        // The line is a DynamicResource, so it only resolves once the flyout is open.
        var button = window.FindControl<Button>("TextColorButton");
        Assert.NotNull(button);
        var flyout = Assert.IsType<Flyout>(button!.Flyout);
        flyout.ShowAt(button);
        Dispatcher.UIThread.RunJobs();

        try
        {
            var expected = new LocalizationService().T("L.TextColourWholeNote");
            Assert.False(string.IsNullOrWhiteSpace(expected));
            Assert.Equal(expected, hint!.Text);
        }
        finally
        {
            flyout.Hide();
        }
    }

    /// <summary>
    /// The live stroke is the same annotation the reader is about to commit, so its thickness
    /// binding has to follow the page's scale: a hard-coded 2 made the line jump when released.
    /// </summary>
    [AvaloniaFact]
    public void LiveInkOverlay_UsesThePagePreviewThickness()
    {
        using var documents = new PdfDocumentService();
        var localization = new LocalizationService();
        var sample = Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");
        var renderer = new PdfPageRenderer(documents, sample, null);
        var page = new PageViewModel(renderer, new PdfPageInfo(1, 612, 792), localization);
        page.InkWidthPoints = 4;

        var view = new PdfPageView { DataContext = page };
        var window = new Window { Content = view, Width = 420, Height = 620 };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var overlay = Assert.Single(view.GetVisualDescendants().OfType<InkOverlay>());
            Assert.Equal(page.InkPreviewThickness, overlay.StrokeThickness, 3);

            page.ApplyZoom(2);
            Assert.Equal(page.InkPreviewThickness, overlay.StrokeThickness, 3);
        }
        finally
        {
            window.Close();
            page.Dispose();
        }
    }

    [AvaloniaFact]
    public async Task Startup_RestoresOpenTabsFromTheSavedSession()
    {
        var services = new AppServices(_settingsDirectory);
        services.Settings.OpenTabs = [SamplePath];
        services.Settings.SelectedTabPath = SamplePath;
        services.SettingsService.Save(services.Settings);

        var window = new MainWindow(services, new StubWindowService(), null, restoreWindowPosition: true);
        window.Show();

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (window.FindControl<ListBox>("TabList")?.ItemsSource is not
                   IEnumerable<MainWindowViewModel> tabs ||
               tabs.Count(tab => !tab.IsHomeTab) < 1 ||
               tabs.First(tab => !tab.IsHomeTab).Pages.Count == 0)
        {
            if (DateTime.UtcNow >= deadline)
            {
                break;
            }

            await Task.Delay(20);
        }

        var tabList = window.FindControl<ListBox>("TabList");
        var documentTabs = Assert.IsAssignableFrom<IEnumerable<MainWindowViewModel>>(tabList!.ItemsSource)
            .Where(tab => !tab.IsHomeTab)
            .ToList();
        Assert.Single(documentTabs);
        Assert.Equal(SamplePath, documentTabs[0].FilePath);
        Assert.Same(documentTabs[0], window.DataContext);

        tabList.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var documentContainer = tabList.GetRealizedContainers()
            .OfType<ListBoxItem>()
            .FirstOrDefault(item => item.DataContext is MainWindowViewModel { IsHomeTab: false });
        var tabBorder = documentContainer?
            .GetVisualDescendants()
            .OfType<Border>()
            .FirstOrDefault(border => border.ContextMenu is not null);
        Assert.NotNull(tabBorder?.ContextMenu);
        tabBorder!.ContextMenu!.Open(tabBorder);
        Dispatcher.UIThread.RunJobs();
        var tabMenuItems = tabBorder.ContextMenu.Items.OfType<MenuItem>().ToList();
        Assert.Contains(
            tabMenuItems,
            item => Equals(item.Header, services.Localization.T("L.OpenContainingFolder")));
        Assert.Contains(
            tabMenuItems,
            item => Equals(item.Header, services.Localization.T("L.CloseTab")));

        window.Close();
    }

    private MainWindow CreateWindow()
    {
        var services = new AppServices(_settingsDirectory);
        return new MainWindow(services, new StubWindowService(), null, restoreWindowPosition: true);
    }

    private sealed class StubWindowService : IWindowService
    {
        public void OpenNewWindow(string? filePath = null)
        {
        }

        public void OpenInNewWindow(string filePath)
        {
        }
    }
}
