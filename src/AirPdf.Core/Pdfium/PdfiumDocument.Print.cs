using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AirPdf.Core.Models;
using AirPdf.Core.Printing;

namespace AirPdf.Core.Pdfium;

/// <summary>
/// Printing, which renders through PDFium's Windows device instead of into a bitmap.
/// </summary>
/// <remarks>
/// A display render goes through <c>FPDF_RenderPageBitmap</c> because the reader needs pixels.
/// A printed page must not become pixels at all: the printer would then get a 300 or 600 dpi
/// raster of an A4 page (35 MB and 139 MB per page respectively) and lose the vector quality
/// the printer is capable of. <c>FPDF_RenderPage</c> lets the GDI printer driver record the
/// page as EMF and resolve it at its own resolution, which is also why the output stays small
/// and sharp on any device.
/// </remarks>
public sealed partial class PdfiumDocument
{
    private static int _printModeInitialized;

    /// <summary>
    /// Draws one page into <paramref name="dc"/> at <paramref name="placement"/>, which is in
    /// device pixels and comes from <see cref="PrintLayout"/>.
    /// </summary>
    /// <remarks>
    /// The caller owns the DC and must already be inside a print job: this writes EMF records,
    /// which only mean something while the spooler is recording a document. Callers must also
    /// hold <see cref="Services.PdfNativeGate.Shared"/>; <see cref="Printing.WindowsPrintJob"/>
    /// does both.
    /// </remarks>
    /// <param name="renderAnnotations">
    /// Whether annotation appearances are drawn. The print path leaves this on: unsaved
    /// highlights live in this document handle, so they print exactly as the reader sees them.
    /// </param>
    [SupportedOSPlatform("windows")]
    public void RenderToDeviceContext(
        IntPtr dc,
        int pageNumber,
        PrintPagePlacement placement,
        bool renderAnnotations = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(placement.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(placement.Height);

        if (dc == IntPtr.Zero)
        {
            throw new ArgumentException("A device context is required to print.", nameof(dc));
        }

        ThrowIfDisposed();
        EnsureEmfPrintMode();

        var page = PdfiumNative.LoadPage(_handle, pageNumber - 1);
        if (page == IntPtr.Zero)
        {
            throw new PdfDocumentException(
                PdfFailure.Corrupt,
                $"Page {pageNumber} could not be printed.");
        }

        try
        {
            var flags = renderAnnotations
                ? PdfiumNative.PrintRenderFlags
                : PdfiumNative.PrintFlagPrinting;

            PdfiumNative.RenderPageToDc(
                dc,
                page,
                placement.X,
                placement.Y,
                placement.Width,
                placement.Height,
                placement.RotateQuarterTurns,
                flags);
        }
        finally
        {
            PdfiumNative.ClosePage(page);
        }
    }

    /// <summary>
    /// Selects EMF once per process. PDFium's default is already EMF, but the call is what
    /// makes the choice explicit and it is the only feedback we get if the shipped native
    /// build has no print mode at all.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static void EnsureEmfPrintMode()
    {
        if (Interlocked.Exchange(ref _printModeInitialized, 1) != 0)
        {
            return;
        }

        if (PdfiumNative.SetPrintMode(PdfiumNative.PrintModeEmf) == 0)
        {
            Volatile.Write(ref _printModeInitialized, 0);
            throw new PdfDocumentException(
                PdfFailure.Unknown,
                "This PDFium build cannot print: it refused the EMF print mode.");
        }
    }
}
