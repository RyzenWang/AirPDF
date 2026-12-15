namespace AirPdf.Core.Printing.Cups;

/// <summary>
/// Builds the <c>lp</c> / <c>lpstat</c> / <c>cancel</c> argument lists and reads their output.
/// </summary>
/// <remarks>
/// All of this is pure string work, so it is tested on any OS against real output captured from
/// CUPS 2.4 on Ubuntu 22.04. <see cref="SystemPrintProcessRunner"/> runs the tools with
/// <c>LC_ALL=C</c>; the wording parsed here is the C-locale one.
/// </remarks>
public static class CupsCommandLine
{
    /// <summary><c>lpstat -e</c>: every destination the scheduler knows.</summary>
    public static IReadOnlyList<string> ListDestinationsArguments { get; } = ["-e"];

    /// <summary><c>lpstat -d</c>: the system default destination.</summary>
    public static IReadOnlyList<string> DefaultDestinationArguments { get; } = ["-d"];

    /// <summary>
    /// The arguments for one <c>lp</c> submission. The options are what the in-app print dialog
    /// collected; missing pages are not an option at all, and copies are deliberately not passed
    /// here (the service submits the file once per copy — measured: <c>lp -n 3</c> was ignored by
    /// the CUPS-PDF queue).
    /// </summary>
    public static IReadOnlyList<string> BuildPrintArguments(
        string printerName,
        PrintPageRange pages,
        PrinterPreferences preferences,
        string? documentName,
        string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(printerName);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var arguments = new List<string> { "-d", printerName };

        // These are IPP attribute requests to the queue's filter chain. A real printer driver
        // usually honours them; a pure PDF queue (CUPS-PDF) ignored both in testing.
        if (preferences.Landscape)
        {
            arguments.Add("-o");
            arguments.Add("orientation-requested=4");
        }

        if (!preferences.Color)
        {
            arguments.Add("-o");
            arguments.Add("print-color-mode=monochrome");
        }

        // page-ranges was reliable on CUPS-PDF: pdftopdf drops the pages before the driver sees
        // them. The range is always sent — it is exactly what the dialog showed the reader.
        arguments.Add("-o");
        arguments.Add("page-ranges=" + pages);

        if (!string.IsNullOrWhiteSpace(documentName))
        {
            arguments.Add("-t");
            arguments.Add(documentName);
        }

        // "--" so a snapshot path that begins with a dash is still a file name.
        arguments.Add("--");
        arguments.Add(filePath);

        return arguments;
    }

    /// <summary>The arguments for <c>cancel</c>: just the job id <c>lp</c> reported.</summary>
    public static IReadOnlyList<string> BuildCancelArguments(string jobId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        return [jobId];
    }

    /// <summary>Reads <c>lpstat -e</c>: one destination per line.</summary>
    public static IReadOnlyList<string> ParseDestinations(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var destinations = new List<string>();
        foreach (var line in output.Split('\n'))
        {
            var name = line.Trim();
            if (name.Length > 0)
            {
                destinations.Add(name);
            }
        }

        return destinations;
    }

    /// <summary>
    /// Reads <c>lpstat -d</c>. The C-locale output is either
    /// <c>system default destination: NAME</c> or <c>no system default destination</c>.
    /// </summary>
    public static string? ParseDefaultDestination(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        const string prefix = "system default destination:";

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                var name = line[prefix.Length..].Trim();
                return name.Length == 0 ? null : name;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the job id from <c>lp</c>'s standard output:
    /// <c>request id is AirPDFTest-11 (1 file(s))</c> → <c>AirPDFTest-11</c>.
    /// </summary>
    public static string? ParseRequestId(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        const string marker = "request id is ";
        var index = output.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var rest = output[(index + marker.Length)..].TrimStart();
        var end = rest.IndexOfAny([' ', '\r', '\n', '\t']);
        var id = end < 0 ? rest : rest[..end];
        return id.Length == 0 ? null : id;
    }
}
