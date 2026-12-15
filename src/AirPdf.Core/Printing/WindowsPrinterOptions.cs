using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AirPdf.Core.Printing;

/// <summary>The choices the in-app print dialog offers, in the terms a DEVMODE uses.</summary>
/// <param name="Copies">Copies to print; the driver duplicates the job.</param>
/// <param name="Landscape">True for landscape paper orientation.</param>
/// <param name="Color">False to ask the driver for monochrome output.</param>
public sealed record PrinterPreferences(int Copies, bool Landscape, bool Color);

/// <summary>
/// Reads a printer's default DEVMODE and writes the reader's choices back into it.
/// </summary>
/// <remarks>
/// The in-app print dialog needs the same DEVMODE the native dialog would have produced, or
/// <see cref="WindowsPrintJob"/> has nothing to hand to <c>CreateDC</c>. <c>DocumentProperties</c>
/// is the supported way to get one and to let the driver validate edits: the changed block goes
/// in as DM_IN_BUFFER and the driver's answer comes back as DM_OUT_BUFFER, so fields it does not
/// support are dropped instead of being forced on it.
///
/// The offsets below are the printer part of DEVMODEW. The structure is fixed-size arrays and
/// integers only, so the offsets are the same on x86 and x64: dmDeviceName[32] (64 bytes),
/// dmSpecVersion, dmDriverVersion, dmSize (68), dmDriverExtra (70), dmFields (72), then the
/// printer union at 76.
/// </remarks>
[SupportedOSPlatform("windows")]
public static class WindowsPrinterOptions
{
    private const int DmFieldsOffset = 72;
    private const int DmOrientationOffset = 76;
    private const int DmCopiesOffset = 86;
    private const int DmColorOffset = 92;

    private const uint DmOutBuffer = 2;
    private const uint DmInBuffer = 8;

    private const uint DmOrientation = 0x00000001;
    private const uint DmCopies = 0x00000100;
    private const uint DmColor = 0x00000800;

    private const short DmOrientPortrait = 1;
    private const short DmOrientLandscape = 2;
    private const short DmColorColor = 1;
    private const short DmColorMonochrome = 2;

    /// <summary>
    /// The printer's default DEVMODE as a byte array (<c>dmSize + dmDriverExtra</c> bytes), or
    /// null when the driver does not answer.
    /// </summary>
    public static byte[]? GetDefaultDevMode(string printerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(printerName);

        var size = DocumentProperties(IntPtr.Zero, IntPtr.Zero, printerName, IntPtr.Zero, IntPtr.Zero, 0);
        if (size <= 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var result = DocumentProperties(IntPtr.Zero, IntPtr.Zero, printerName, buffer, IntPtr.Zero, DmOutBuffer);
            if (result < 0)
            {
                return null;
            }

            var bytes = new byte[size];
            Marshal.Copy(buffer, bytes, 0, size);
            return bytes;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// What the dialog should show when it opens: the printer's own defaults read out of its
    /// DEVMODE. A block that does not say gives portrait, colour and one copy.
    /// </summary>
    public static PrinterPreferences ReadPreferences(byte[]? devMode)
    {
        if (devMode is null || devMode.Length < 96)
        {
            return new PrinterPreferences(1, false, true);
        }

        var fields = BitConverter.ToUInt32(devMode, DmFieldsOffset);

        var copies = (fields & DmCopies) != 0
            ? Math.Clamp((int)BitConverter.ToInt16(devMode, DmCopiesOffset), 1, 999)
            : 1;

        var landscape = (fields & DmOrientation) != 0 &&
                        BitConverter.ToInt16(devMode, DmOrientationOffset) == DmOrientLandscape;

        var color = (fields & DmColor) == 0 ||
                    BitConverter.ToInt16(devMode, DmColorOffset) != DmColorMonochrome;

        return new PrinterPreferences(copies, landscape, color);
    }

    /// <summary>
    /// Builds a ticket for <paramref name="printerName"/> with the reader's choices applied.
    /// The driver gets the last word: the merged block is what it returns, not what we sent.
    /// </summary>
    public static WindowsPrintTicket CreateTicket(
        string printerName,
        byte[]? baseDevMode,
        PrinterPreferences preferences)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(printerName);
        ArgumentNullException.ThrowIfNull(preferences);

        var source = baseDevMode ?? GetDefaultDevMode(printerName);
        if (source is null || source.Length < 96)
        {
            // No DEVMODE means the driver will not take edits from us; the printer's own
            // defaults are still a valid ticket, just without the chosen options.
            return WindowsPrintTicket.ForPrinter(printerName);
        }

        var size = source.Length;
        var input = Marshal.AllocHGlobal(size);
        var output = Marshal.AllocHGlobal(size);

        try
        {
            Marshal.Copy(source, 0, input, size);

            var fields = (uint)Marshal.ReadInt32(input, DmFieldsOffset);
            fields |= DmCopies | DmOrientation | DmColor;
            Marshal.WriteInt32(input, DmFieldsOffset, unchecked((int)fields));

            Marshal.WriteInt16(input, DmCopiesOffset, (short)Math.Clamp(preferences.Copies, 1, 999));
            Marshal.WriteInt16(
                input,
                DmOrientationOffset,
                preferences.Landscape ? DmOrientLandscape : DmOrientPortrait);
            Marshal.WriteInt16(
                input,
                DmColorOffset,
                preferences.Color ? DmColorColor : DmColorMonochrome);

            var merged = DocumentProperties(
                IntPtr.Zero,
                IntPtr.Zero,
                printerName,
                output,
                input,
                DmInBuffer | DmOutBuffer);

            if (merged < 0)
            {
                // The driver refused the edit. Fall back to the ticket we were given rather than
                // dropping the reader's print entirely.
                return new WindowsPrintTicket { Device = printerName, DevMode = source };
            }

            var bytes = new byte[size];
            Marshal.Copy(output, bytes, 0, size);
            return new WindowsPrintTicket { Device = printerName, DevMode = bytes };
        }
        finally
        {
            Marshal.FreeHGlobal(input);
            Marshal.FreeHGlobal(output);
        }
    }

    [DllImport("winspool.drv", EntryPoint = "DocumentPropertiesW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int DocumentProperties(
        IntPtr hwnd,
        IntPtr hPrinter,
        string deviceName,
        IntPtr devModeOut,
        IntPtr devModeIn,
        uint mode);
}
