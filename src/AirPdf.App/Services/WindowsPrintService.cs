using System.Runtime.Versioning;
using AirPdf.Core.Printing;
using Avalonia.Controls;

namespace AirPdf.App.Services;

/// <summary>
/// The Windows print service: native print dialog, then PDFium's EMF device through the
/// spooler.
/// </summary>
/// <remarks>
/// The dialog is shown on the calling thread, which is the UI thread: it needs a real owner
/// window handle and an STA COM apartment, both of which only the window can provide. The job
/// itself runs on a worker thread inside <see cref="PdfPrintService"/>.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsPrintService : IPrintService
{
    private readonly Func<Window?> _ownerProvider;

    public WindowsPrintService(Func<Window?> ownerProvider) => _ownerProvider = ownerProvider;

    public bool IsSupported => OperatingSystem.IsWindows();

    public async Task<PrintOutcome?> PrintAsync(
        PrintJobRequest request,
        IProgress<PrintProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows printing needs Windows.");
        }

        var handle = _ownerProvider()?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        var selection = WindowsPrintDialog.Show(handle, request.PageCount);
        if (selection is null)
        {
            return null;
        }

        var printRequest = new PrintRequest(request.SnapshotPath, selection.Ticket, selection.Pages);

        // The dialog has already closed, so the awaits below are the job's own progress; the
        // window keeps pumping and the reader can keep scrolling.
        return await PdfPrintService
            .PrintAsync(printRequest, progress, cancellationToken)
            .ConfigureAwait(true);
    }
}
