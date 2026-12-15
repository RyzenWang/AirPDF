using System.Runtime.Versioning;
using AirPdf.Core.Printing;
using Xunit;

namespace AirPdf.Core.Tests.Printing;

[SupportedOSPlatform("windows")]
public sealed class WindowsPrintJobTests
{
    [Fact]
    public void Failure_TreatsACancelledDriverPromptAsCancellationNotAnError()
    {
        // ERROR_CANCELLED: closing Microsoft Print to PDF's "Save Print Output As" dialog.
        // That used to surface as "StartDoc failed (Win32 error 1223)".
        var exception = WindowsPrintJob.Failure("StartDoc", 1223);

        Assert.IsType<OperationCanceledException>(exception);
    }

    [Theory]
    [InlineData(1801)] // ERROR_INVALID_PRINTER_NAME
    [InlineData(5)]    // ERROR_ACCESS_DENIED
    [InlineData(0)]
    public void Failure_KeepsHonestErrorsAsPrintExceptions(int error)
    {
        var exception = Assert.IsType<PrintException>(WindowsPrintJob.Failure("StartDoc", error));

        Assert.Equal("StartDoc", exception.Operation);
        Assert.Equal(error, exception.Win32Error);
    }
}
