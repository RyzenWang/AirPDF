using AirPdf.Core.Pdfium;

namespace AirPdf.Core.Printing;

/// <summary>How a page that does not match the paper is scaled.</summary>
public enum PrintScaleMode
{
    /// <summary>Shrink a page that is too large, never enlarge a small one (the default).</summary>
    ShrinkToFit,

    /// <summary>Scale either way so the page fills the printable area.</summary>
    FitToPage,

    /// <summary>Print at 100%, centred; a page larger than the paper is clipped.</summary>
    ActualSize
}

/// <summary>
/// Where one page lands on the printer's printable area, in device pixels.
/// </summary>
/// <param name="RotateQuarterTurns">
/// Extra quarter turns applied on top of the page's own <c>/Rotate</c>, so a portrait page on
/// landscape paper (or the reverse) is turned instead of squeezed.
/// </param>
public readonly record struct PrintPagePlacement(
    int X,
    int Y,
    int Width,
    int Height,
    int RotateQuarterTurns)
{
    public bool IsRotated => (RotateQuarterTurns & 1) == 1;
}

/// <summary>
/// The arithmetic between a PDF page and a printer's device pixels.
/// </summary>
/// <remarks>
/// This is deliberately pure and has no P/Invoke in it: the geometry is the part that is easy
/// to get wrong (a quarter turn swaps which page edge maps to which paper edge), and it can be
/// tested on any OS with a fake printer.
///
/// PDFium maps the page into the rectangle it is given independently per axis, so a rectangle
/// with the wrong aspect ratio stretches the page. <see cref="Place"/> therefore always
/// returns a rectangle whose aspect is the page's, after the chosen rotation.
/// </remarks>
public static class PrintLayout
{
    public const double PointsPerInch = 72.0;

    /// <summary>
    /// Places <paramref name="pageSize"/> (points, already rotated by the page's own
    /// <c>/Rotate</c>) inside a printable area given in device pixels at
    /// <paramref name="dpiX"/> × <paramref name="dpiY"/>.
    /// </summary>
    public static PrintPagePlacement Place(
        PdfPageSize pageSize,
        int printableWidthPx,
        int printableHeightPx,
        int dpiX,
        int dpiY,
        PrintScaleMode scaleMode = PrintScaleMode.ShrinkToFit,
        bool autoRotate = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpiX);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpiY);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(printableWidthPx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(printableHeightPx);

        if (pageSize.Width <= 0 || pageSize.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pageSize),
                "A page without a size cannot be printed.");
        }

        var upright = Candidate(
            pageSize.Width,
            pageSize.Height,
            0,
            scaleMode,
            printableWidthPx,
            printableHeightPx,
            dpiX,
            dpiY);

        if (!autoRotate)
        {
            return upright.Placement;
        }

        var turned = Candidate(
            pageSize.Height,
            pageSize.Width,
            1,
            scaleMode,
            printableWidthPx,
            printableHeightPx,
            dpiX,
            dpiY);

        // Rotation only wins when it genuinely fits better; a tie keeps the page upright,
        // because turning every page for a fraction of a percent would be surprising.
        return turned.Fit > upright.Fit ? turned.Placement : upright.Placement;
    }

    private static (PrintPagePlacement Placement, double Fit) Candidate(
        double effectiveWidthPt,
        double effectiveHeightPt,
        int quarterTurns,
        PrintScaleMode scaleMode,
        int printableWidthPx,
        int printableHeightPx,
        int dpiX,
        int dpiY)
    {
        var paperWidthPt = printableWidthPx * PointsPerInch / dpiX;
        var paperHeightPt = printableHeightPx * PointsPerInch / dpiY;

        var fit = Math.Min(paperWidthPt / effectiveWidthPt, paperHeightPt / effectiveHeightPt);
        var scale = scaleMode switch
        {
            PrintScaleMode.ActualSize => 1.0,
            PrintScaleMode.FitToPage => fit,
            _ => Math.Min(1.0, fit)
        };

        var width = Math.Max(1, (int)Math.Round(effectiveWidthPt * scale * dpiX / PointsPerInch));
        var height = Math.Max(1, (int)Math.Round(effectiveHeightPt * scale * dpiY / PointsPerInch));

        var placement = new PrintPagePlacement(
            (printableWidthPx - width) / 2,
            (printableHeightPx - height) / 2,
            width,
            height,
            quarterTurns);

        return (placement, fit);
    }
}
