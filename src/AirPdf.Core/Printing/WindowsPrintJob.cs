using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AirPdf.Core.Pdfium;
using AirPdf.Core.Services;

namespace AirPdf.Core.Printing;

/// <summary>
/// One Windows print job: a printer device context with a document open on it.
/// </summary>
/// <remarks>
/// GDI requires <c>StartDoc</c>, every <c>StartPage</c>/<c>EndPage</c> pair, and <c>EndDoc</c>
/// to run on the same thread, which is why the job is a plain synchronous object and the
/// service runs it on one thread. A job that is disposed without <see cref="Complete"/> is
/// aborted, so a cancelled or failed print leaves nothing sitting in the spooler.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsPrintJob : IDisposable
{
    private const int HorzRes = 8;
    private const int VertRes = 10;
    private const int LogPixelsX = 88;
    private const int LogPixelsY = 90;

    /// <summary><c>ERROR_CANCELLED</c>: the user closed a prompt the driver showed.</summary>
    private const int ErrorCancelled = 1223;

    private readonly IntPtr _devMode;
    private bool _documentStarted;
    private bool _pageStarted;
    private bool _completed;
    private bool _disposed;

    private WindowsPrintJob(IntPtr dc, IntPtr devMode)
    {
        DeviceContext = dc;
        _devMode = devMode;

        DpiX = GetDeviceCaps(dc, LogPixelsX);
        DpiY = GetDeviceCaps(dc, LogPixelsY);
        PrintableWidthPx = GetDeviceCaps(dc, HorzRes);
        PrintableHeightPx = GetDeviceCaps(dc, VertRes);

        if (DpiX <= 0 || DpiY <= 0 || PrintableWidthPx <= 0 || PrintableHeightPx <= 0)
        {
            throw new PrintException(
                "GetDeviceCaps",
                "The printer did not report a usable resolution or printable area.");
        }
    }

    /// <summary>The printer's device context. Only valid on the thread that created the job.</summary>
    public IntPtr DeviceContext { get; }

    public int DpiX { get; }

    public int DpiY { get; }

    /// <summary>Width of the printable area in device pixels (inside the hardware margins).</summary>
    public int PrintableWidthPx { get; }

    /// <summary>Height of the printable area in device pixels (inside the hardware margins).</summary>
    public int PrintableHeightPx { get; }

    /// <summary>
    /// Turns a failed GDI call into the exception the caller should see.
    /// </summary>
    /// <remarks>
    /// <c>ERROR_CANCELLED</c> is not a failure. Microsoft Print to PDF, and drivers that use a
    /// "print to file" port, show their own "Save Print Output As" dialog inside <c>StartDoc</c>;
    /// closing that dialog makes <c>StartDoc</c> return 0 and sets this error. Reporting it as
    /// a print failure put an error dialog on top of a reader who simply changed their mind.
    /// </remarks>
    internal static Exception Failure(string operation, int error) =>
        error == ErrorCancelled
            ? new OperationCanceledException($"{operation} was cancelled in the printer's dialog.")
            : new PrintException(operation, error);

    private static Exception Failure(string operation) =>
        Failure(operation, Marshal.GetLastWin32Error());

    /// <summary>Opens the printer and starts a document named <paramref name="documentName"/>.</summary>
    public static WindowsPrintJob Start(WindowsPrintTicket ticket, string documentName)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentException.ThrowIfNullOrWhiteSpace(ticket.Device);

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows printing needs Windows.");
        }

        var devMode = ticket.DevMode is { Length: > 0 } devModeBytes
            ? CopyToUnmanaged(devModeBytes)
            : IntPtr.Zero;

        var dc = CreateDC(
            NullIfEmpty(ticket.Driver),
            ticket.Device,
            NullIfEmpty(ticket.Port),
            devMode);

        if (dc == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            if (devMode != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(devMode);
            }

            throw Failure("CreateDC", error);
        }

        WindowsPrintJob? job = null;
        try
        {
            job = new WindowsPrintJob(dc, devMode);
            job.StartDocument(ticket, documentName);
            return job;
        }
        catch
        {
            if (job is not null)
            {
                job.Dispose();
            }
            else
            {
                // The constructor rejected the device context, so it never took ownership.
                _ = DeleteDC(dc);
                if (devMode != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(devMode);
                }
            }

            throw;
        }
    }

    /// <summary>
    /// Reads the printer's resolution and printable area without starting a job. Used to build
    /// a page preview and to fail early when a queue exists but cannot be opened.
    /// </summary>
    public static PrintCapabilities Describe(WindowsPrintTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentException.ThrowIfNullOrWhiteSpace(ticket.Device);

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows printing needs Windows.");
        }

        var devMode = ticket.DevMode is { Length: > 0 } bytes ? CopyToUnmanaged(bytes) : IntPtr.Zero;
        var dc = CreateDC(NullIfEmpty(ticket.Driver), ticket.Device, NullIfEmpty(ticket.Port), devMode);

        try
        {
            if (dc == IntPtr.Zero)
            {
            throw Failure("CreateDC");
            }

            var dpiX = GetDeviceCaps(dc, LogPixelsX);
            var dpiY = GetDeviceCaps(dc, LogPixelsY);
            var width = GetDeviceCaps(dc, HorzRes);
            var height = GetDeviceCaps(dc, VertRes);

            if (dpiX <= 0 || dpiY <= 0 || width <= 0 || height <= 0)
            {
                throw new PrintException(
                    "GetDeviceCaps",
                    "The printer did not report a usable resolution or printable area.");
            }

            return new PrintCapabilities(ticket.Device, dpiX, dpiY, width, height);
        }
        finally
        {
            if (dc != IntPtr.Zero)
            {
                DeleteDC(dc);
            }

            if (devMode != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(devMode);
            }
        }
    }

    /// <summary>
    /// Draws one page. Takes the process-wide PDFium gate around the native render only, so a
    /// long job yields between pages instead of freezing the reader.
    /// </summary>
    public void DrawPage(
        PdfiumDocument document,
        int pageNumber,
        PrintPagePlacement placement,
        bool renderAnnotations = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_documentStarted || _completed)
        {
            throw new InvalidOperationException("The print job is not accepting pages.");
        }

        if (StartPage(DeviceContext) <= 0)
        {
            throw Failure("StartPage");
        }

        _pageStarted = true;
        try
        {
            var gate = PdfNativeGate.Shared;
            gate.Wait();
            try
            {
                document.RenderToDeviceContext(DeviceContext, pageNumber, placement, renderAnnotations);
            }
            finally
            {
                gate.Release();
            }
        }
        catch
        {
            EndPageQuietly();
            throw;
        }

        if (EndPage(DeviceContext) <= 0)
        {
            _pageStarted = false;
            throw Failure("EndPage");
        }

        _pageStarted = false;
    }

    /// <summary>Closes the document, which is what actually hands the job to the spooler.</summary>
    public void Complete()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_completed)
        {
            return;
        }

        EndPageQuietly();

        if (_documentStarted)
        {
            _documentStarted = false;
            if (EndDoc(DeviceContext) <= 0)
            {
                throw Failure("EndDoc");
            }
        }

        _completed = true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            if (!_completed)
            {
                EndPageQuietly();

                if (_documentStarted)
                {
                    _documentStarted = false;

                    // AbortDoc is the documented way to drop a job the driver already accepted;
                    // without it a cancelled print would still come out of the printer.
                    _ = AbortDoc(DeviceContext);
                }
            }
        }
        finally
        {
            if (DeviceContext != IntPtr.Zero)
            {
                _ = DeleteDC(DeviceContext);
            }

            if (_devMode != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_devMode);
            }
        }
    }

    private void StartDocument(WindowsPrintTicket ticket, string documentName)
    {
        var info = new DocInfo
        {
            Size = Marshal.SizeOf<DocInfo>(),
            DocumentName = documentName,
            OutputFile = ticket.OutputFile
        };

        if (StartDoc(DeviceContext, ref info) <= 0)
        {
            throw Failure("StartDoc");
        }

        _documentStarted = true;
    }

    /// <summary>Ends a page whose StartPage succeeded, ignoring the result.</summary>
    private void EndPageQuietly()
    {
        if (!_pageStarted)
        {
            return;
        }

        _pageStarted = false;
        _ = EndPage(DeviceContext);
    }

    private static IntPtr CopyToUnmanaged(byte[] bytes)
    {
        var pointer = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
        return pointer;
    }

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrEmpty(value) ? null : value;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfo
    {
        public int Size;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? DocumentName;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? OutputFile;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? DataType;

        public uint Type;
    }

    [DllImport("gdi32.dll", EntryPoint = "CreateDCW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDC(string? driver, string device, string? port, IntPtr devMode);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr dc, int index);

    [DllImport("gdi32.dll", EntryPoint = "StartDocW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int StartDoc(IntPtr dc, ref DocInfo info);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int StartPage(IntPtr dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int EndPage(IntPtr dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int EndDoc(IntPtr dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int AbortDoc(IntPtr dc);
}
