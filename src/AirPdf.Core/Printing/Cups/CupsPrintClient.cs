namespace AirPdf.Core.Printing.Cups;

/// <summary>A destination as <c>lpstat -e</c> reports it.</summary>
public sealed record CupsPrinter(string Name, bool IsDefault);

/// <summary>
/// Lists queues, submits a PDF and cancels a job through the CUPS command-line tools
/// (<c>lp</c>, <c>lpstat</c>, <c>cancel</c>).
/// </summary>
/// <remarks>
/// The spooler does the rendering: the snapshot already is a PDF, so there is no page loop and
/// no PDFium call here, unlike the Windows EMF path. Everything runs synchronously through
/// <see cref="IPrintProcessRunner"/>; the app calls <see cref="Submit"/> from a worker thread.
/// </remarks>
public sealed class CupsPrintClient
{
    private const string Lp = "lp";
    private const string Lpstat = "lpstat";
    private const string CancelCommand = "cancel";

    private readonly IPrintProcessRunner _runner;

    public CupsPrintClient(IPrintProcessRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <summary>True when both <c>lp</c> and <c>lpstat</c> can be found on PATH.</summary>
    public bool IsAvailable => _runner.Exists(Lp) && _runner.Exists(Lpstat);

    /// <summary>
    /// The destinations the scheduler knows about. An empty list when <c>lpstat</c> fails: a
    /// missing or stopped CUPS looks like "no printers", which the dialog already explains.
    /// </summary>
    public IReadOnlyList<CupsPrinter> GetPrinters()
    {
        var result = _runner.Run(Lpstat, CupsCommandLine.ListDestinationsArguments);
        if (!result.Succeeded)
        {
            return [];
        }

        var defaultName = GetDefaultPrinter();

        return CupsCommandLine.ParseDestinations(result.StandardOutput)
            .Select(name => new CupsPrinter(
                name,
                string.Equals(name, defaultName, StringComparison.Ordinal)))
            .ToList();
    }

    /// <summary>The system default destination, or null when there is none (or CUPS is down).</summary>
    public string? GetDefaultPrinter()
    {
        var result = _runner.Run(Lpstat, CupsCommandLine.DefaultDestinationArguments);
        return result.Succeeded
            ? CupsCommandLine.ParseDefaultDestination(result.StandardOutput)
            : null;
    }

    /// <summary>
    /// Submits one copy of the snapshot to <paramref name="printerName"/> and returns the job id
    /// <c>lp</c> reported. Throws <see cref="PrintException"/> with the tool's own message when
    /// <c>lp</c> refuses the job.
    /// </summary>
    public string Submit(
        string printerName,
        PrintPageRange pages,
        PrinterPreferences preferences,
        string? documentName,
        string filePath,
        CancellationToken cancellationToken = default)
    {
        var arguments = CupsCommandLine.BuildPrintArguments(
            printerName,
            pages,
            preferences,
            documentName,
            filePath);

        var result = _runner.Run(Lp, arguments, cancellationToken);
        if (!result.Succeeded)
        {
            throw new PrintException("lp", DescribeFailure(result));
        }

        var jobId = CupsCommandLine.ParseRequestId(result.StandardOutput);
        if (jobId is null)
        {
            throw new PrintException("lp", "lp did not report a job id: " + result.StandardOutput.Trim());
        }

        return jobId;
    }

    /// <summary>
    /// Cancels a submitted job. Best effort: a job that already finished makes <c>cancel</c>
    /// fail, and there is nothing left to do about it.
    /// </summary>
    public void Cancel(string jobId)
    {
        _ = _runner.Run(CancelCommand, CupsCommandLine.BuildCancelArguments(jobId));
    }

    /// <summary>
    /// Turns a failed <c>lp</c>/<c>lpstat</c> run into a message. The tools put their
    /// explanation on standard error (for example <c>lp: Error - The printer or class does not
    /// exist.</c>), so that is what the reader is shown.
    /// </summary>
    public static string DescribeFailure(PrintProcessResult result)
    {
        var message = result.StandardError.Trim();
        if (message.Length == 0)
        {
            message = result.StandardOutput.Trim();
        }

        return message.Length == 0
            ? $"lp failed (exit code {result.ExitCode})."
            : message;
    }
}
