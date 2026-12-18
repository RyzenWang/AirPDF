using System.Runtime.InteropServices;

namespace AirPdf.Core.Pdfium;

/// <summary>
/// Minimal PDFium bindings. PDFtoImage's own wrapper is <c>internal</c>, so keeping a
/// document handle open — which is what removes the per-page document reparse — means
/// talking to PDFium directly.
/// </summary>
/// <remarks>
/// The native library is the one PDFtoImage already ships for every target:
/// <c>pdfium.dll</c> (win-x86/x64/arm64), <c>libpdfium.so</c> (linux x86/x64/arm/arm64,
/// musl x86/x64/arm64) and <c>libpdfium.dylib</c> (osx-x64/arm64). The P/Invoke
/// declarations below are plain C ABI with no platform-specific code.
/// </remarks>
internal static partial class PdfiumNative
{
    internal const string Library = "pdfium";

    /// <summary><c>FPDF_ANNOT</c>: render annotations.</summary>
    internal const int RenderAnnot = 0x01;

    /// <summary>
    /// Flags used for every page render. Anti-aliasing for text, images and paths stays on
    /// (none of the <c>RENDER_NO_SMOOTH*</c> bits are set), matching PDFtoImage's
    /// <c>PdfAntiAliasing.All</c>. <c>FPDF_LCD_TEXT</c> is deliberately not set: sub-pixel
    /// text is not what the reader has shipped so far, and it is device dependent.
    /// </summary>
    internal const int RenderFlags = RenderAnnot;

    /// <summary><c>FPDFBitmap_BGRA</c>, matching <c>SKColorType.Bgra8888</c>.</summary>
    internal const int BitmapBgra = 4;

    private const uint ErrorSuccess = 0;
    private const uint ErrorFile = 2;
    private const uint ErrorFormat = 3;
    private const uint ErrorPassword = 4;
    private const uint ErrorSecurity = 5;

    private static int _initialized;

    /// <summary>
    /// Initializes the PDFium library once per process. PDFium does not reference-count
    /// this call and <c>FPDF_DestroyLibrary</c> tears down every open document, so nothing
    /// in this app may call destroy while a handle is alive.
    /// </summary>
    internal static void EnsureLibrary()
    {
        if (Interlocked.Exchange(ref _initialized, 1) == 0)
        {
            InitLibrary();
        }
    }

    internal static uint LastError => GetLastError();

    internal static bool IsPasswordError(uint error) => error == ErrorPassword;

    internal static bool IsFormatError(uint error) => error is ErrorFormat or ErrorFile;

    internal static bool IsSecurityError(uint error) => error == ErrorSecurity;

    internal static bool IsSuccess(uint error) => error == ErrorSuccess;

