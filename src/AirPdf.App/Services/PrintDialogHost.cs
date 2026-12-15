using AirPdf.Core.Printing;

namespace AirPdf.App.Services;

/// <summary>One printer the in-app print dialog can offer.</summary>
/// <param name="Name">The queue name, handed back to the platform as the selection.</param>
/// <param name="IsDefault">Pre-selected when the dialog opens.</param>
/// <param name="Detail">Secondary line under the printer list: the driver name on Windows,
/// empty where the platform has nothing useful to add.</param>
public sealed record PrintDialogPrinter(string Name, bool IsDefault, string Detail = "");

/// <summary>What the reader chose in the in-app print dialog.</summary>
public sealed record PrintDialogSelection(
    string PrinterName,
    PrintPageRange Pages,
    PrinterPreferences Preferences);

/// <summary>
/// What the in-app print dialog needs from the platform it runs on.
/// </summary>
/// <remarks>
/// The dialog is one piece of XAML shared by the Windows and CUPS implementations. Only three
/// things differ: which printers exist, what a printer's defaults are, and whether a native
/// dialog is available as a way out for driver-specific options.
/// </remarks>
public interface IPrintDialogHost
{
    /// <summary>Whether the native/system dialog is offered from the link at the bottom of
    /// the options column.</summary>
    bool SupportsSystemPrintDialog { get; }

    IReadOnlyList<PrintDialogPrinter> GetPrinters();

    /// <summary>The initial option values for a printer, normally its own defaults.</summary>
    PrinterPreferences GetDefaults(PrintDialogPrinter printer);
}
