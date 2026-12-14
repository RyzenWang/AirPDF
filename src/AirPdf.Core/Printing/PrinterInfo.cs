namespace AirPdf.Core.Printing;

/// <summary>A print queue as the spooler reports it.</summary>
/// <param name="Name">The queue name, which is what <c>CreateDC</c> wants.</param>
/// <param name="DriverName">Driver name, for diagnostics and for the "no driver" case.</param>
/// <param name="PortName">Port the queue writes to (a printer port, or <c>PORTPROMPT:</c> for
/// the PDF and XPS writers).</param>
/// <param name="IsDefault">Whether Windows considers this the default queue.</param>
public sealed record PrinterInfo(
    string Name,
    string DriverName,
    string PortName,
    bool IsDefault);
