using AirPdf.Core.Printing;
using AirPdf.Core.Printing.Cups;
using Xunit;
using Xunit.Abstractions;

namespace AirPdf.Core.Tests.Printing;

/// <summary>
/// Submits the sample to a real CUPS queue. Opt-in: it needs Linux, CUPS and a queue that is
/// safe to print to, so the test only runs when AIRPDF_CUPS_TEST_PRINTER names one.
/// </summary>
/// <remarks>
/// On the CUPS-PDF test queue of the Ubuntu 22.04 spike host: the job lands in ~/PDF as a PDF
/// whose pages are the requested range. The other lp options are not asserted: CUPS-PDF ignored
/// orientation and colour, which is exactly why they are treated as best-effort requests.
/// </remarks>
public sealed class CupsIntegrationTests
{
    private readonly ITestOutputHelper _output;

    public CupsIntegrationTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void Submit_SendsTheSampleToTheConfiguredCupsQueue()
    {
        var queue = Environment.GetEnvironmentVariable("AIRPDF_CUPS_TEST_PRINTER");
        if (string.IsNullOrWhiteSpace(queue))
        {
            _output.WriteLine("Skipped: set AIRPDF_CUPS_TEST_PRINTER to a throwaway CUPS queue to run.");
            return;
        }

        if (!OperatingSystem.IsLinux())
        {
            _output.WriteLine("Skipped: the CUPS integration test needs Linux.");
            return;
        }

        var sample = Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");
        var client = new CupsPrintClient(new SystemPrintProcessRunner());

        Assert.True(client.IsAvailable, "lp and lpstat must be on PATH.");

        var printers = client.GetPrinters();
        Assert.Contains(printers, printer => printer.Name == queue);

        var jobId = client.Submit(
            queue,
            PrintPageRange.Parse("2-3", 8),
            new PrinterPreferences(Copies: 1, Landscape: false, Color: true),
            "AirPDF CUPS test",
            sample);

        Assert.False(string.IsNullOrWhiteSpace(jobId));
        Assert.StartsWith(queue, jobId);
        _output.WriteLine($"submitted {jobId}");
    }
}
