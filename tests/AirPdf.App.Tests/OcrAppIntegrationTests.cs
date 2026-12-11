using AirPdf.App.Services;
using AirPdf.App.Controls;
using AirPdf.App.ViewModels;
using AirPdf.App.Views;
using AirPdf.Core.Models;
using AirPdf.Core.Services;
using AirPdf.Core.Services.Ocr;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SkiaSharp;
using Xunit;

namespace AirPdf.App.Tests;

/// <summary>
/// The App half of OCR: the loader must deliver externally produced text layers, and the
/// recognize command must not spend a render on a page that already has text.
/// </summary>
public sealed class OcrAppIntegrationTests : IDisposable
{
    private static readonly string SampleAsset =
        Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");

    private readonly string _settingsDirectory =
        Path.Combine(Path.GetTempPath(), $"airpdf-ocr-app-{Guid.NewGuid():N}");

    private readonly string _fixtureDirectory =
        Path.Combine(Path.GetTempPath(), $"airpdf-ocr-fixture-{Guid.NewGuid():N}");

    private string SamplePath => Path.Combine(_fixtureDirectory, "sample.pdf");

    public OcrAppIntegrationTests()
    {
        Directory.CreateDirectory(_fixtureDirectory);
        File.Copy(SampleAsset, SamplePath, overwrite: true);
    }

    public void Dispose()
    {
        TryDelete(_fixtureDirectory);
        TryDelete(_settingsDirectory);
    }

    [Fact]
    public async Task TextLayerLoader_PublishAsync_DeliversThePageAsLoaded()
    {
        using var documents = new PdfDocumentService();
        PdfTextPage? delivered = null;
        using var loader = new TextLayerLoader(
            new PdfTextService(documents),
            "missing.pdf",
            password: null,
            pageCount: 4,
            page =>
            {
                delivered = page;
                return Task.CompletedTask;
            });

        var page = CreatePage(2);

        await loader.PublishAsync(page);

        Assert.Same(page, delivered);
        Assert.True(loader.IsLoaded(2));
        Assert.Equal(1, loader.LoadedCount);
    }

    [AvaloniaFact]
    public async Task RecognizeDocumentCommand_OnADocumentWithText_DoesNotRunOcr()
    {
        var services = new AppServices(_settingsDirectory);
        using var documents = new PdfDocumentService();
        var viewModel = new MainWindowViewModel(
            services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            new StubDialogService(),
            new StubWindowService());
        await viewModel.OpenPathAsync(SamplePath);

        Assert.True(viewModel.IsOcrAvailable);
        Assert.True(viewModel.CanRecognizeText);

        await viewModel.RecognizeDocumentTextCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsOcrRunning);
        Assert.Equal(services.Localization.T("L.OcrAlreadyHasText"), viewModel.StatusMessage);
        Assert.False(viewModel.HasOcrStatus);

        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public async Task RecognizePageCommand_OnAPageWithText_DoesNotRunOcr()
    {
        var services = new AppServices(_settingsDirectory);
        using var documents = new PdfDocumentService();
        var viewModel = new MainWindowViewModel(
            services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            new StubDialogService(),
            new StubWindowService());
        await viewModel.OpenPathAsync(SamplePath);

        await viewModel.RecognizePageTextCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsOcrRunning);
        Assert.Equal(services.Localization.T("L.OcrPageAlreadyHasText"), viewModel.StatusMessage);
        Assert.False(viewModel.HasOcrStatus);

        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public void OcrButton_RunsTheSelectedScope()
    {
        var services = new AppServices(_settingsDirectory, new StubOcrModelInstaller { IsInstalled = true });
        var window = new MainWindow(services, new StubWindowService(), null, restoreWindowPosition: true);
        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);

        var button = window.FindControl<Button>("OcrButton");
        Assert.NotNull(button);
        Assert.Same(viewModel.RecognizePrimaryTextCommand, button.Command);
        Assert.False(button.IsVisible);

        // The caret opens the scope rows and the high-accuracy switch, mirroring the pen's
        // palette. The rows select the scope; the main button runs the selected one.
        var menuButton = window.FindControl<Button>("OcrMenuButton");
        Assert.NotNull(menuButton);
        var flyout = Assert.IsType<Flyout>(menuButton.Flyout);
        var panel = Assert.IsType<StackPanel>(flyout.Content);
        var controls = AllControls(panel).ToList();

