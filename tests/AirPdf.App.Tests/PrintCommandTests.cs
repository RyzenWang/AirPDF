using AirPdf.App.Services;
using AirPdf.App.ViewModels;
using AirPdf.Core.Printing;
using AirPdf.Core.Services;
using Avalonia.Headless.XUnit;
using Xunit;

namespace AirPdf.App.Tests;

/// <summary>
/// The Print command's wiring: what it does with the snapshot, what the reader sees when the
/// dialog is cancelled, when the job fails, and when they cancel it.
/// </summary>
/// <remarks>
/// The print service is faked here on purpose. The real one opens a modal Win32 dialog and
/// spools to a printer, which a headless test cannot drive; the GDI and PDFium halves are
/// covered by the Windows integration tests in AirPdf.Core.Tests. What this file protects is
/// the contract between the view model and that service: a snapshot is written first, the
/// snapshot is deleted afterwards, and the status bar tells the truth.
/// </remarks>
public sealed class PrintCommandTests : IDisposable
{
    private static readonly string SampleAsset =
        Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");

    private readonly string _settingsDirectory =
        Path.Combine(Path.GetTempPath(), $"airpdf-print-tests-{Guid.NewGuid():N}");

    private readonly string _documentPath;
    private readonly AppServices _services;
    private readonly FakePrintService _print = new();
    private readonly RecordingDialogs _dialogs = new();
    private readonly MainWindowViewModel _viewModel;

    public PrintCommandTests()
    {
        Directory.CreateDirectory(_settingsDirectory);

        // A private copy: printing saves a snapshot through the resident document, and a test
        // that mutates the shared asset would leak into the next one.
        _documentPath = Path.Combine(_settingsDirectory, "sample.pdf");
        File.Copy(SampleAsset, _documentPath);

        _services = new AppServices(_settingsDirectory);
        var documents = new PdfDocumentService();

        _viewModel = new MainWindowViewModel(
            _services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            _dialogs,
            new StubWindowService(),
            print: _print);
    }