    /// <summary>
    /// <c>unsigned long</c> is 32-bit on Windows and 64-bit on Unix, so it must be
    /// marshalled as <see cref="CULong"/>; using <c>uint</c> would corrupt the struct
    /// layout on Linux and macOS.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FileAccess
    {
        public CULong FileLength;

        /// <summary>Function pointer produced from <see cref="GetBlockCallback"/>.</summary>
        public IntPtr GetBlock;

        public IntPtr Param;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Size
    {
        public float Width;
        public float Height;
    }

    /// <summary>
    /// <c>FS_RECTF</c>: PDFium reports annotation bounds as left/top/right/bottom floats in
    /// page space. Which pair is numerically larger depends on the coordinate system, so
    /// callers min/max them rather than assume an order.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct RectF
    {
        public float Left;
        public float Top;
        public float Right;
        public float Bottom;
    }

    /// <summary>
    /// <c>int (*m_GetBlock)(void* param, unsigned long position, unsigned char* pBuf,
    /// unsigned long size)</c>. Returns 1 when the whole range was read.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int GetBlockCallback(IntPtr param, CULong position, IntPtr buffer, CULong size);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_InitLibrary")]
    private static extern void InitLibrary();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_LoadCustomDocument")]
    internal static extern IntPtr LoadCustomDocument(ref FileAccess fileAccess, IntPtr passwordUtf8);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_CloseDocument")]
    internal static extern void CloseDocument(IntPtr document);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_GetLastError")]
    private static extern uint GetLastError();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_GetPageCount")]
    internal static extern int GetPageCount(IntPtr document);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_GetPageSizeByIndexF")]
    internal static extern int GetPageSizeByIndexF(IntPtr document, int pageIndex, out Size size);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_LoadPage")]
    internal static extern IntPtr LoadPage(IntPtr document, int pageIndex);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_ClosePage")]
    internal static extern void ClosePage(IntPtr page);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFBitmap_CreateEx")]
    internal static extern IntPtr BitmapCreateEx(int width, int height, int format, IntPtr firstScan, int stride);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFBitmap_Destroy")]
    internal static extern void BitmapDestroy(IntPtr bitmap);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFBitmap_FillRect")]
    internal static extern void BitmapFillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_RenderPageBitmap")]
    internal static extern void RenderPageBitmap(
        IntPtr bitmap,
        IntPtr page,
        int startX,
        int startY,
        int sizeX,
        int sizeY,
        int rotate,
        int flags);

    // ---- printing (Windows only) -----------------------------------------------
    // `FPDF_RenderPage` and `FPDF_SetPrintMode` are declared under `#if defined(_WIN32)` in
    // pdfium's public header, so the symbols do not exist in the macOS or Linux payload.
    // Nothing here may be called outside Windows; PdfiumDocument.RenderToDeviceContext is
    // marked [SupportedOSPlatform] for the same reason.

    /// <summary><c>FPDF_PRINTMODE_EMF</c>: record EMF into the device context (the default).</summary>
    internal const int PrintModeEmf = 0;

    /// <summary>
    /// <c>FPDF_PRINTING</c>: render for print, so optional content groups use their print
    /// visibility instead of their screen visibility.
    /// </summary>
    internal const int PrintFlagPrinting = 0x800;

    /// <summary>Flags used for a printed page: print semantics plus annotation appearances.</summary>
    internal const int PrintRenderFlags = PrintFlagPrinting | RenderAnnot;

    /// <summary>Selects the Windows print output mode; returns non-zero on success.</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_SetPrintMode")]
    internal static extern int SetPrintMode(int mode);

    /// <summary>Draws one page into a Windows device context.</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_RenderPage")]
    internal static extern void RenderPageToDc(
        IntPtr dc,
        IntPtr page,
        int startX,
        int startY,
        int sizeX,
        int sizeY,
        int rotate,
        int flags);

    // ---- links -----------------------------------------------------------------

    /// <summary><c>PDFACTION_GOTO</c>: jump to a destination inside this document.</summary>
    internal const uint ActionGoTo = 1;

    /// <summary><c>PDFACTION_URI</c>: open an external URI.</summary>
    internal const uint ActionUri = 3;

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_GetPageWidthF")]
    internal static extern float GetPageWidthF(IntPtr page);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_GetPageHeightF")]
    internal static extern float GetPageHeightF(IntPtr page);

    /// <summary>
    /// The intersection of the page's media and crop boxes in unrotated page space. The
    /// returned rectangle uses PDFium's <c>FS_RECTF</c> field order and is not rotated.
    /// </summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_GetPageBoundingBox")]
    internal static extern int GetPageBoundingBox(IntPtr page, out RectF rect);

    /// <summary>Returns the page's <c>/Rotate</c> in quarter turns (0-3).</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPage_GetRotation")]
    internal static extern int GetPageRotation(IntPtr page);

    /// <summary>Walks the page's links. Returns non-zero when a link was written to
    /// <paramref name="link"/> and <paramref name="startPos"/> was advanced.</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFLink_Enumerate")]
    internal static extern int LinkEnumerate(IntPtr page, ref int startPos, out IntPtr link);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFLink_GetAnnotRect")]
    internal static extern int LinkGetAnnotRect(IntPtr link, out RectF rect);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFLink_GetAction")]
    internal static extern IntPtr LinkGetAction(IntPtr link);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFLink_GetDest")]
    internal static extern IntPtr LinkGetDest(IntPtr document, IntPtr link);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAction_GetType")]
    internal static extern CULong ActionGetType(IntPtr action);

    /// <summary>Writes the URI as a NUL-terminated byte string and returns its length in
    /// bytes, including the terminator. Pass a null buffer to measure first.</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAction_GetURIPath")]
    internal static extern CULong ActionGetUriPath(IntPtr document, IntPtr action, IntPtr buffer, CULong length);

    /// <summary>Zero-based destination page index, or -1 when the destination is not a
    /// page destination.</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFDest_GetDestPageIndex")]
    internal static extern int DestGetPageIndex(IntPtr document, IntPtr destination);

    // ---- document details -------------------------------------------------------

    /// <summary>Returns the PDF version times ten (for example 17 for PDF 1.7).</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_GetFileVersion")]
    internal static extern int GetFileVersion(IntPtr document, out int version);

    /// <summary>
    /// Reads a document-information value as UTF-16LE bytes, including the terminating NUL.
    /// Pass <see cref="IntPtr.Zero"/> as the buffer to measure the required byte length.
    /// </summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDF_GetMetaText")]
    internal static extern CULong GetMetaText(IntPtr document, IntPtr tag, IntPtr buffer, CULong length);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFBookmark_GetFirstChild")]
    internal static extern IntPtr BookmarkGetFirstChild(IntPtr document, IntPtr parent);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFBookmark_GetNextSibling")]
    internal static extern IntPtr BookmarkGetNextSibling(IntPtr document, IntPtr bookmark);

    /// <summary>Reads a bookmark title as UTF-16LE, including its NUL terminator.</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFBookmark_GetTitle")]
    internal static extern CULong BookmarkGetTitle(IntPtr bookmark, IntPtr buffer, CULong length);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFBookmark_GetDest")]
    internal static extern IntPtr BookmarkGetDest(IntPtr document, IntPtr bookmark);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFBookmark_GetAction")]
    internal static extern IntPtr BookmarkGetAction(IntPtr document, IntPtr bookmark);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAction_GetDest")]
    internal static extern IntPtr ActionGetDest(IntPtr document, IntPtr action);

    // ---- text objects (page content) -------------------------------------------------------
    // A FreeText annotation's appearance is generated by PDFium with the standard Latin fonts
    // only, so Chinese text would draw as an empty box. The visible text is therefore written as
    // a page text object with an embedded font instead.

    /// <summary><c>FPDF_FONT_TRUETYPE</c>.</summary>
    internal const int FontTrueType = 2;

    /// <summary>
    /// Appends a page object to the annotation's own appearance stream, so the drawing stays in
    /// the annotation layer instead of becoming page content.
    /// </summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_AppendObject")]
    internal static extern int AnnotAppendObject(IntPtr annot, IntPtr pageObject);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_GetObjectCount")]
    internal static extern int AnnotGetObjectCount(IntPtr annot);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_RemoveObject")]
    internal static extern void AnnotRemoveObject(IntPtr annot, int index);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFAnnot_IsObjectSupportedSubtype")]
    internal static extern int AnnotIsObjectSupportedSubtype(int subtype);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFText_LoadFont")]
    internal static extern IntPtr TextLoadFont(
        IntPtr document,
        IntPtr data,
        uint size,
        int fontType,
        int cid);

    /// <summary>Loads one of the standard 14 fonts, which the file does not need to carry.</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFText_LoadStandardFont")]
    internal static extern IntPtr TextLoadStandardFont(
        IntPtr document,
        [MarshalAs(UnmanagedType.LPStr)] string font);

    /// <summary>The bounding box of a page object in page space; returns nonzero on success.</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPageObj_GetBounds")]
    internal static extern int PageObjGetBounds(
        IntPtr pageObject,
        out float left,
        out float bottom,
        out float right,
        out float top);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPageObj_CreateTextObj")]
    internal static extern IntPtr PageObjCreateTextObj(IntPtr document, IntPtr font, float fontSize);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFText_SetText")]
    internal static extern int TextSetText(IntPtr textObject, [MarshalAs(UnmanagedType.LPWStr)] string text);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPageObj_SetFillColor")]
    internal static extern void PageObjSetFillColor(
        IntPtr pageObject,
        uint red,
        uint green,
        uint blue,
        uint alpha);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPageObj_Transform")]
    internal static extern void PageObjTransform(
        IntPtr pageObject,
        double a,
        double b,
        double c,
        double d,
        double e,
        double f);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "FPDFPageObj_Destroy")]
    internal static extern void PageObjDestroy(IntPtr pageObject);
}
