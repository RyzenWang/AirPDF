using System.Runtime.Versioning;

namespace AirPdf.Core.Printing;

/// <summary>
/// Everything GDI needs to open a printer: the driver, the queue, the port, and the DEVMODE
/// the user chose in the dialog.
/// </summary>
/// <remarks>
/// A ticket without a DEVMODE is legitimate: it means "the printer's defaults", which is what
/// the tests and any future silent print path use. When a ticket does carry one, it is the
/// exact block <c>PrintDlgEx</c> returned, so paper size, orientation, duplex and driver
/// features are whatever the user picked — the app never has to understand them.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsPrintTicket
{
    /// <summary>Driver name, or empty to let GDI resolve it from the queue.</summary>
    public string Driver { get; init; } = string.Empty;

    /// <summary>Queue name, which is what <c>CreateDC</c> opens.</summary>
    public string Device { get; init; } = string.Empty;

    /// <summary>Port name, or empty to let GDI resolve it from the queue.</summary>
    public string Port { get; init; } = string.Empty;

    /// <summary>The DEVMODE block the dialog returned, or null for printer defaults.</summary>
    public byte[]? DevMode { get; init; }

    /// <summary>
    /// When set, GDI writes the job to this file instead of the port. This is what makes the
    /// PDF and XPS writers scriptable, and therefore what makes printing testable.
    /// </summary>
    public string? OutputFile { get; init; }

    /// <summary>A ticket that prints to <paramref name="printerName"/> with its defaults.</summary>
    public static WindowsPrintTicket ForPrinter(string printerName, string? outputFile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(printerName);

        return new WindowsPrintTicket
        {
            Device = printerName,
            OutputFile = outputFile
        };
    }
}
