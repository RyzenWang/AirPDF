using AirPdf.Core.Printing;
using AirPdf.Core.Printing.Cups;
using Xunit;

namespace AirPdf.Core.Tests.Printing;

public sealed class CupsCommandLineTests
{
    [Fact]
    public void ParseDestinations_ReadsOneNamePerLine()
    {
        var names = CupsCommandLine.ParseDestinations("AirPDFTest\nPDF\n\n");

        Assert.Equal(["AirPDFTest", "PDF"], names);
    }

    [Fact]
    public void ParseDestinations_EmptyOutputIsNoPrinters()
    {
        Assert.Empty(CupsCommandLine.ParseDestinations(string.Empty));
        Assert.Empty(CupsCommandLine.ParseDestinations("\n  \n"));
    }

    [Fact]
    public void ParseDefaultDestination_ReadsTheCLocaleWording()
    {
        Assert.Equal(
            "AirPDFTest",
            CupsCommandLine.ParseDefaultDestination("system default destination: AirPDFTest\n"));
    }

    [Fact]
    public void ParseDefaultDestination_NoneIsNull()
    {
        Assert.Null(CupsCommandLine.ParseDefaultDestination("no system default destination\n"));
        Assert.Null(CupsCommandLine.ParseDefaultDestination("lpstat: No destinations added.\n"));
    }

    [Fact]
    public void ParseRequestId_ReadsTheIdFromLpOutput()
    {
        // Captured from Ubuntu 22.04 / CUPS 2.4.1 with LC_ALL=C.
        Assert.Equal(
            "AirPDFTest-11",
            CupsCommandLine.ParseRequestId("request id is AirPDFTest-11 (1 file(s))\n"));
    }

    [Fact]
    public void ParseRequestId_IsNullWhenLpFailed()
    {
        Assert.Null(CupsCommandLine.ParseRequestId("lp: Error - The printer or class does not exist.\n"));
    }

    [Fact]
    public void BuildPrintArguments_CarriesTheDialogsChoices()
    {
        var pages = PrintPageRange.Parse("2-3", 8);

        var arguments = CupsCommandLine.BuildPrintArguments(
            "AirPDFTest",
            pages,
            new PrinterPreferences(Copies: 2, Landscape: true, Color: false),
            "sample.pdf",
            "/tmp/a file.pdf");

        Assert.Equal(
            [
                "-d", "AirPDFTest",
                "-o", "orientation-requested=4",
                "-o", "print-color-mode=monochrome",
                "-o", "page-ranges=2-3",
                "-t", "sample.pdf",
                "--", "/tmp/a file.pdf"
            ],
            arguments);

        // Copies are submitted as separate jobs by the service: `lp -n` was ignored by the
        // CUPS-PDF queue on the test machine. Passing it would also double the copies on a
        // driver that does honour it.
        Assert.DoesNotContain("-n", arguments);
    }

    [Fact]
    public void BuildPrintArguments_UprightColourOmitsTheOptionRequests()
    {
        var arguments = CupsCommandLine.BuildPrintArguments(
            "PDF",
            PrintPageRange.Parse("1-8", 8),
            new PrinterPreferences(Copies: 1, Landscape: false, Color: true),
            null,
            "/tmp/sample.pdf");

        Assert.DoesNotContain("orientation-requested=4", arguments);
        Assert.DoesNotContain("print-color-mode=monochrome", arguments);
        Assert.DoesNotContain("-t", arguments);
        Assert.Equal(["-d", "PDF", "-o", "page-ranges=1-8", "--", "/tmp/sample.pdf"], arguments);
    }

    [Fact]
    public void BuildPrintArguments_RangeIsAlwaysSentInOurCompactSyntax()
    {
        var arguments = CupsCommandLine.BuildPrintArguments(
            "PDF",
            PrintPageRange.Parse("1-3,7,9-10", 10),
            new PrinterPreferences(1, false, true),
            "doc",
            "/tmp/doc.pdf");

        Assert.Contains("page-ranges=1-3,7,9-10", arguments);
    }

    [Fact]
    public void BuildCancelArguments_IsJustTheJobId()
    {
        Assert.Equal(["AirPDFTest-11"], CupsCommandLine.BuildCancelArguments("AirPDFTest-11"));
    }
}
