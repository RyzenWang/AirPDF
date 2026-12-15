namespace AirPdf.Core.Printing;

/// <summary>
/// A print job failed. The Win32 error is kept because "printing failed" alone tells neither
/// the reader nor a bug report anything useful.
/// </summary>
public sealed class PrintException : Exception
{
    public PrintException(string operation, int win32Error)
        : base($"{operation} failed (Win32 error {win32Error}).")
    {
        Operation = operation;
        Win32Error = win32Error;
    }

    public PrintException(string operation, string message)
        : base(message)
    {
        Operation = operation;
        Win32Error = 0;
    }

    /// <summary>The GDI or spooler call that failed, for example <c>StartDoc</c>.</summary>
    public string Operation { get; }

    /// <summary>
    /// <see cref="System.Runtime.InteropServices.Marshal.GetLastWin32Error"/> at the point of
    /// failure, or 0 when the failure was not a Win32 error.
    /// </summary>
    public int Win32Error { get; }
}
