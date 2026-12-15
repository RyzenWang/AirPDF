using System.Diagnostics;
using System.Text;

namespace AirPdf.Core.Printing.Cups;

/// <summary>The exit code and captured text of one CUPS command-line tool.</summary>
public sealed record PrintProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Succeeded => ExitCode == 0;
}

/// <summary>
/// Runs the CUPS command-line tools. An interface so argument building and result handling can
/// be tested without CUPS installed; the real implementation starts a process with an argument
/// list and no shell.
/// </summary>
public interface IPrintProcessRunner
{
    /// <summary>Whether an executable can be found (on PATH, or by absolute path).</summary>
    bool Exists(string fileName);

    PrintProcessResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default);
}

/// <summary>Starts the CUPS tools with <see cref="Process"/>.</summary>
public sealed class SystemPrintProcessRunner : IPrintProcessRunner
{
    public bool Exists(string fileName)
    {
        if (Path.IsPathRooted(fileName))
        {
            return File.Exists(fileName);
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(directory, fileName)))
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
            }
            catch (IOException)
            {
            }
        }

        return false;
    }

    public PrintProcessResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);

        var info = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        // CUPS translates its messages; the parser expects the C-locale wording.
        info.Environment["LC_ALL"] = "C";
        info.Environment["LANG"] = "C";

        using var process = Process.Start(info)
            ?? throw new PrintException(fileName, $"Could not start {fileName}.");

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // The process already exited.
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        });

        process.WaitForExit();

        var output = stdout.GetAwaiter().GetResult();
        var error = stderr.GetAwaiter().GetResult();

        cancellationToken.ThrowIfCancellationRequested();
        return new PrintProcessResult(process.ExitCode, output, error);
    }
}
