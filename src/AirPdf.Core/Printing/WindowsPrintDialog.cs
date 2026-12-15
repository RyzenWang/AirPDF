using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AirPdf.Core.Printing;

/// <summary>What the reader chose in the Windows print dialog.</summary>
/// <param name="Ticket">Printer and DEVMODE to open.</param>
/// <param name="Pages">The page ranges the dialog returned.</param>
public sealed record WindowsPrintSelection(WindowsPrintTicket Ticket, PrintPageRange Pages);

/// <summary>
/// The native Windows print dialog.
/// </summary>
/// <remarks>
/// The native dialog is used instead of an Avalonia one on purpose: paper size, orientation,
/// duplex, copies, collation, paper trays and every driver-specific feature are edited by the
/// driver's own UI and come back in the DEVMODE. Rebuilding that in XAML would be a large
/// amount of work that still gets the driver's features wrong.
///
/// On Windows 11 22H2 and later a non-elevated process gets the out-of-process "unified"
/// print dialog, whose preview pane cannot be filled by a Win32 application and says so. That
/// is a Windows behaviour, not a defect here; an in-app preview would have to be drawn by the
/// reader itself in a later milestone.
///
/// The dialog needs COM initialized on the calling thread and a real window handle as owner,
/// which the app supplies from Avalonia's platform handle.
/// </remarks>
[SupportedOSPlatform("windows")]
public static class WindowsPrintDialog
{
    private const uint PdReturnDc = 0x00000100;
    private const uint PdUseDevModeCopiesAndCollate = 0x00040000;
    private const uint PdNoSelection = 0x00000004;
    private const uint PdNoCurrentPage = 0x00800000;
    private const uint PdDisablePrintToFile = 0x00080000;

    private const uint ResultPrint = 1;

    private const uint CoInitApartmentThreaded = 0x2;

    /// <summary><c>START_PAGE_GENERAL</c>: open on the General page.</summary>
    internal const uint StartPageGeneral = 0xFFFFFFFF;

