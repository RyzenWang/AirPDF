using AirPdf.Core.Printing;
using AirPdf.Core.Services;
using SkiaSharp;
using System.Runtime.Versioning;
using Xunit;
using Xunit.Abstractions;

namespace AirPdf.Core.Tests.Printing;

/// <summary>
/// Prints through the real Windows spooler and checks the file the driver produced.
/// </summary>
/// <remarks>
/// This is the M0 check from docs/PRINTING.md: it proves that the shipped PDFium build can
/// render a page into a printer device context, that the EMF path survives the spooler, and
/// that the result is the requested pages at the requested paper size rather than a blank
/// sheet. Everything else about printing (the dialog, the UI, macOS and Linux) is either unit
/// tested or verified by hand.
///
/// It prints to "Microsoft Print to PDF" rather than a real printer, so it runs unattended.
/// The queue name can be overridden with AIRPDF_PRINT_TEST_PRINTER. When no such queue exists
/// the test reports why and returns instead of failing: a developer machine without the PDF
/// writer is not a regression. On CI a missing queue is an infrastructure surprise, so it
/// fails there.
/// </remarks>
[Collection(PdfiumCollection.Name)]
[Trait("Category", "Printing")]
public sealed class WindowsPrintIntegrationTests
{
    private const string DefaultQueue = "Microsoft Print to PDF";

    private readonly ITestOutputHelper _output;

    public WindowsPrintIntegrationTests(ITestOutputHelper output) => _output = output;

