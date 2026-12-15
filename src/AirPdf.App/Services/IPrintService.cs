using AirPdf.Core.Printing;

namespace AirPdf.App.Services;

/// <summary>
/// A document ready to print: a snapshot that already carries the reader's annotations.
/// </summary>
/// <param name="SnapshotPath">Temporary PDF written for this job; the caller deletes it.</param>
/// <param name="DocumentName">What the spooler shows as the job name.</param>
/// <param name="PageCount">Pages in the snapshot, used to bound the dialog's range.</param>
public sealed record PrintJobRequest(string SnapshotPath, string DocumentName, int PageCount);

/// <summary>
/// Prints a snapshot. The Windows implementation shows the native print dialog and then runs
/// the GDI job; platforms without an implementation report <see cref="IsSupported"/> false so
/// the reader never sees a command that cannot work.
/// </summary>
public interface IPrintService
{
    bool IsSupported { get; }

    /// <summary>
    /// Returns null when the reader cancelled in the print dialog, before any page was spooled.
    /// </summary>
    Task<PrintOutcome?> PrintAsync(
        PrintJobRequest request,
        IProgress<PrintProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>Placeholder for platforms that have no print implementation yet (macOS).</summary>
public sealed class UnsupportedPrintService : IPrintService
{
    public static UnsupportedPrintService Instance { get; } = new();

    public bool IsSupported => false;

    public Task<PrintOutcome?> PrintAsync(
        PrintJobRequest request,
        IProgress<PrintProgress>? progress,
        CancellationToken cancellationToken) =>
        throw new PlatformNotSupportedException("Printing is not implemented on this platform yet.");

}

/// <summary>
/// Picks the print implementation for this platform. Kept in one place so the window never has
/// to test the operating system itself.
/// </summary>
public static class PrintServiceFactory
{
    public static IPrintService Create(
        Func<Avalonia.Controls.Window?> ownerProvider,
        LocalizationService localization)
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsPrintService(ownerProvider, localization);
        }

        if (OperatingSystem.IsLinux())
        {
            // IsSupported stays false when CUPS's command-line client is not on PATH, so the
            // toolbar button hides exactly as it does on an unsupported platform.
            return new CupsPrintService(ownerProvider, localization);
        }

        return UnsupportedPrintService.Instance;
    }
}
