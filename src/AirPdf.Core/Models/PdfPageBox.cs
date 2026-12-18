namespace AirPdf.Core.Models;

/// <summary>
/// The visible part of a PDF page in its native, unrotated user space, together with the
/// page's rotation.
/// </summary>
/// <remarks>
/// PDFium renders the intersection of the media and crop boxes, but annotations and text
/// coordinates remain in the page's user space. A crop box does not have to start at the
/// origin: scanned books often trim a symmetrical margin by moving it to
/// <c>[54 72 558 720]</c> rather than keeping <c>[0 0 504 648]</c>. Callers must therefore
/// carry the box origin as well as its width and height.
/// </remarks>
public readonly record struct PdfPageBox(
    double Left,
    double Bottom,
    double Right,
    double Top,
    int Rotation)
{
    /// <summary>Unrotated page width in points.</summary>
    public double Width => Right - Left;

    /// <summary>Unrotated page height in points.</summary>
    public double Height => Top - Bottom;

    /// <summary>A zero-origin box for a page with no crop offset.</summary>
    public static PdfPageBox FromSize(double width, double height, int rotation) =>
        new(0, 0, width, height, rotation);
}