    private static string SamplePath => Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Print_SendsTheRequestedPagesThroughTheSpooler()
    {
        if (!OperatingSystem.IsWindows())
        {
            _output.WriteLine("Skipped: Windows printing needs Windows.");
            return;
        }

        if (!TryResolveQueue(out var queue))
        {
            return;
        }

        var outputPath = NewOutputPath();

        try
        {
            var request = new PrintRequest(
                SamplePath,
                WindowsPrintTicket.ForPrinter(queue, outputPath),
                PrintPageRange.Parse("2-3", 8));

            var outcome = await PdfPrintService.PrintAsync(request);

            Assert.Equal(2, outcome.PagesPrinted);
            Assert.Equal(8, outcome.DocumentPageCount);

            Assert.True(
                WaitForFile(outputPath, TimeSpan.FromSeconds(20)),
                "The spooler accepted the job but never wrote the output file.");

            var bytes = new FileInfo(outputPath).Length;
            Assert.True(bytes > 4096, $"The printed PDF is only {bytes} bytes, which is a blank sheet.");

            using var service = new PdfDocumentService();
            var printed = await service.OpenAsync(outputPath);

            Assert.Equal(2, printed.PageCount);

            // The paper is the driver's default, which follows the machine's locale (A4 here,
            // Letter on a US runner), so assert a real portrait sheet rather than one size.
            Assert.All(printed.Pages, page =>
            {
                Assert.InRange(page.Width, 500, 700);
                Assert.InRange(page.Height, 700, 900);
                Assert.InRange(page.Width / page.Height, 0.65, 0.82);
            });

            Assert.Equal(printed.Pages[0].Width, printed.Pages[1].Width, 2);
            Assert.Equal(printed.Pages[0].Height, printed.Pages[1].Height, 2);

            var ink = await InkRatioAsync(service, outputPath);
            Assert.InRange(ink, 0.002, 0.9);

            // The range started at page 2, so the first printed sheet must look like page 2 of
            // the source and not like page 1 (the dark cover). This is what catches an
            // off-by-one in the page mapping, which no page count assertion would notice.
            //
            // Only meaningful when the driver's paper matches the page, which is the case for
            // the PDF writer on an A4 machine. On a Letter machine the fitted page sits inside
            // a different sheet, so the two renders no longer line up and the comparison would
            // measure the layout difference rather than the page identity.
            var printedAspect = printed.Pages[0].Width / printed.Pages[0].Height;
            var source = await service.OpenAsync(SamplePath);
            var sourceAspect = source.Pages[1].Width / source.Pages[1].Height;

            if (Math.Abs(printedAspect - sourceAspect) <= 0.02)
            {
                var difference = await MeanDifferenceAsync(service, SamplePath, 2, outputPath, 1);
                Assert.True(
                    difference < 12,
                    $"The first printed page differs from source page 2 by {difference:0.0}/255, " +
                    "so the page range was not applied to the right pages.");
            }
            else
            {
                _output.WriteLine(
                    $"Page-identity comparison skipped: the printed sheet is {printedAspect:0.###} " +
                    $"but the source page is {sourceAspect:0.###}.");
            }
        }
        finally
        {
            TryDelete(outputPath);
        }
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Describe_ReportsTheQueueResolution()
    {
        if (!OperatingSystem.IsWindows())
        {
            _output.WriteLine("Skipped: Windows printing needs Windows.");
            return;
        }

        if (!TryResolveQueue(out var queue))
        {
            return;
        }

        var capabilities = PdfPrintService.Describe(queue);

        Assert.True(capabilities.DpiX >= 72, $"Unexpected resolution {capabilities.DpiX} dpi.");
        Assert.True(capabilities.PrintableWidthPoints > 100);
        Assert.True(capabilities.PrintableHeightPoints > 100);

        _output.WriteLine(capabilities.ToString());
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void DefaultPreferences_ComeFromThePrintersDevMode()
    {
        if (!OperatingSystem.IsWindows())
        {
            _output.WriteLine("Skipped: Windows printing needs Windows.");
            return;
        }

        if (!TryResolveQueue(out var queue))
        {
            return;
        }

        var devMode = WindowsPrinterOptions.GetDefaultDevMode(queue);

        Assert.NotNull(devMode);
        Assert.True(devMode!.Length >= 220, $"The DEVMODE block is only {devMode.Length} bytes.");

        var preferences = WindowsPrinterOptions.ReadPreferences(devMode);
        Assert.InRange(preferences.Copies, 1, 999);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void CreateTicket_WritesOrientationCopiesAndColourThroughTheDriver()
    {
        if (!OperatingSystem.IsWindows())
        {
            _output.WriteLine("Skipped: Windows printing needs Windows.");
            return;
        }

        if (!TryResolveQueue(out var queue))
        {
            return;
        }

        var baseDevMode = WindowsPrinterOptions.GetDefaultDevMode(queue);
        Assert.NotNull(baseDevMode);

        var ticket = WindowsPrinterOptions.CreateTicket(
            queue,
            baseDevMode,
            new PrinterPreferences(2, Landscape: true, Color: false));

        Assert.Equal(queue, ticket.Device);
        Assert.NotNull(ticket.DevMode);
        Assert.Equal(baseDevMode!.Length, ticket.DevMode!.Length);

        var merged = WindowsPrinterOptions.ReadPreferences(ticket.DevMode);
        Assert.Equal(2, merged.Copies);
        Assert.True(merged.Landscape);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Print_CancelledBeforeTheFirstPage_LeavesNoOutput()
    {
        if (!OperatingSystem.IsWindows())
        {
            _output.WriteLine("Skipped: Windows printing needs Windows.");
            return;
        }

        if (!TryResolveQueue(out var queue))
        {
            return;
        }

        var outputPath = NewOutputPath();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                PdfPrintService.PrintAsync(
                    new PrintRequest(
                        SamplePath,
                        WindowsPrintTicket.ForPrinter(queue, outputPath),
                        PrintPageRange.All(8)),
                    cancellationToken: cancellation.Token));

            Assert.False(
                File.Exists(outputPath),
                "A cancelled job must not leave a spooled file behind.");
        }
        finally
        {
            TryDelete(outputPath);
        }
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Print_AnUnknownQueueFailsWithTheSpoolerError()
    {
        if (!OperatingSystem.IsWindows())
        {
            _output.WriteLine("Skipped: Windows printing needs Windows.");
            return;
        }

        var error = await Assert.ThrowsAsync<PrintException>(() =>
            PdfPrintService.PrintAsync(
                new PrintRequest(
                    SamplePath,
                    WindowsPrintTicket.ForPrinter("AirPDF no such queue"),
                    PrintPageRange.Single(1))));

        // ERROR_INVALID_PRINTER_NAME.
        Assert.Equal(1801, error.Win32Error);
        Assert.Equal("CreateDC", error.Operation);
    }

    /// <summary>
    /// Fraction of clearly-inked pixels on the first printed page. The sample's pages are
    /// cream rather than white, so the threshold is a dark-pixel test, not "not pure white".
    /// </summary>
    private static async Task<double> InkRatioAsync(PdfDocumentService service, string path)
    {
        using var bitmap = await service.RenderPageAsync(path, 1, 800);
        var pixels = bitmap.Pixels;

        var inked = 0;
        foreach (var pixel in pixels)
        {
            var luma = (pixel.Red + pixel.Green + pixel.Blue) / 3;
            if (luma < 200)
            {
                inked++;
            }
        }

        return pixels.Length == 0 ? 0 : inked / (double)pixels.Length;
    }

    /// <summary>
    /// Mean per-pixel difference between two pages, both rendered at the same width. Used to
    /// prove that the printed sheet is the page that was asked for.
    /// </summary>
    private static async Task<double> MeanDifferenceAsync(
        PdfDocumentService service,
        string firstPath,
        int firstPage,
        string secondPath,
        int secondPage)
    {
        using var first = await service.RenderPageAsync(firstPath, firstPage, 400);
        using var second = await service.RenderPageAsync(secondPath, secondPage, 400);

        var firstPixels = first.Pixels;
        var secondPixels = second.Pixels;

        var width = Math.Min(first.Width, second.Width);
        var height = Math.Min(first.Height, second.Height);

        double total = 0;
        var samples = 0;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var a = firstPixels[(y * first.Width) + x];
                var b = secondPixels[(y * second.Width) + x];

                total += (Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue)) / 3.0;
                samples++;
            }
        }

        return samples == 0 ? 255 : total / samples;
    }

