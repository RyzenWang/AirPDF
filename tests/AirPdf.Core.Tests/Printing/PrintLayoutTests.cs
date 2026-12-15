using AirPdf.Core.Pdfium;
using AirPdf.Core.Printing;
using Xunit;

namespace AirPdf.Core.Tests.Printing;

public sealed class PrintLayoutTests
{
    // A4 at 600 dpi, which is what "Microsoft Print to PDF" reports.
    private const int A4WidthPx = 4961;
    private const int A4HeightPx = 7016;
    private const int Dpi = 600;

    private static readonly PdfPageSize A4Portrait = new(595, 842);

    [Fact]
    public void APageThatMatchesThePaperKeepsItsAspectAndIsCentred()
    {
        var placement = PrintLayout.Place(A4Portrait, A4WidthPx, A4HeightPx, Dpi, Dpi);

        Assert.Equal(0, placement.RotateQuarterTurns);

        var expectedWidth = 595 * Dpi / 72.0;
        var expectedHeight = 842 * Dpi / 72.0;

        Assert.InRange(placement.Width, (int)expectedWidth - 2, (int)expectedWidth + 2);
        Assert.InRange(placement.Height, (int)expectedHeight - 2, (int)expectedHeight + 2);
        Assert.InRange(placement.X, 0, 2);
        Assert.InRange(placement.Y, 0, 2);
    }

    [Fact]
    public void ALandscapePageIsTurnedOntoPortraitPaper()
    {
        var placement = PrintLayout.Place(new PdfPageSize(842, 595), A4WidthPx, A4HeightPx, Dpi, Dpi);

        Assert.Equal(1, placement.RotateQuarterTurns);
        Assert.True(placement.IsRotated);

        // A 90 degree turn swaps which page edge runs along the paper's width: the 595 pt
        // page height becomes the printed width, and the 842 pt page width becomes its height.
        Assert.InRange(placement.Width, A4WidthPx - 3, A4WidthPx);
        Assert.InRange(placement.Height, A4HeightPx - 2, A4HeightPx);
    }

    [Fact]
    public void APortraitPageIsTurnedOntoLandscapePaper()
    {
        var placement = PrintLayout.Place(A4Portrait, A4HeightPx, A4WidthPx, Dpi, Dpi);

        Assert.Equal(1, placement.RotateQuarterTurns);
        Assert.InRange(placement.Width, A4HeightPx - 3, A4HeightPx);
        Assert.InRange(placement.Height, A4WidthPx - 3, A4WidthPx);
    }

    [Fact]
    public void AutoRotateKeepsThePageUprightWhenRotationWouldNotHelp()
    {
        var placement = PrintLayout.Place(A4Portrait, A4WidthPx, A4HeightPx, Dpi, Dpi);

        Assert.Equal(0, placement.RotateQuarterTurns);
    }

    [Fact]
    public void TurningCanBeDisabled()
    {
        var placement = PrintLayout.Place(
            new PdfPageSize(842, 595),
            A4WidthPx,
            A4HeightPx,
            Dpi,
            Dpi,
            autoRotate: false);

        Assert.Equal(0, placement.RotateQuarterTurns);

        // Without the turn the page no longer keeps its aspect, but it must still fit.
        Assert.True(placement.Width <= A4WidthPx);
        Assert.True(placement.Height <= A4HeightPx);
    }

    [Fact]
    public void ShrinkToFitLeavesASmallPageAtItsOwnSize()
    {
        var small = new PdfPageSize(200, 100);

        // Auto-rotation is off here on purpose: a 200x100 page on A4 portrait would be turned
        // to fill the sheet better, which is what the rotation tests cover.
        var placement = PrintLayout.Place(
            small,
            A4WidthPx,
            A4HeightPx,
            Dpi,
            Dpi,
            autoRotate: false);

        Assert.Equal((int)Math.Round(200 * Dpi / 72.0), placement.Width);
        Assert.Equal((int)Math.Round(100 * Dpi / 72.0), placement.Height);
        Assert.Equal((A4WidthPx - placement.Width) / 2, placement.X);
    }

    [Fact]
    public void FitToPageEnlargesASmallPage()
    {
        var small = new PdfPageSize(200, 100);

        var placement = PrintLayout.Place(
            small,
            A4WidthPx,
            A4HeightPx,
            Dpi,
            Dpi,
            PrintScaleMode.FitToPage,
            autoRotate: false);

        Assert.Equal(A4WidthPx, placement.Width);
        Assert.True(placement.Height < A4HeightPx);
    }

    [Fact]
    public void ActualSizePrintsAtOneHundredPercentAndClipsOversizePages()
    {
        var huge = new PdfPageSize(1000, 1000);

        var placement = PrintLayout.Place(
            huge,
            A4WidthPx,
            A4HeightPx,
            Dpi,
            Dpi,
            PrintScaleMode.ActualSize);

        Assert.Equal((int)Math.Round(1000 * Dpi / 72.0), placement.Width);
        Assert.True(placement.X < 0);
        Assert.True(placement.Y < 0);
    }

    [Fact]
    public void AQuarterTurnedPageUsesThePaperDpiForEachAxis()
    {
        // 72 dpi makes the arithmetic exact: 595 pt is 595 px on a 72 dpi device.
        var placement = PrintLayout.Place(A4Portrait, 842, 595, 72, 72);

        Assert.Equal(1, placement.RotateQuarterTurns);
        Assert.Equal(842, placement.Width);
        Assert.Equal(595, placement.Height);
        Assert.Equal(0, placement.X);
        Assert.Equal(0, placement.Y);
    }

    [Fact]
    public void RejectsImpossibleInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PrintLayout.Place(A4Portrait, 0, A4HeightPx, Dpi, Dpi));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PrintLayout.Place(A4Portrait, A4WidthPx, A4HeightPx, 0, Dpi));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PrintLayout.Place(new PdfPageSize(0, 842), A4WidthPx, A4HeightPx, Dpi, Dpi));
    }
}
