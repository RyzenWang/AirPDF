using System.Runtime.Versioning;
using AirPdf.Core.Printing;
using Xunit;

namespace AirPdf.Core.Tests.Printing;

[SupportedOSPlatform("windows")]
public sealed class WindowsPrinterOptionsTests
{
    [Fact]
    public void ReadPreferences_WithoutADevModeIsPortraitColourOneCopy()
    {
        Assert.Equal(new PrinterPreferences(1, false, true), WindowsPrinterOptions.ReadPreferences(null));
        Assert.Equal(new PrinterPreferences(1, false, true), WindowsPrinterOptions.ReadPreferences([]));
    }

    [Fact]
    public void ReadPreferences_ReadsTheFixedDevModeOffsets()
    {
        var block = new byte[300];

        // dmFields: DM_ORIENTATION | DM_COPIES | DM_COLOR
        BitConverter.GetBytes(0x00000901u).CopyTo(block, 72);
        BitConverter.GetBytes((short)2).CopyTo(block, 76);  // DMORIENT_LANDSCAPE
        BitConverter.GetBytes((short)4).CopyTo(block, 86);  // dmCopies
        BitConverter.GetBytes((short)2).CopyTo(block, 92);  // DMCOLOR_MONOCHROME

        var preferences = WindowsPrinterOptions.ReadPreferences(block);

        Assert.Equal(4, preferences.Copies);
        Assert.True(preferences.Landscape);
        Assert.False(preferences.Color);
    }

    [Fact]
    public void ReadPreferences_IgnoresFieldsTheDriverDidNotSet()
    {
        var block = new byte[300];
        BitConverter.GetBytes((short)5).CopyTo(block, 86);
        BitConverter.GetBytes((short)2).CopyTo(block, 92);

        // dmFields is zero, so none of those values mean anything.
        var preferences = WindowsPrinterOptions.ReadPreferences(block);

        Assert.Equal(new PrinterPreferences(1, false, true), preferences);
    }
}
