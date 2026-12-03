using System.Runtime.InteropServices;

namespace AirPdf.Core.Pdfium;

/// <summary>
/// The annotation and save surface of PDFium. Split out of <c>PdfiumNative</c> because it is
/// the only part that mutates a document and writes files, which is worth reading on its own.
/// </summary>
internal static partial class PdfiumNative
{
    /// <summary>Highlight annotation, as numbered by the PDFium public API.</summary>
    internal const int AnnotHighlight = 9;

    internal const int AnnotUnderline = 10;

    internal const int AnnotSquiggly = 11;

    internal const int AnnotStrikeOut = 12;

    /// <summary>Sticky-note annotation.</summary>
    internal const int AnnotText = 1;

    /// <summary>Free-text annotation drawn directly on the page.</summary>
    internal const int AnnotFreeText = 3;

    /// <summary>
    /// A stamp for text annotations: only stamp and ink annotations accept appearance page
    /// objects, and drawing the words ourselves is the only way to render any script.
    /// </summary>
    internal const int AnnotStamp = 13;

    /// <summary>Freehand ink annotation.</summary>
    internal const int AnnotInk = 15;

    /// <summary>
    /// Colour slots on an annotation. A highlight keeps its colour in <c>/C</c>, which is the
    /// stroke slot; the fill slot is set as well so viewers that prefer <c>/IC</c> agree.
    /// </summary>
    internal const int AnnotColorStroke = 0;

    internal const int AnnotColorFill = 1;

    /// <summary>Print flag, so a highlight survives printing like any other markup.</summary>
    internal const int AnnotFlagPrint = 4;

    /// <summary>Hidden: neither displayed nor printed.</summary>
    internal const int AnnotFlagHidden = 2;

    /// <summary>NoView: not displayed on screen, but still printed.</summary>
    internal const int AnnotFlagNoView = 32;

    /// <summary>Write a complete new file instead of appending to the original.</summary>
    internal const uint SaveNoIncremental = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct FsPointF
    {
        public float X;
        public float Y;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct FsRectF
    {
        public float Left;
        public float Top;
        public float Right;
        public float Bottom;
    }

    /// <summary>One quad: upper-left, upper-right, lower-left, lower-right, in page space.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FsQuadPointsF
    {
        public float X1;
        public float Y1;
        public float X2;
        public float Y2;
        public float X3;
        public float Y3;
        public float X4;
        public float Y4;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FpdfFileWrite
    {
        public int Version;
        public IntPtr WriteBlock;
    }

    /// <summary>
    /// PDFium's writer structure plus the managed stream behind it. <c>Base</c> must stay the
    /// first field: PDFium hands the same pointer back to the callback, and the stream handle is
    /// read from the offset just past the structure.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FileWriteContext
    {
        public FpdfFileWrite Base;
        public IntPtr Stream;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int FileWriteDelegate(IntPtr context, IntPtr data, uint size);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPage_CreateAnnot")]
    internal static extern IntPtr PageCreateAnnot(IntPtr page, int subtype);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPage_GetAnnotCount")]
    internal static extern int PageGetAnnotCount(IntPtr page);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPage_GetAnnot")]
    internal static extern IntPtr PageGetAnnot(IntPtr page, int index);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPage_CloseAnnot")]
    internal static extern int PageCloseAnnot(IntPtr annot);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_GetColor")]
    internal static extern int AnnotGetColor(
        IntPtr annot,
        int colorType,
        out uint red,
        out uint green,
        out uint blue,
        out uint alpha);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_CountAttachmentPoints")]
    internal static extern UIntPtr AnnotCountAttachmentPoints(IntPtr annot);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_GetAttachmentPoints")]
    internal static extern int AnnotGetAttachmentPoints(IntPtr annot, UIntPtr quadIndex, out FsQuadPointsF quadPoints);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_GetRect")]
    internal static extern int AnnotGetRect(IntPtr annot, out FsRectF rect);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPage_RemoveAnnot")]
    internal static extern int PageRemoveAnnot(IntPtr page, int index);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_GetSubtype")]
    internal static extern int AnnotGetSubtype(IntPtr annot);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_SetRect")]
    internal static extern int AnnotSetRect(IntPtr annot, ref FsRectF rect);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_SetColor")]
    internal static extern int AnnotSetColor(IntPtr annot, int colorType, uint red, uint green, uint blue, uint alpha);

    // FPDFAnnot_SetFontColor is deliberately not bound: its FPDF_COLOR argument is not the
    // (r, g, b, a) shape this file would have declared, and calling it through a wrong signature
    // faults inside PDFium. A FreeText annotation carries its glyph colour in /DA anyway, which
    // WriteFreeTextAppearance writes, so nothing needs it.

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_SetFlags")]
    internal static extern int AnnotSetFlags(IntPtr annot, int flags);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_GetFlags")]
    internal static extern int AnnotGetFlags(IntPtr annot);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_AppendAttachmentPoints")]
    internal static extern int AnnotAppendAttachmentPoints(IntPtr annot, ref FsQuadPointsF quadPoints);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_AddInkStroke")]
    internal static extern int AnnotAddInkStroke(IntPtr annot, [In] FsPointF[] points, UIntPtr pointCount);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_GetInkListCount")]
    internal static extern UIntPtr AnnotGetInkListCount(IntPtr annot);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_GetInkListPath")]
    internal static extern uint AnnotGetInkListPath(IntPtr annot, UIntPtr pathIndex, [Out] FsPointF[]? buffer, uint length);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_SetBorder")]
    internal static extern int AnnotSetBorder(IntPtr annot, float horizontalRadius, float verticalRadius, float borderWidth);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_GetBorder")]
    internal static extern int AnnotGetBorder(IntPtr annot, out float horizontalRadius, out float verticalRadius, out float borderWidth);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_SetStringValue")]
    internal static extern int AnnotSetStringValue(
        IntPtr annot,
        [MarshalAs(UnmanagedType.LPStr)] string key,
        [MarshalAs(UnmanagedType.LPWStr)] string value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_GetStringValue")]
    internal static extern uint AnnotGetStringValue(
        IntPtr annot,
        [MarshalAs(UnmanagedType.LPStr)] string key,
        [Out] byte[]? buffer,
        uint length);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_SaveAsCopy")]
    internal static extern int SaveAsCopy(IntPtr document, ref FpdfFileWrite writer, uint flags);
}
