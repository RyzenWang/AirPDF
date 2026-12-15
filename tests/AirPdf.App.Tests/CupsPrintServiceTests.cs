using AirPdf.App.Services;
using AirPdf.Core.Printing;
using AirPdf.Core.Printing.Cups;
using Xunit;

namespace AirPdf.App.Tests;

/// <summary>
/// The CUPS print service's job loop, through a fake process runner: one submission per copy,
/// page-range option, cancellation cancelling what was already queued, and error reporting.
/// </summary>
/// <remarks>
/// The process runner is faked so this runs on any OS; the real <c>lp</c> was exercised on
/// Ubuntu 22.04 / CUPS 2.4.1 during the Linux spike. The real CUPS integration is guarded by
/// AIRPDF_CUPS_TEST_PRINTER in AirPdf.Core.Tests.
/// </remarks>
public sealed class CupsPrintServiceTests : IDisposable
{
    private readonly LocalizationService _localization = new();

    public void Dispose() => _localization.Dispose();

    [Fact]
    public void Submit_SubmitsOncePerCopyAndReportsPagesQueued()
    {
        var runner = new RecordingRunner();
        var service = new CupsPrintService(() => null, _localization, new CupsPrintClient(runner));
        var selection = new PrintDialogSelection(
            "AirPDFTest",
            PrintPageRange.Parse("2-3", 8),
            new PrinterPreferences(Copies: 2, Landscape: false, Color: true));
        var request = new PrintJobRequest("/tmp/snapshot.pdf", "sample.pdf", 8);
        var progress = new List<PrintProgress>();

        var outcome = service.Submit(selection, request, new SyncProgress(progress.Add), CancellationToken.None);

        Assert.Equal(2, runner.PrintCalls.Count);
        Assert.All(runner.PrintCalls, arguments =>
        {
            Assert.Equal("AirPDFTest", arguments[1]);
            Assert.Contains("page-ranges=2-3", arguments);
            Assert.DoesNotContain("-n", arguments);
        });

        Assert.Equal(4, outcome.PagesPrinted);
        Assert.Equal(8, outcome.DocumentPageCount);
        Assert.Equal("AirPDFTest", outcome.PrinterName);

        Assert.Equal(
            [(3, 2, 4), (3, 4, 4)],
            progress.Select(value => (value.PageNumber, value.PagesPrinted, value.PagesTotal)));
    }

    [Fact]
    public void Submit_CancellingAfterTheFirstCopyCancelsTheJobAlreadySent()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = new RecordingRunner { AfterLp = cancellation.Cancel };
        var service = new CupsPrintService(() => null, _localization, new CupsPrintClient(runner));
        var selection = new PrintDialogSelection(
            "AirPDFTest",
            PrintPageRange.Parse("2-3", 8),
            new PrinterPreferences(Copies: 3, Landscape: false, Color: true));

        Assert.ThrowsAny<OperationCanceledException>(() => service.Submit(
            selection,
            new PrintJobRequest("/tmp/snapshot.pdf", "sample.pdf", 8),
            null,
            cancellation.Token));

        // The second copy was never submitted; the first one was cancelled so it does not print.
        Assert.Single(runner.PrintCalls);
        Assert.Equal(["AirPDFTest-1"], runner.CancelCalls);
    }

    [Fact]
    public void Submit_SurfacesLpsMessageWhenTheQueueRejectsTheJob()
    {
        var runner = new RecordingRunner { RejectLp = true };
        var service = new CupsPrintService(() => null, _localization, new CupsPrintClient(runner));
        var selection = new PrintDialogSelection(
            "NoSuchQueue",
            PrintPageRange.All(8),
            new PrinterPreferences(1, Landscape: false, Color: true));

        var exception = Assert.Throws<PrintException>(() => service.Submit(
            selection,
            new PrintJobRequest("/tmp/snapshot.pdf", "sample.pdf", 8),
            null,
            CancellationToken.None));

        Assert.Equal("lp", exception.Operation);
        Assert.Equal("lp: Error - The printer or class does not exist.", exception.Message);
        Assert.Empty(runner.CancelCalls);
    }

    [Fact]
    public void Host_ListsTheCupsQueuesAndHasNoSystemDialog()
    {
        var runner = new RecordingRunner();
        var service = new CupsPrintService(() => null, _localization, new CupsPrintClient(runner));

        Assert.False(service.SupportsSystemPrintDialog);

        var printers = service.GetPrinters();

        Assert.Equal(["AirPDFTest", "PDF"], printers.Select(printer => printer.Name));
        Assert.False(printers[0].IsDefault);
        Assert.True(printers[1].IsDefault);

        Assert.Equal(
            new PrinterPreferences(1, Landscape: false, Color: true),
            service.GetDefaults(printers[0]));
    }

    private sealed class SyncProgress(Action<PrintProgress> report) : IProgress<PrintProgress>
    {
        public void Report(PrintProgress value) => report(value);
    }

    private sealed class RecordingRunner : IPrintProcessRunner
    {
        public List<List<string>> PrintCalls { get; } = [];

        public List<string> CancelCalls { get; } = [];

        public Action? AfterLp { get; set; }

        public bool RejectLp { get; set; }

        public bool Exists(string fileName) => true;

        public PrintProcessResult Run(
            string fileName,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken = default)
        {
            switch (fileName)
            {
                case "lp":
                    if (RejectLp)
                    {
                        return new PrintProcessResult(
                            1,
                            "",
                            "lp: Error - The printer or class does not exist.\n");
                    }

                    PrintCalls.Add(arguments.ToList());
                    AfterLp?.Invoke();
                    return new PrintProcessResult(
                        0,
                        $"request id is AirPDFTest-{PrintCalls.Count} (1 file(s))\n",
                        "");

                case "cancel":
                    CancelCalls.Add(arguments[0]);
                    return new PrintProcessResult(0, "", "");

                case "lpstat":
                    return arguments.Contains("-e")
                        ? new PrintProcessResult(0, "AirPDFTest\nPDF\n", "")
                        : new PrintProcessResult(0, "system default destination: PDF\n", "");

                default:
                    return new PrintProcessResult(1, "", "unexpected command");
            }
        }
    }
}