    /// <summary>
    /// Shows the dialog owned by <paramref name="ownerWindow"/>. Returns null when the reader
    /// cancelled.
    /// </summary>
    /// <param name="ownerWindow">The window handle the dialog should be modal to.</param>
    /// <param name="pageCount">Page count of the open document.</param>
    /// <param name="initialPages">Range the dialog opens with; everything when null.</param>
    public static WindowsPrintSelection? Show(
        IntPtr ownerWindow,
        int pageCount,
        PrintPageRange? initialPages = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageCount, 1);

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("The Windows print dialog needs Windows.");
        }

        var comInitialized = InitializeCom();

        var ranges = initialPages is { Count: > 0 } ? initialPages : PrintPageRange.All(pageCount);
        var runs = Compress(ranges);
        var maxRanges = Math.Max(1, runs.Count);
        var rangeBuffer = Marshal.AllocHGlobal(maxRanges * Marshal.SizeOf<PrintPageRange32>());

        try
        {
            for (var index = 0; index < runs.Count; index++)
            {
                var range = new PrintPageRange32
                {
                    FromPage = (uint)runs[index].From,
                    ToPage = (uint)runs[index].To
                };
                Marshal.StructureToPtr(range, IntPtr.Add(rangeBuffer, index * Marshal.SizeOf<PrintPageRange32>()), false);
            }

            var dialog = CreateDialog(ownerWindow, pageCount, runs.Count, maxRanges, rangeBuffer);

            var hr = PrintDlgExW(ref dialog);

            try
            {
                if (hr < 0)
                {
                    throw new PrintException("PrintDlgEx", $"The print dialog failed (HRESULT 0x{hr:X8}).");
                }

                if (dialog.ResultAction != ResultPrint)
                {
                    return null;
                }

                var ticket = BuildTicket(dialog);
                var pages = ReadPages(dialog, pageCount);
                return new WindowsPrintSelection(ticket, pages);
            }
            finally
            {
                FreeDialogHandles(dialog);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(rangeBuffer);

            if (comInitialized)
            {
                CoUninitialize();
            }
        }
    }

    /// <summary>
    /// Fills in the PRINTDLGEX block. Internal so a test can read the fields back: see
    /// <see cref="StartPageGeneral"/> for why that particular field is not allowed to be zero.
    /// </summary>
    internal static PrintDlgEx CreateDialog(
        IntPtr ownerWindow,
        int pageCount,
        int runCount,
        int maxRanges,
        IntPtr rangeBuffer) =>
        new()
        {
            Size = Marshal.SizeOf<PrintDlgEx>(),
            Owner = ownerWindow,
            Flags = PdReturnDc | PdUseDevModeCopiesAndCollate | PdNoSelection |
                    PdNoCurrentPage | PdDisablePrintToFile,
            PageRangeCount = (uint)runCount,
            MaxPageRanges = (uint)maxRanges,
            PageRanges = rangeBuffer,
            MinPage = 1,
            MaxPage = (uint)pageCount,
            Copies = 1,

            // START_PAGE_GENERAL, not 0. nStartPage is either START_PAGE_GENERAL or a zero-based
            // index into the app-supplied property pages in lphPropertyPages — and this dialog
            // adds none. Left at its default of 0, PrintDlgEx returned E_INVALIDARG
            // (0x80070057) without ever showing a window. That was the first defect a real
            // click through the dialog found.
            StartPage = StartPageGeneral
        };

    private static WindowsPrintTicket BuildTicket(PrintDlgEx dialog)
    {
        var driver = string.Empty;
        var device = string.Empty;
        var port = string.Empty;

        if (dialog.DevNames != IntPtr.Zero)
        {
            // The dialog returns an HGLOBAL, not a pointer: GlobalLock is what turns the handle
            // into something readable. The two values are not the same (measured), and reading
            // through the handle itself either faults or reads garbage.
            var names = GlobalLock(dialog.DevNames);
            try
            {
                if (names != IntPtr.Zero)
                {
                    // DEVNAMES holds character offsets into the block, followed by the driver,
                    // device and port strings.
                    var driverOffset = (ushort)Marshal.ReadInt16(names, 0);
                    var deviceOffset = (ushort)Marshal.ReadInt16(names, 2);
                    var portOffset = (ushort)Marshal.ReadInt16(names, 4);

                    driver = ReadWideString(names, driverOffset);
                    device = ReadWideString(names, deviceOffset);
                    port = ReadWideString(names, portOffset);
                }
            }
            finally
            {
                _ = GlobalUnlock(dialog.DevNames);
            }
        }

        if (device.Length == 0)
        {
            throw new PrintException("PrintDlgEx", "The dialog did not return a printer.");
        }

        return new WindowsPrintTicket
        {
            Driver = driver,
            Device = device,
            Port = port,
            DevMode = CopyDevMode(dialog.DevMode)
        };
    }

    private static PrintPageRange ReadPages(PrintDlgEx dialog, int pageCount)
    {
        if (dialog.PageRanges == IntPtr.Zero || dialog.PageRangeCount == 0)
        {
            return PrintPageRange.All(pageCount);
        }

        var builder = new System.Text.StringBuilder();
        var stride = Marshal.SizeOf<PrintPageRange32>();

        for (var index = 0; index < dialog.PageRangeCount; index++)
        {
            var range = Marshal.PtrToStructure<PrintPageRange32>(
                IntPtr.Add(dialog.PageRanges, index * stride));

            if (range.FromPage < 1 || range.FromPage > range.ToPage || range.ToPage > pageCount)
            {
                continue;
            }

            if (builder.Length > 0)
            {
                builder.Append(',');
            }

            builder.Append(range.FromPage);

            if (range.ToPage != range.FromPage)
            {
                builder.Append('-').Append(range.ToPage);
            }
        }

        return builder.Length == 0
            ? PrintPageRange.All(pageCount)
            : PrintPageRange.Parse(builder.ToString(), pageCount);
    }

    /// <summary>
    /// Copies the DEVMODE block. The dialog's block is a global allocation sized
    /// <c>dmSize + dmDriverExtra</c>, not the size of the DEVMODEW struct.
    /// </summary>
    private static byte[]? CopyDevMode(IntPtr devMode)
    {
        if (devMode == IntPtr.Zero)
        {
            return null;
        }

        // An HGLOBAL, like DEVNAMES: lock it before reading.
        var block = GlobalLock(devMode);
        if (block == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            // DM: dmDeviceName[32] is 64 bytes, then dmSpecVersion, dmDriverVersion, then dmSize.
            var size = Marshal.ReadInt16(block, 68);
            var extra = Marshal.ReadInt16(block, 70);
            var total = size + extra;

            if (total <= 0)
            {
                total = (int)GlobalSize(devMode).ToUInt64();
            }

            if (total <= 0)
            {
                return null;
            }

            var bytes = new byte[total];
            Marshal.Copy(block, bytes, 0, total);
            return bytes;
        }
        finally
        {
            _ = GlobalUnlock(devMode);
        }
    }

    private static void FreeDialogHandles(PrintDlgEx dialog)
    {
        if (dialog.Dc != IntPtr.Zero)
        {
            _ = DeleteDC(dialog.Dc);
        }

        if (dialog.DevMode != IntPtr.Zero)
        {
            _ = GlobalFree(dialog.DevMode);
        }

        if (dialog.DevNames != IntPtr.Zero)
        {
            _ = GlobalFree(dialog.DevNames);
        }
    }

    private static List<(int From, int To)> Compress(PrintPageRange pages)
    {
        var runs = new List<(int From, int To)>();
        var sorted = pages.Pages;

        var from = sorted[0];
        var to = from;

        for (var index = 1; index < sorted.Count; index++)
        {
            var page = sorted[index];
            if (page == to + 1)
            {
                to = page;
                continue;
            }

            runs.Add((from, to));
            from = to = page;
        }

        runs.Add((from, to));
        return runs;
    }

    private static string ReadWideString(IntPtr block, ushort characterOffset) =>
        characterOffset == 0
            ? string.Empty
            : Marshal.PtrToStringUni(IntPtr.Add(block, characterOffset * 2)) ?? string.Empty;

    private static bool InitializeCom()
    {
        var hr = CoInitializeEx(IntPtr.Zero, CoInitApartmentThreaded);

        // S_OK and S_FALSE both mean this thread now holds a COM reference, so exactly one
        // CoUninitialize is owed. RPC_E_CHANGED_MODE means the thread was already initialized
        // with another threading model; the dialog still works, but we owe nothing back.
        return hr >= 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PrintPageRange32
    {
        public uint FromPage;
        public uint ToPage;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PrintDlgEx
    {
        public int Size;
        public IntPtr Owner;
        public IntPtr DevMode;
        public IntPtr DevNames;
        public IntPtr Dc;
        public uint Flags;
        public uint Flags2;
        public uint ExclusionFlags;
        public uint PageRangeCount;
        public uint MaxPageRanges;
        public uint Reserved;
        public IntPtr PageRanges;
        public uint MinPage;
        public uint MaxPage;
        public uint Copies;
        public IntPtr Instance;
        public IntPtr PrintTemplateName;
        public IntPtr Callback;
        public uint PropertyPageCount;
        public IntPtr PropertyPages;
        public uint StartPage;
        public uint ResultAction;
    }

    [DllImport("comdlg32.dll", EntryPoint = "PrintDlgExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int PrintDlgExW(ref PrintDlgEx dialog);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr GlobalSize(IntPtr memory);

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();
}
