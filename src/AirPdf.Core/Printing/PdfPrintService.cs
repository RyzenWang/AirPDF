using System.Runtime.Versioning;
using AirPdf.Core.Pdfium;
using AirPdf.Core.Services;

namespace AirPdf.Core.Printing;

/// <summary>One print job to run.</summary>
/// <param name="FilePath">The PDF to print.</param>
/// <param name="PrinterName">A queue from <see cref="WindowsPrinterCatalog"/>.</param>
/// <param name="Pages">Pages to print, 1-based.</param>
/// <param name="ScaleMode">How pages that do not match the paper are scaled.</param>
/// <param name="AutoRotate">Turn a page that fits the paper better sideways.</param>
/// <param name="RenderAnnotations">
/// Whether annotation appearances are drawn. Annotations already saved in the file are
/// printed either way; annotations that exist only in the open editing session need the
/// snapshot step described on <see cref="PdfPrintService"/> and do not print yet.
/// </param>
/// <param name="Password">Password for an encrypted document that has already been unlocked.</param>
/// <param name="OutputFile">
/// Print to this file instead of the printer port. Only useful for the PDF and XPS writers,
/// and it is what lets the integration test run unattended.
/// </param>
public sealed record PrintRequest(
    string FilePath,
    string PrinterName,
    PrintPageRange Pages,
    PrintScaleMode ScaleMode = PrintScaleMode.ShrinkToFit,
    bool AutoRotate = true,
    bool RenderAnnotations = true,
    string? Password = null,
    string? OutputFile = null);

/// <summary>What a finished job did.</summary>
public sealed record PrintOutcome(string PrinterName, int PagesPrinted, int DocumentPageCount);

/// <summary>What a queue can do: its resolution and the area the driver lets us draw on.</summary>
public sealed record PrintCapabilities(
    string PrinterName,
    int DpiX,
    int DpiY,
    int PrintableWidthPx,
    int PrintableHeightPx)
{
    public double PrintableWidthPoints => PrintableWidthPx * PrintLayout.PointsPerInch / DpiX;

    public double PrintableHeightPoints => PrintableHeightPx * PrintLayout.PointsPerInch / DpiY;

    public override string ToString() =>
        $"{PrinterName}: {DpiX}x{DpiY} dpi, " +
        $"{PrintableWidthPoints:0.#}x{PrintableHeightPoints:0.#} pt printable";
}

/// <summary>Progress after one page reached the spooler.</summary>
public sealed record PrintProgress(int PageNumber, int PagesPrinted, int PagesTotal);

/// <summary>
/// Prints a PDF through the Windows spooler with PDFium's EMF device.
/// </summary>
/// <remarks>
/// The job is deliberately one synchronous pass on one thread: GDI requires all of
/// <c>StartDoc</c>/<c>StartPage</c>/<c>EndPage</c>/<c>EndDoc</c> to happen on the thread that
/// opened the device context. PDFium calls are bracketed by the process-wide gate one page at
/// a time, so a 300 page job does not hold up the reader.
///
/// There is no snapshot step yet: the job prints the file as it is on disk, which means
/// annotations that only exist in the reader's editing session do not reach the printer.
/// Writing a temporary copy with <c>FPDF_SaveAsCopy</c> before printing is the next
/// milestone, and it is also the input the macOS and Linux CUPS path will need.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class PdfPrintService
{
    public static PrintCapabilities Describe(string printerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(printerName);

        return WindowsPrintJob.Describe(WindowsPrintTicket.ForPrinter(printerName));
    }

    public static Task<PrintOutcome> PrintAsync(
        PrintRequest request,
        IProgress<PrintProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Validate(request);

        // The whole job, including GDI's document lifetime, has to stay on one thread.
        return Task.Run(() => Print(request, progress, cancellationToken), cancellationToken);
    }

    private static PrintOutcome Print(
        PrintRequest request,
        IProgress<PrintProgress>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var pages = request.Pages.Pages;
        var gate = PdfNativeGate.Shared;

        PdfiumDocument? document = null;
        WindowsPrintJob? job = null;
        var documentPageCount = 0;

        try
        {
            gate.Wait(cancellationToken);
            try
            {
                document = PdfiumDocument.Open(Path.GetFullPath(request.FilePath), request.Password);
                documentPageCount = document.PageCount;
            }
            finally
            {
                gate.Release();
            }

            // The range may have been parsed against a page count the caller remembered rather
            // than the one the file actually has (an incremental update can change it).
            var lastPage = pages[^1];
            if (lastPage > documentPageCount)
            {
                throw new PrintException(
                    "PageRange",
                    $"This document has {documentPageCount} pages, so page {lastPage} cannot be printed.");
            }

            job = WindowsPrintJob.Start(
                WindowsPrintTicket.ForPrinter(request.PrinterName, request.OutputFile),
                Path.GetFileNameWithoutExtension(request.FilePath));

            var printed = 0;
            foreach (var pageNumber in pages)
            {
                cancellationToken.ThrowIfCancellationRequested();

                PdfPageSize pageSize;
                gate.Wait(cancellationToken);
                try
                {
                    pageSize = document.GetPageSize(pageNumber);
                }
                finally
                {
                    gate.Release();
                }

                var placement = PrintLayout.Place(
                    pageSize,
                    job.PrintableWidthPx,
                    job.PrintableHeightPx,
                    job.DpiX,
                    job.DpiY,
                    request.ScaleMode,
                    request.AutoRotate);

                job.DrawPage(document, pageNumber, placement, request.RenderAnnotations);

                printed++;
                progress?.Report(new PrintProgress(pageNumber, printed, pages.Count));
            }

            job.Complete();
            return new PrintOutcome(request.PrinterName, printed, documentPageCount);
        }
        finally
        {
            // Dispose aborts a job that never completed, so a cancelled print does not come
            // out of the printer ten seconds later.
            job?.Dispose();

            if (document is not null)
            {
                gate.Wait();
                try
                {
                    document.Dispose();
                }
                finally
                {
                    gate.Release();
                }
            }
        }
    }

    private static void Validate(PrintRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FilePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PrinterName);

        if (!File.Exists(request.FilePath))
        {
            throw new FileNotFoundException("The document to print does not exist.", request.FilePath);
        }

        if (request.Pages.Count == 0)
        {
            throw new ArgumentException("A print job needs at least one page.", nameof(request));
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows printing needs Windows.");
        }
    }
}