    public void Dispose()
    {
        _viewModel.Dispose();
        _services.Dispose();

        try
        {
            Directory.Delete(_settingsDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [AvaloniaFact]
    public void PrintCommandIsDisabledUntilADocumentIsOpen()
    {
        Assert.False(_viewModel.IsDocumentOpen);
        Assert.False(_viewModel.PrintCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task PrintCommandIsUnavailableWithoutAPrintService()
    {
        await _viewModel.OpenPathAsync(_documentPath);

        // The same view model, but this platform has no printer implementation.
        using var unsupported = CreateViewModel(new FakePrintService { IsSupported = false });
        await unsupported.OpenPathAsync(_documentPath);

        Assert.False(unsupported.IsPrintAvailable);
        Assert.False(unsupported.PrintCommand.CanExecute(null));
        Assert.True(_viewModel.IsPrintAvailable);
    }

    [AvaloniaFact]
    public async Task PrintCommandSnapshotsTheDocumentAndDeletesItAfterwards()
    {
        await _viewModel.OpenPathAsync(_documentPath);

        _print.OnPrint = (request, _) =>
            Task.FromResult<PrintOutcome?>(new PrintOutcome("Test queue", 2, request.PageCount));

        await _viewModel.PrintCommand.ExecuteAsync(null);

        Assert.Equal(1, _print.Calls);
        Assert.NotNull(_print.Request);
        Assert.Equal("sample.pdf", _print.Request!.DocumentName);
        Assert.Equal(8, _print.Request.PageCount);

        // The job was handed a real PDF, not an empty file, and it no longer exists.
        Assert.True(_print.SnapshotBytes > 4096, $"The snapshot was only {_print.SnapshotBytes} bytes.");
        Assert.Equal("%PDF-", _print.SnapshotHeader);
        Assert.False(File.Exists(_print.Request.SnapshotPath));

        Assert.False(_viewModel.IsPrinting);
        Assert.Equal(string.Empty, _viewModel.PrintStatusText);
        Assert.Equal(_services.Localization.Format("L.PrintedMany", 2), _viewModel.StatusMessage);
        Assert.Empty(_dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task PrintCommandStaysQuietWhenTheDialogIsCancelled()
    {
        await _viewModel.OpenPathAsync(_documentPath);

        _print.OnPrint = (_, _) => Task.FromResult<PrintOutcome?>(null);

        await _viewModel.PrintCommand.ExecuteAsync(null);

        Assert.Equal(1, _print.Calls);
        Assert.False(_viewModel.IsPrinting);
        Assert.Equal(string.Empty, _viewModel.StatusMessage);
        Assert.Empty(_dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task PrintCommandReportsAFailureInTheErrorDialog()
    {
        await _viewModel.OpenPathAsync(_documentPath);

        _print.OnPrint = (_, _) => throw new PrintException("CreateDC", 1801);

        await _viewModel.PrintCommand.ExecuteAsync(null);

        Assert.Single(_dialogs.Errors);
        Assert.Equal(_services.Localization.T("L.PrintFailed"), _dialogs.Errors[0].Title);
        Assert.False(_viewModel.IsPrinting);

        // The snapshot is temporary even when the job fails.
        Assert.False(File.Exists(_print.Request!.SnapshotPath));
    }

    [AvaloniaFact]
    public async Task CancelPrintAbortsTheJobAndSaysSo()
    {
        await _viewModel.OpenPathAsync(_documentPath);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _print.OnPrint = async (_, cancellationToken) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return null;
        };

        var running = _viewModel.PrintCommand.ExecuteAsync(null);
        await entered.Task;

        Assert.True(_viewModel.IsPrinting);
        Assert.False(_viewModel.PrintCommand.CanExecute(null));

        _viewModel.CancelPrintCommand.Execute(null);
        await Record.ExceptionAsync(() => running);

        Assert.False(_viewModel.IsPrinting);
        Assert.Equal(_services.Localization.T("L.PrintCancelled"), _viewModel.StatusMessage);
        Assert.Empty(_dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task DisposingTheTabAbortsARunningJob()
    {
        await _viewModel.OpenPathAsync(_documentPath);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observedCancellation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _print.OnPrint = async (_, cancellationToken) =>
        {
            entered.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                observedCancellation.TrySetResult();
                throw;
            }

            return null;
        };

        var running = _viewModel.PrintCommand.ExecuteAsync(null);
        await entered.Task;

        // Closing the tab must not leave pages spooling in the background: the job holds its
        // own snapshot, so nothing else in the window would ever stop it.
        _viewModel.Dispose();

        await observedCancellation.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Record.ExceptionAsync(() => running);
    }

    private MainWindowViewModel CreateViewModel(IPrintService print)
    {
        var documents = new PdfDocumentService();
        return new MainWindowViewModel(
            _services,
            documents,
            new PdfSearchService(documents),
            new PdfTextService(documents),
            _dialogs,
            new StubWindowService(),
            print: print);
    }

    private sealed class FakePrintService : IPrintService
    {
        public bool IsSupported { get; set; } = true;

        public int Calls { get; private set; }

        public PrintJobRequest? Request { get; private set; }

        public long SnapshotBytes { get; private set; }

        public string? SnapshotHeader { get; private set; }

        public Func<PrintJobRequest, CancellationToken, Task<PrintOutcome?>>? OnPrint { get; set; }

        public Task<PrintOutcome?> PrintAsync(
            PrintJobRequest request,
            IProgress<PrintProgress>? progress,
            CancellationToken cancellationToken)
        {
            Calls++;
            Request = request;

            if (File.Exists(request.SnapshotPath))
            {
                SnapshotBytes = new FileInfo(request.SnapshotPath).Length;

                using var stream = File.OpenRead(request.SnapshotPath);
                var header = new byte[5];
                var read = stream.Read(header, 0, header.Length);
                SnapshotHeader = System.Text.Encoding.ASCII.GetString(header, 0, read);
            }

            return OnPrint?.Invoke(request, cancellationToken) ??
                   Task.FromResult<PrintOutcome?>(new PrintOutcome("Test queue", 1, request.PageCount));
        }
    }

    private sealed class RecordingDialogs : IUserDialogService
    {
        public List<(string Title, string Message)> Errors { get; } = [];

        public Task<string?> PickPdfAsync() => Task.FromResult<string?>(null);

        public Task<string?> PromptPasswordAsync(string fileName, bool isRetry) =>
            Task.FromResult<string?>(null);

        public Task ShowErrorAsync(string title, string message)
        {
            Errors.Add((title, message));
            return Task.CompletedTask;
        }

        public Task<string?> PickSavePathAsync(string suggestedName) => Task.FromResult<string?>(null);

        public Task<string?> PromptTextAsync(
            string title,
            string heading,
            string fieldLabel,
            string initialValue) =>
            Task.FromResult<string?>(null);

        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(string fileName) =>
            Task.FromResult(UnsavedChangesChoice.Discard);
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
