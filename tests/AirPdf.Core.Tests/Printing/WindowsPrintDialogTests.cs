using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AirPdf.Core.Printing;
using Xunit;

namespace AirPdf.Core.Tests.Printing;

[SupportedOSPlatform("windows")]
public sealed class WindowsPrintDialogTests
{
    [Fact]
    public void CreateDialog_StartsOnTheGeneralPage()
    {
        var dialog = WindowsPrintDialog.CreateDialog(new IntPtr(0x1234), 8, 1, 1, new IntPtr(0x5678));

        // nStartPage == 0 made PrintDlgEx return E_INVALIDARG before showing anything: zero is
        // not "the first page", it indexes the app-supplied property pages, and there are none.
        Assert.Equal(0xFFFFFFFFu, dialog.StartPage);
        Assert.Equal(WindowsPrintDialog.StartPageGeneral, dialog.StartPage);
    }

    [Fact]
    public void CreateDialog_PassesThroughTheOwnerRangesAndBounds()
    {
        var dialog = WindowsPrintDialog.CreateDialog(new IntPtr(0x1234), 8, 2, 3, new IntPtr(0x5678));

        Assert.Equal(new IntPtr(0x1234), dialog.Owner);
        Assert.Equal(1u, dialog.MinPage);
        Assert.Equal(8u, dialog.MaxPage);
        Assert.Equal(2u, dialog.PageRangeCount);
        Assert.Equal(3u, dialog.MaxPageRanges);
        Assert.Equal(new IntPtr(0x5678), dialog.PageRanges);
        Assert.Equal(1u, dialog.Copies);
    }

    [Fact]
    public void PrintDlgExStruct_KeepsTheSizeTheSdkExpects()
    {
        // PRINTDLGEXW is 136 bytes on x64. A field added or reordered here shows up as a wrong
        // lStructSize, which PrintDlgEx answers with E_INVALIDARG again.
        if (IntPtr.Size == 8)
        {
            Assert.Equal(136, Marshal.SizeOf<WindowsPrintDialog.PrintDlgEx>());
        }
    }
}
