using AirPdf.App.Views;
using AirPdf.Core.Printing;
using AirPdf.Core.Printing.Cups;
using Avalonia.Controls;

namespace AirPdf.App.Services;

/// <summary>
/// Linux and macOS printing: the same in-app print dialog as Windows, then the snapshot handed
/// to CUPS through <c>lp</c>.
/// </summary>
/// <remarks>
/// CUPS rasterises, so unlike the Windows side there is no page loop and no PDFium render: the
/// snapshot already is a PDF. Copies are submitted as separate jobs because <c>lp -n</c> was
/// silently ignored by the CUPS-PDF queue on the test machine; page ranges are reliable and
/// passed as <c>page-ranges</c>. Orientation and colour go out as IPP attributes, which a real
/// printer driver usually honours and a pure PDF queue may not.
///
/// The dialog is the shared <see cref="PrintDialog"/>; this class is its host. There is no
/// native dialog to fall back on, so the "system print dialog" link is hidden.
///
/// macOS is CUPS underneath too (Apple ships CUPS 2.3.4 with lp, lpstat and cancel), so there
/// is no separate macOS implementation: only the platform gate differs.
/// </remarks>
public sealed class CupsPrintService : IPrintService, IPrintDialogHost
{
    private readonly Func<Window?> _ownerProvider;
    private readonly LocalizationService _localization;
    private readonly CupsPrintClient _client;

    public CupsPrintService(Func<Window?> ownerProvider, LocalizationService localization)
        : this(ownerProvider, localization, new CupsPrintClient(new SystemPrintProcessRunner()))
    {
    }

    internal CupsPrintService(
        Func<Window?> ownerProvider,
        LocalizationService localization,
        CupsPrintClient client)
    {
        _ownerProvider = ownerProvider;
        _localization = localization;
        _client = client;
    }

    /// <summary>
    /// The platforms whose print system is CUPS and which ship its command-line client. macOS
    /// counts: it still ships lp / lpstat / cancel alongside CUPS. A Linux or macOS machine
    /// without the CUPS client on PATH is treated as unsupported, and the button stays hidden.
    /// </summary>
    internal static bool IsCupsPlatform => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    /// <summary>CUPS platform, with the CUPS command-line client reachable on PATH.</summary>
    public bool IsSupported => IsCupsPlatform && _client.IsAvailable;

    public bool SupportsSystemPrintDialog => false;

    public IReadOnlyList<PrintDialogPrinter> GetPrinters() =>
        _client.GetPrinters()
            .Select(printer => new PrintDialogPrinter(printer.Name, printer.IsDefault))
            .ToList();

    /// <summary>
    /// CUPS hands the text to a filter chain that knows the printer's defaults; there is no
    /// per-queue defaults API to read here, so the dialog opens with portrait, colour, one copy.
    /// </summary>
    public PrinterPreferences GetDefaults(PrintDialogPrinter printer) => new(1, false, true);

    public async Task<PrintOutcome?> PrintAsync(
        PrintJobRequest request,
        IProgress<PrintProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsCupsPlatform)
        {
            throw new PlatformNotSupportedException("The CUPS print service runs on Linux and macOS.");
        }

        var owner = _ownerProvider();
        if (owner is null)
        {
            return null;
        }

        var dialog = new PrintDialog(request, _localization, this);
        var result = await dialog.ShowDialog<PrintDialogResult?>(owner).ConfigureAwait(true);
        if (result?.Selection is not { } selection)
        {
            return null;
        }

        // Submitting runs lp on a worker thread. The dialog has closed, so the window keeps
        // pumping while lp copies the snapshot into the spool.
        return await Task.Run(
                () => Submit(selection, request, progress, cancellationToken),
                cancellationToken)
            .ConfigureAwait(true);
    }

    /// <summary>
    /// Submits the snapshot once per copy and reports progress as pages are queued. Cancelling
    /// cancels the jobs that were already submitted, so a half-finished multi-copy job does not
    /// keep printing.
    /// </summary>
    internal PrintOutcome Submit(
        PrintDialogSelection selection,
        PrintJobRequest request,
        IProgress<PrintProgress>? progress,
        CancellationToken cancellationToken)
    {
        var pages = selection.Pages;
        var copies = Math.Clamp(selection.Preferences.Copies, 1, 999);
        var total = pages.Count * copies;
        var printed = 0;
        var submitted = new List<string>();

        try
        {
            for (var copy = 0; copy < copies; copy++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var jobId = _client.Submit(
                    selection.PrinterName,
                    pages,
                    selection.Preferences,
                    request.DocumentName,
                    request.SnapshotPath,
                    cancellationToken);
                submitted.Add(jobId);

                printed += pages.Count;
                progress?.Report(new PrintProgress(pages.Pages[^1], printed, total));
            }

            return new PrintOutcome(selection.PrinterName, printed, request.PageCount);
        }
        catch (OperationCanceledException)
        {
            foreach (var jobId in submitted)
            {
                _client.Cancel(jobId);
            }

            throw;
        }
    }
}
