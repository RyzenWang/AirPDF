using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AirPdf.Core.Printing;

/// <summary>
/// Enumerates the print queues the spooler knows about.
/// </summary>
/// <remarks>
/// The spooler API is used rather than WMI or the registry because it is the same source the
/// print dialog reads: a queue listed here can be opened with <c>CreateDC</c>, and a queue
/// that cannot print is not listed.
/// </remarks>
[SupportedOSPlatform("windows")]
public static class WindowsPrinterCatalog
{
    private const uint PrinterEnumLocal = 0x00000002;
    private const uint PrinterEnumConnections = 0x00000004;
    private const uint PrinterAttributeDefault = 0x00000004;

    public static IReadOnlyList<PrinterInfo> GetPrinters()
    {
        EnsureWindows();

        var printers = new List<PrinterInfo>();

        // PRINTER_ATTRIBUTE_DEFAULT is not set reliably on current Windows, so the default
        // queue is resolved through its own API and the attribute is only a fallback.
        var defaultName = GetDefaultPrinter();

        var flags = PrinterEnumLocal | PrinterEnumConnections;
        if (!EnumPrinters(flags, null, 2, IntPtr.Zero, 0, out var needed, out _) && needed == 0)
        {
            // ERROR_INSUFFICIENT_BUFFER is the expected result of the sizing call.
            var error = Marshal.GetLastWin32Error();
            if (error != 122)
            {
                throw new PrintException("EnumPrinters", error);
            }
        }

        if (needed == 0)
        {
            return printers;
        }

        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!EnumPrinters(flags, null, 2, buffer, needed, out needed, out var returned))
            {
                throw new PrintException("EnumPrinters", Marshal.GetLastWin32Error());
            }

            var stride = Marshal.SizeOf<PrinterInfo2>();
            for (var index = 0; index < returned; index++)
            {
                var entry = Marshal.PtrToStructure<PrinterInfo2>(IntPtr.Add(buffer, index * stride));
                var name = ReadString(entry.PrinterName);
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                printers.Add(new PrinterInfo(
                    name,
                    ReadString(entry.DriverName) ?? string.Empty,
                    ReadString(entry.PortName) ?? string.Empty,
                    (entry.Attributes & PrinterAttributeDefault) != 0 ||
                    string.Equals(name, defaultName, StringComparison.OrdinalIgnoreCase)));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return printers;
    }

    /// <summary>The queue Windows would print to by default, or null when there is none.</summary>
    public static string? GetDefaultPrinter()
    {
        EnsureWindows();

        uint length = 0;
        _ = GetDefaultPrinter(null, ref length);
        if (length == 0)
        {
            return null;
        }

        var buffer = new char[length];
        return GetDefaultPrinter(buffer, ref length)
            ? new string(buffer, 0, (int)Math.Max(0, length - 1))
            : null;
    }

    /// <summary>
    /// Finds one queue by name, case-insensitively, and falls back to the Windows default.
    /// </summary>
    public static bool TryResolve(string? name, out PrinterInfo printer)
    {
        EnsureWindows();

        printer = null!;
        var printers = GetPrinters();
        if (printers.Count == 0)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            foreach (var candidate in printers)
            {
                if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    printer = candidate;
                    return true;
                }
            }
        }

        foreach (var candidate in printers)
        {
            if (candidate.IsDefault)
            {
                printer = candidate;
                return true;
            }
        }

        printer = printers[0];
        return true;
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Printing through the Windows spooler needs Windows.");
        }
    }

    private static string? ReadString(IntPtr pointer) =>
        pointer == IntPtr.Zero ? null : Marshal.PtrToStringUni(pointer);

    [StructLayout(LayoutKind.Sequential)]
    private struct PrinterInfo2
    {
        public IntPtr ServerName;
        public IntPtr PrinterName;
        public IntPtr ShareName;
        public IntPtr PortName;
        public IntPtr DriverName;
        public IntPtr Comment;
        public IntPtr Location;
        public IntPtr DevMode;
        public IntPtr SepFile;
        public IntPtr PrintProcessor;
        public IntPtr DataType;
        public IntPtr Parameters;
        public IntPtr SecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint Jobs;
        public uint AveragePpm;
    }

    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumPrinters(
        uint flags,
        string? name,
        uint level,
        IntPtr printerEnum,
        uint bufferSize,
        out uint bytesNeeded,
        out uint printersReturned);

    [DllImport("winspool.drv", EntryPoint = "GetDefaultPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDefaultPrinter(char[]? buffer, ref uint bufferSize);
}
