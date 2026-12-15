using AirPdf.App.Services;
using AirPdf.Core.Printing.Cups;
using Xunit;

namespace AirPdf.App.Tests;

/// <summary>
/// Which platforms the CUPS print service claims. macOS is CUPS underneath (Apple ships
/// CUPS 2.3.4 with lp, lpstat and cancel), so it shares the Linux implementation.
/// </summary>
public sealed class CupsPlatformTests
{
    [Fact]
    public void CupsPlatform_IsLinuxOrMacOS()
    {
        Assert.Equal(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), CupsPrintService.IsCupsPlatform);
    }

    [Fact]
    public void Factory_PicksTheServiceForThisPlatform()
    {
        using var localization = new LocalizationService();

        var service = PrintServiceFactory.Create(() => null, localization);

        if (OperatingSystem.IsWindows())
        {
            Assert.IsType<WindowsPrintService>(service);
        }
        else if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            Assert.IsType<CupsPrintService>(service);
        }
        else
        {
            Assert.IsType<UnsupportedPrintService>(service);
        }
    }

    /// <summary>
    /// macOS CI is the only macOS this repository sees; it checks the assumption the platform
    /// gate rests on — that the CUPS command-line tools are present there (in /usr/bin, which is
    /// on PATH even for a Finder-launched app).
    /// </summary>
    [Fact]
    public void MacOS_ShipsTheCupsCommandLineTools()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        var runner = new SystemPrintProcessRunner();

        Assert.True(runner.Exists("lp"), "lp should be in /usr/bin on macOS.");
        Assert.True(runner.Exists("lpstat"), "lpstat should be in /usr/bin on macOS.");
    }
}