        var whole = Assert.Single(controls.OfType<Button>(), control => control.Name == "OcrWholeDocumentItem");
        var page = Assert.Single(controls.OfType<Button>(), control => control.Name == "OcrPageItem");
        Assert.NotNull(whole.Content);
        Assert.NotNull(page.Content);
        var accuracySwitch = Assert.Single(
            controls.OfType<ToggleSwitch>(),
            control => control.Name == "OcrAccuracySwitch");
        Assert.True(accuracySwitch.IsEnabled);
    }

    [AvaloniaFact]
    public async Task ContextMenu_HasOcrSubmenuWithBothScopes()
    {
        var services = new AppServices(_settingsDirectory, new StubOcrModelInstaller { IsInstalled = true });
        var window = new MainWindow(services, new StubWindowService(), null, restoreWindowPosition: true);
        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);
        await viewModel.OpenPathAsync(SamplePath);

        var pageList = window.FindControl<PdfPageList>("PagesList");
        Assert.NotNull(pageList);
        var contextMenu = pageList.ContextMenu;
        Assert.NotNull(contextMenu);
        var ocrMenu = contextMenu.Items
            .OfType<MenuItem>()
            .SingleOrDefault(item => item.Name == "OcrContextMenu");
        Assert.NotNull(ocrMenu);
        Assert.Equal(2, ocrMenu.Items.OfType<MenuItem>().Count());

        window.Close();
        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public async Task OcrFlyout_ResolvesScopeCommandsAndSelection()
    {
        var services = new AppServices(_settingsDirectory, new StubOcrModelInstaller { IsInstalled = true });
        var window = new MainWindow(services, new StubWindowService(), null, restoreWindowPosition: true);
        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);
        await viewModel.OpenPathAsync(SamplePath);
        window.Show();

        var menuButton = window.FindControl<Button>("OcrMenuButton");
        Assert.NotNull(menuButton);
        var flyout = Assert.IsType<Flyout>(menuButton.Flyout);
        flyout.ShowAt(menuButton);

        var panel = Assert.IsType<StackPanel>(flyout.Content);
        var controls = AllControls(panel).ToList();
        var whole = Assert.Single(controls.OfType<Button>(), control => control.Name == "OcrWholeDocumentItem");
        var page = Assert.Single(controls.OfType<Button>(), control => control.Name == "OcrPageItem");

        // Flyout content is outside the window visual tree; Opened assigns its DataContext
        // so these commands must resolve (otherwise the page row silently does nothing).
        Assert.NotNull(whole.Command);
        Assert.NotNull(page.Command);
        Assert.Contains("selected", whole.Classes);

        page.Command.Execute(null);

        Assert.True(viewModel.IsOcrScopePage);
        Assert.Equal("page", services.Settings.OcrScope);
        Assert.Contains("selected", page.Classes);
        Assert.DoesNotContain("selected", whole.Classes);

        flyout.Hide();
        window.Close();
        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public async Task OcrScope_IsLoadedFromSettings()
    {
        new SettingsService(_settingsDirectory).Save(new AppSettings { OcrScope = "page" });

        var services = new AppServices(_settingsDirectory, new StubOcrModelInstaller { IsInstalled = true });
        using var documents = new PdfDocumentService();
        var viewModel = new MainWindowViewModel(
            services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            new StubDialogService(),
            new StubWindowService());

        Assert.True(viewModel.IsOcrScopePage);
        Assert.False(viewModel.IsOcrScopeDocument);
        Assert.Equal(services.Localization.T("L.OcrPrimaryPage"), viewModel.OcrPrimaryLabel);

        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public async Task OcrScopeSelection_ControlsPrimaryButton()
    {
        var scannedPath = Path.Combine(_fixtureDirectory, "scanned-scope.pdf");
        CreateImageOnlyPdf(scannedPath, pageCount: 2);

        var services = new AppServices(_settingsDirectory);
        using var documents = new PdfDocumentService();
        var viewModel = new MainWindowViewModel(
            services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            new StubDialogService(),
            new StubWindowService());
        await viewModel.OpenPathAsync(scannedPath);

        Assert.True(viewModel.IsOcrScopeDocument);
        Assert.False(viewModel.IsOcrScopePage);

        viewModel.SelectOcrPageScopeCommand.Execute(null);

        Assert.True(viewModel.IsOcrScopePage);
        Assert.Equal("page", services.Settings.OcrScope);
        Assert.Equal("page", new SettingsService(_settingsDirectory).Load().OcrScope);
        Assert.Equal(services.Localization.T("L.OcrScopePageSelected"), viewModel.StatusMessage);

        await viewModel.RecognizePrimaryTextCommand.ExecuteAsync(null);

        Assert.Equal(services.Localization.T("L.OcrDone"), viewModel.StatusMessage);
        Assert.True(viewModel.Pages[0].HasTextLayer);
        Assert.False(viewModel.Pages[1].HasTextLayer);

        viewModel.SelectOcrDocumentScopeCommand.Execute(null);
        Assert.True(viewModel.IsOcrScopeDocument);

        await viewModel.RecognizePrimaryTextCommand.ExecuteAsync(null);

        Assert.Equal(services.Localization.T("L.OcrDocumentDone"), viewModel.StatusMessage);
        Assert.True(viewModel.Pages[1].HasTextLayer);

        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public async Task RecognizePageCommand_OnlyRecognizesTheCurrentPage()
    {
        var scannedPath = Path.Combine(_fixtureDirectory, "scanned-two-pages.pdf");
        CreateImageOnlyPdf(scannedPath, pageCount: 2);

        var services = new AppServices(_settingsDirectory);
        using var documents = new PdfDocumentService();
        var viewModel = new MainWindowViewModel(
            services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            new StubDialogService(),
            new StubWindowService());
        await viewModel.OpenPathAsync(scannedPath);

        await viewModel.RecognizePageTextCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsOcrRunning);
        Assert.Equal(services.Localization.T("L.OcrDone"), viewModel.StatusMessage);
        Assert.True(viewModel.Pages[0].HasTextLayer);
        Assert.False(viewModel.Pages[1].HasTextLayer);
        Assert.True(viewModel.Thumbnails[0].IsOcrDone);
        Assert.False(viewModel.Thumbnails[1].IsOcrDone);

        await viewModel.RecognizeDocumentTextCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsOcrRunning);
        Assert.Equal(services.Localization.T("L.OcrDocumentDone"), viewModel.StatusMessage);
        Assert.True(viewModel.Pages[1].HasTextLayer);
        Assert.True(viewModel.Thumbnails[1].IsOcrDone);

        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public async Task RecognizeScannedDocument_MakesItSearchable()
    {
        var scannedPath = Path.Combine(_fixtureDirectory, "scanned.pdf");
        CreateImageOnlyPdf(scannedPath);

        var services = new AppServices(_settingsDirectory);
        using var documents = new PdfDocumentService();
        var viewModel = new MainWindowViewModel(
            services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            new StubDialogService(),
            new StubWindowService());
        await viewModel.OpenPathAsync(scannedPath);

        // An image-only PDF has no text layer until OCR produces one.
        Assert.True(await viewModel.EnsureTextLayerAsync(1));
        Assert.False(viewModel.Pages[0].HasTextLayer);

        await viewModel.RecognizeDocumentTextCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsOcrRunning);
        Assert.Equal(services.Localization.T("L.OcrDocumentDone"), viewModel.StatusMessage);
        Assert.True(viewModel.Pages[0].HasTextLayer);
        Assert.True(viewModel.Thumbnails[0].IsOcrDone);
        Assert.False(viewModel.Thumbnails[0].IsOcrCurrent);
        Assert.True(viewModel.Pages[0].OcrFlashToken > 0);
        Assert.Equal(0, viewModel.OcrProgress);

        viewModel.SearchQuery = "PDF";
        await viewModel.SearchCommand.ExecuteAsync(null);
        Assert.True(viewModel.HasSearchResults);
        Assert.Contains(viewModel.SearchResults, result => result.PageNumber == 1);

        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public async Task ToggleOcrAccuracy_WithInstalledModel_SwitchesAndPersists()
    {
        var installer = new StubOcrModelInstaller { IsInstalled = true };
        var services = new AppServices(_settingsDirectory, installer);
        using var documents = new PdfDocumentService();
        var viewModel = new MainWindowViewModel(
            services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            new StubDialogService(),
            new StubWindowService());

        Assert.False(viewModel.IsOcrAccurate);
        Assert.Equal(OcrQuality.Fast, services.Ocr.Quality);

        await viewModel.ToggleOcrAccuracyCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsOcrAccurate);
        Assert.Equal(OcrQuality.Accurate, services.Ocr.Quality);
        Assert.Equal("accurate", services.Settings.OcrQuality);
        Assert.Equal("accurate", new SettingsService(_settingsDirectory).Load().OcrQuality);
        Assert.Equal(0, installer.InstallCount);

        await viewModel.ToggleOcrAccuracyCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsOcrAccurate);
        Assert.Equal(OcrQuality.Fast, services.Ocr.Quality);
        Assert.Equal("fast", services.Settings.OcrQuality);

        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public async Task ToggleOcrAccuracy_WithoutModel_DownloadsThenEnables()
    {
        var installer = new StubOcrModelInstaller();
        var services = new AppServices(_settingsDirectory, installer);
        using var documents = new PdfDocumentService();
        var viewModel = new MainWindowViewModel(
            services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            new StubDialogService(),
            new StubWindowService());

        await viewModel.ToggleOcrAccuracyCommand.ExecuteAsync(null);

        Assert.Equal(1, installer.InstallCount);
        Assert.True(installer.IsInstalled);
        Assert.True(viewModel.IsOcrAccurate);
        Assert.Equal(OcrQuality.Accurate, services.Ocr.Quality);
        Assert.False(viewModel.IsOcrModelDownloading);
        Assert.Equal(services.Localization.T("L.OcrModelDownloadReady"), viewModel.StatusMessage);

        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public async Task ToggleOcrAccuracy_DownloadFailure_StaysOnFastModel()
    {
        var installer = new StubOcrModelInstaller { Fail = true };
        var services = new AppServices(_settingsDirectory, installer);
        using var documents = new PdfDocumentService();
        var viewModel = new MainWindowViewModel(
            services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            new StubDialogService(),
            new StubWindowService());

        await viewModel.ToggleOcrAccuracyCommand.ExecuteAsync(null);

        Assert.Equal(1, installer.InstallCount);
        Assert.False(viewModel.IsOcrAccurate);
        Assert.Equal(OcrQuality.Fast, services.Ocr.Quality);
        Assert.Equal("fast", services.Settings.OcrQuality);
        Assert.False(viewModel.IsOcrModelDownloading);
        Assert.Equal(services.Localization.T("L.OcrModelDownloadFailed"), viewModel.StatusMessage);

        viewModel.Dispose();
        services.Dispose();
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        yield return root;
        if (root is Panel panel)
        {
            foreach (var child in panel.Children.OfType<Control>())
            {
                foreach (var descendant in AllControls(child))
                {
                    yield return descendant;
                }
            }
        }
        else if (root is ContentControl { Content: Control content })
        {
            foreach (var descendant in AllControls(content))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>Builds a PDF whose pages are rendered images, like a scan.</summary>
    private static void CreateImageOnlyPdf(string path, int pageCount = 1)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");
        using var documents = new PdfDocumentService();
        documents.OpenAsync(source).GetAwaiter().GetResult();

        using var stream = File.Create(path);
        using var pdf = SKDocument.CreatePdf(stream);
        for (var pageNumber = 1; pageNumber <= pageCount; pageNumber++)
        {
            using var page = documents.RenderPageAsync(source, pageNumber, 1654).GetAwaiter().GetResult();
            var canvas = pdf.BeginPage(595, 842);
            canvas.DrawBitmap(
                page,
                new SKRect(0, 0, page.Width, page.Height),
                new SKRect(0, 0, 595, 842),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
                null);
            pdf.EndPage();
        }

        pdf.Close();
    }

    private static PdfTextPage CreatePage(int pageNumber) => new()
    {
        PageNumber = pageNumber,
        Words =
        [
            new PdfTextWord
            {
                Index = 0,
                Text = "ocr",
                Bounds = new PdfSearchRect(0.1, 0.1, 0.2, 0.1)
            }
        ]
    };

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    private sealed class StubOcrModelInstaller : IOcrModelInstaller
    {
        public string ModelDirectory { get; } =
            Path.Combine(Path.GetTempPath(), "airpdf-stub-ocr-models");

        public bool IsInstalled { get; set; }

        public bool Fail { get; set; }

        public int InstallCount { get; private set; }

        public Task InstallAsync(
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default)
        {
            InstallCount++;
            if (Fail)
            {
                throw new OcrModelDownloadException("small_det.onnx", new IOException("offline"));
            }

            progress?.Report(0.5);
            IsInstalled = true;
            progress?.Report(1);
            return Task.CompletedTask;
        }
    }

    private sealed class StubDialogService : IUserDialogService
    {
        public Task<string?> PickPdfAsync() => Task.FromResult<string?>(null);

        public Task<string?> PromptPasswordAsync(string fileName, bool isRetry) =>
            Task.FromResult<string?>(null);

        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;

        public Task<string?> PickSavePathAsync(string suggestedName) => Task.FromResult<string?>(null);

        public Task<string?> PromptTextAsync(
            string title,
            string heading,
            string fieldLabel,
            string initialValue) => Task.FromResult<string?>(null);

        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(string fileName) =>
            Task.FromResult(UnsavedChangesChoice.Cancel);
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
