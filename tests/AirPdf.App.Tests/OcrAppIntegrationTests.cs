using AirPdf.App.Services;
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
    public void OcrButton_StartsWholeDocumentRecognition()
    {
        var services = new AppServices(_settingsDirectory);
        var window = new MainWindow(services, new StubWindowService(), null, restoreWindowPosition: true);
        var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);

        var button = window.FindControl<Button>("OcrButton");
        Assert.NotNull(button);
        Assert.Same(viewModel.RecognizeDocumentTextCommand, button.Command);
        Assert.False(button.IsVisible);

        // The caret next to the OCR button mirrors the pen's caret menu.
        var menuButton = window.FindControl<Button>("OcrMenuButton");
        Assert.NotNull(menuButton);
        var flyout = Assert.IsType<MenuFlyout>(menuButton.Flyout);
        Assert.Equal(3, flyout.Items.OfType<MenuItem>().Count());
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
    public void ToggleOcrAccuracy_UpdatesServiceAndPersistsSetting()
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

        Assert.False(viewModel.IsOcrAccurate);
        Assert.Equal(OcrQuality.Fast, services.Ocr.Quality);

        viewModel.ToggleOcrAccuracyCommand.Execute(null);

        Assert.True(viewModel.IsOcrAccurate);
        Assert.Equal(OcrQuality.Accurate, services.Ocr.Quality);
        Assert.Equal("accurate", services.Settings.OcrQuality);
        Assert.Equal("accurate", new SettingsService(_settingsDirectory).Load().OcrQuality);

        viewModel.ToggleOcrAccuracyCommand.Execute(null);

        Assert.False(viewModel.IsOcrAccurate);
        Assert.Equal(OcrQuality.Fast, services.Ocr.Quality);
        Assert.Equal("fast", services.Settings.OcrQuality);

        viewModel.Dispose();
        services.Dispose();
    }

    [AvaloniaFact]
    public async Task HighAccuracyMode_RecognizesScannedPage()
    {
        var scannedPath = Path.Combine(_fixtureDirectory, "scanned-accurate.pdf");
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
        viewModel.ToggleOcrAccuracyCommand.Execute(null);

        await viewModel.RecognizePageTextCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsOcrRunning);
        Assert.Equal(services.Localization.T("L.OcrDone"), viewModel.StatusMessage);
        Assert.True(viewModel.Pages[0].HasTextLayer);

        viewModel.SearchQuery = "PDF";
        await viewModel.SearchCommand.ExecuteAsync(null);
        Assert.True(viewModel.HasSearchResults);

        viewModel.Dispose();
        services.Dispose();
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
