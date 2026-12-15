using AirPdf.Core.Printing;
using AirPdf.Core.Printing.Cups;
using Xunit;

namespace AirPdf.Core.Tests.Printing;

public sealed class CupsPrintClientTests
{
    [Fact]
    public void IsAvailable_NeedsBothLpAndLpstat()
    {
        var runner = new FakeRunner();
        Assert.True(new CupsPrintClient(runner).IsAvailable);

        runner.Existing.Remove("lpstat");
        Assert.False(new CupsPrintClient(runner).IsAvailable);

        runner.Existing.Add("lpstat");
        runner.Existing.Remove("lp");
        Assert.False(new CupsPrintClient(runner).IsAvailable);
    }

    [Fact]
    public void GetPrinters_MarksTheDefaultDestination()
    {
        var runner = new FakeRunner
        {
            Handler = (file, args) => args.Contains("-e")
                ? new PrintProcessResult(0, "AirPDFTest\nPDF\n", "")
                : new PrintProcessResult(0, "system default destination: PDF\n", "")
        };

        var printers = new CupsPrintClient(runner).GetPrinters();

        Assert.Equal(["AirPDFTest", "PDF"], printers.Select(printer => printer.Name));
        Assert.False(printers[0].IsDefault);
        Assert.True(printers[1].IsDefault);
    }

    [Fact]
    public void GetPrinters_IsEmptyWhenLpstatFails()
    {
        var runner = new FakeRunner
        {
            Handler = (_, _) => new PrintProcessResult(1, "", "lpstat: Unable to connect to server\n")
        };

        Assert.Empty(new CupsPrintClient(runner).GetPrinters());
    }

    [Fact]
    public void Submit_ReturnsTheJobIdAndPassesTheArguments()
    {
        var runner = new FakeRunner
        {
            Handler = (file, args) => file == "lp"
                ? new PrintProcessResult(0, "request id is AirPDFTest-12 (1 file(s))\n", "")
                : new PrintProcessResult(0, "", "")
        };

        var jobId = new CupsPrintClient(runner).Submit(
            "AirPDFTest",
            PrintPageRange.Parse("2-3", 8),
            new PrinterPreferences(1, false, true),
            "sample.pdf",
            "/tmp/sample.pdf");

        Assert.Equal("AirPDFTest-12", jobId);
        var call = Assert.Single(runner.Calls);
        Assert.Equal("lp", call.File);
        Assert.Contains("-d", call.Arguments);
        Assert.Contains("AirPDFTest", call.Arguments);
        Assert.Contains("page-ranges=2-3", call.Arguments);
        Assert.Equal("/tmp/sample.pdf", call.Arguments[^1]);
    }

    [Fact]
    public void Submit_ThrowsPrintExceptionWithTheToolsMessage()
    {
        var runner = new FakeRunner
        {
            Handler = (_, _) => new PrintProcessResult(
                1,
                "",
                "lp: Error - The printer or class does not exist.\n")
        };

        var exception = Assert.Throws<PrintException>(() => new CupsPrintClient(runner).Submit(
            "NoSuchQueue",
            PrintPageRange.All(8),
            new PrinterPreferences(1, false, true),
            "sample.pdf",
            "/tmp/sample.pdf"));

        Assert.Equal("lp", exception.Operation);
        Assert.Equal("lp: Error - The printer or class does not exist.", exception.Message);
    }

    [Fact]
    public void Submit_RejectsOutputWithoutAJobId()
    {
        var runner = new FakeRunner
        {
            Handler = (_, _) => new PrintProcessResult(0, "lp said something unexpected\n", "")
        };

        var exception = Assert.Throws<PrintException>(() => new CupsPrintClient(runner).Submit(
            "PDF",
            PrintPageRange.All(8),
            new PrinterPreferences(1, false, true),
            "sample.pdf",
            "/tmp/sample.pdf"));

        Assert.Equal("lp", exception.Operation);
        Assert.Contains("did not report a job id", exception.Message);
    }

    [Fact]
    public void Cancel_RunsCancelWithTheJobId()
    {
        var runner = new FakeRunner
        {
            Handler = (_, _) => new PrintProcessResult(0, "", "")
        };

        new CupsPrintClient(runner).Cancel("AirPDFTest-11");

        var call = Assert.Single(runner.Calls);
        Assert.Equal("cancel", call.File);
        Assert.Equal(["AirPDFTest-11"], call.Arguments);
    }

    private sealed class FakeRunner : IPrintProcessRunner
    {
        public List<(string File, List<string> Arguments)> Calls { get; } = [];

        public HashSet<string> Existing { get; } = new(StringComparer.Ordinal) { "lp", "lpstat", "cancel" };

        public Func<string, IReadOnlyList<string>, PrintProcessResult> Handler { get; set; } =
            (_, _) => new PrintProcessResult(0, "", "");

        public bool Exists(string fileName) => Existing.Contains(fileName);

        public PrintProcessResult Run(
            string fileName,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((fileName, arguments.ToList()));
            return Handler(fileName, arguments);
        }
    }
}
