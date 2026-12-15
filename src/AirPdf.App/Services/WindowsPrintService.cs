using System.Runtime.Versioning;
using AirPdf.App.Views;
using AirPdf.Core.Printing;
using Avalonia.Controls;

namespace AirPdf.App.Services;

/// <summary>
/// The Windows print service: the in-app print dialog, then PDFium's EMF device through the
/// spooler.
/// </summary>
/// <remarks>
/// The dialog is shown on the calling thread, which is the UI thread: it is an Avalonia window
/// owned by the reader's window. The job itself runs on a worker thread inside
/// <see cref="PdfPrintService"/>.
///
/// The dialog's link to the system dialog is not a fallback for failure: the native property
/// sheet is still the only place paper size, duplex and driver-specific options can be edited,
/// so it stays one click away.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsPrintService : IPrintService, IPrintDialogHost
{
    private readonly Func<Window?> _ownerProvider;
    private readonly LocalizationService _localization;

    public WindowsPrintService(Func<Window?> ownerProvider, LocalizationService localization)
    {
        _ownerProvider = ownerProvider;
        _localization = localization;
    }

    public bool IsSupported => OperatingSystem.IsWindows();

    public bool SupportsSystemPrintDialog => true;

    public IReadOnlyList<PrintDialogPrinter> GetPrinters() =>
        WindowsPrinterCatalog.GetPrinters()
            .Select(printer => new PrintDialogPrinter(printer.Name, printer.IsDefault, printer.DriverName))
            .ToList();

    public PrinterPreferences GetDefaults(PrintDialogPrinter printer) =>
        WindowsPrinterOptions.ReadPreferences(WindowsPrinterOptions.GetDefaultDevMode(printer.Name));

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

        var owner = _ownerProvider();
        if (owner is null)
        {
            return null;
        }

        var dialog = new PrintDialog(request, _localization, this);
        var result = await dialog.ShowDialog<PrintDialogResult?>(owner).ConfigureAwait(true);
        if (result is null)
        {
            return null;
        }

        if (result.UseSystemDialog)
        {
            var handle = owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            var chosen = WindowsPrintDialog.Show(handle, request.PageCount);
            if (chosen is null)
            {
                return null;
            }

            var nativeRequest = new PrintRequest(request.SnapshotPath, chosen.Ticket, chosen.Pages);
            return await PdfPrintService
                .PrintAsync(nativeRequest, progress, cancellationToken)
                .ConfigureAwait(true);
        }

        if (result.Selection is not { } selection)
        {
            return null;
        }

        // The driver validates the edited DEVMODE; the ticket carries its answer.
        var ticket = WindowsPrinterOptions.CreateTicket(
            selection.PrinterName,
            baseDevMode: null,
            selection.Preferences);
        var printRequest = new PrintRequest(request.SnapshotPath, ticket, selection.Pages);

        // The dialog has already closed, so the awaits below are the job's own progress; the
        // window keeps pumping and the reader can keep scrolling.
        return await PdfPrintService
            .PrintAsync(printRequest, progress, cancellationToken)
            .ConfigureAwait(true);
    }
}