    /// <summary>
    /// Finds the PDF writer queue by exact name. Deliberately not
    /// <see cref="WindowsPrinterCatalog.TryResolve"/>, which falls back to the default printer:
    /// a test must never print on somebody's real printer because a queue name was missing.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private bool TryResolveQueue(out string queue)
    {
        queue = string.Empty;

        var requested = Environment.GetEnvironmentVariable("AIRPDF_PRINT_TEST_PRINTER");
        if (string.IsNullOrWhiteSpace(requested))
        {
            requested = DefaultQueue;
        }

        var match = WindowsPrinterCatalog.GetPrinters()
            .FirstOrDefault(printer => string.Equals(printer.Name, requested, StringComparison.OrdinalIgnoreCase));

        if (match is not null)
        {
            queue = match.Name;
            return true;
        }

        var available = string.Join(", ", WindowsPrinterCatalog.GetPrinters().Select(printer => printer.Name));
        var message =
            $"No print queue named \"{requested}\". Available queues: {available}. " +
            "Set AIRPDF_PRINT_TEST_PRINTER to run against another queue.";

        // A developer machine may legitimately have no PDF writer; a Windows CI image without
        // one means the printing test silently stopped covering anything.
        Assert.False(IsCi, message);
        _output.WriteLine($"Skipped: {message}");
        return false;
    }

    private static bool IsCi =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")) ||
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"));

    private static string NewOutputPath() =>
        Path.Combine(Path.GetTempPath(), $"airpdf-print-test-{Guid.NewGuid():N}.pdf");

    private static bool WaitForFile(string path, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(path) && new FileInfo(path).Length > 0)
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return File.Exists(path);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // The spooler still holds the file; a stray temp file must not fail the test.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
