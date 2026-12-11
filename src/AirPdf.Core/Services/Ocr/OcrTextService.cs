using AirPdf.Core.Models;

namespace AirPdf.Core.Services.Ocr;

/// <summary>Progress of a document-wide OCR pass.</summary>
public readonly record struct OcrProgress(
    int PageNumber,
    int PageCount,
    int PagesRecognized,
    int PagesSkipped);

/// <summary>
/// Turns rendered pages into text layers with OCR. It renders each page through
/// <see cref="PdfDocumentService"/> (no annotations, background priority), runs the engine,
/// and converts the result to the same <see cref="PdfTextPage"/> shape the PDFium text layer
/// uses, so search, selection and copy need no OCR-specific code.
/// </summary>
/// <remarks>
/// Pages that already have a text layer are skipped by the document-wide pass. The
/// per-page API leaves that decision to the caller, which lets the UI surface a clearer
/// message for a page that already has text. Inference is serialised inside the engine;
/// this service adds one more gate so a second window cannot interleave a render with a
/// dispose.
/// </remarks>
public sealed class OcrTextService : IDisposable
{
    /// <summary>
    /// Raster width used for OCR. An A4 page at 200 DPI is 1654 px, which gives the
    /// detector enough detail for body text without making the render noticeably slower
    /// than the page renders the reader already performs.
    /// </summary>
    public const int RenderWidth = 1654;

    private readonly Func<OcrQuality, IOcrEngine> _engineFactory;
    private readonly IOcrEngine? _fixedEngine;
    private readonly object _gate = new();
    private IOcrEngine? _engine;
    private OcrQuality _quality = OcrQuality.Fast;
    private bool _disposed;

    /// <summary>Uses the embedded tiny model; the high-accuracy model needs a configured factory.</summary>
    public OcrTextService()
        : this(
            quality => quality == OcrQuality.Fast
                ? new SimdPaddleOcrEngine()
                : throw new InvalidOperationException(
                    "The downloadable high-accuracy OCR model is not configured."),
            OcrQuality.Fast)
    {
    }

    /// <summary>Test seam: an externally supplied engine (quality switching is a no-op).</summary>
    public OcrTextService(IOcrEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engineFactory = _ => engine;
        _fixedEngine = engine;
        _engine = engine;
    }

    /// <summary>Creates engines from a caller-supplied quality factory (the app's model cache).</summary>
    public OcrTextService(
        Func<OcrQuality, IOcrEngine> engineFactory,
        OcrQuality quality = OcrQuality.Fast)
    {
        ArgumentNullException.ThrowIfNull(engineFactory);
        _engineFactory = engineFactory;
        _quality = quality;
    }

    /// <summary>
    /// Which PP-OCRv6 model the next page uses. Changing it disposes the current model so the
    /// next pass loads the other one; callers should not switch while a pass is running.
    /// </summary>
    public OcrQuality Quality
    {
        get
        {
            lock (_gate)
            {
                return _quality;
            }
        }
        set
        {
            lock (_gate)
            {
                if (_quality == value || _disposed)
                {
                    return;
                }

                _quality = value;
                if (_fixedEngine is null)
                {
                    _engine?.Dispose();
                    _engine = null;
                }
            }
        }
    }

    /// <summary>False once the service (and its engine) has been disposed.</summary>
    public bool IsAvailable
    {
        get
        {
            lock (_gate)
            {
                return !_disposed && (_engine?.IsAvailable ?? true);
            }
        }
    }

    /// <summary>
    /// Renders one page without annotations and OCRs it. The returned page has normalised
    /// word and character boxes ready to install as the page's text layer.
    /// </summary>
    public async Task<PdfTextPage> RecognizePageAsync(
        PdfDocumentService documents,
        string filePath,
        string? password,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);

        using var bitmap = await documents.RenderPageAsync(
                filePath,
                pageNumber,
                RenderWidth,
                password,
                cancellationToken,
                // The thumbnail lane is the existing background lane: OCR must never delay
                // a page the reader can see. The annotation flag is folded into the render
                // request key, so this request cannot supersede a visible page render.
                PdfRenderPriority.Thumbnail,
                renderAnnotations: false)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        OcrPage result;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _engine ??= _engineFactory(_quality);
            result = _engine.Recognize(bitmap.GetPixelSpan(), bitmap.Width, bitmap.Height, bitmap.RowBytes);
        }

        return OcrTextPageBuilder.Build(pageNumber, result, bitmap.Width, bitmap.Height);
    }

    /// <summary>
    /// OCRs every page that has no text layer yet. Pages are processed in order so the
    /// caller can show progress and surface each page as soon as it is ready.
    /// </summary>
    /// <param name="onPageRecognized">
    /// Called for each finished page before the pass moves on, so the caller can install
    /// the layer immediately instead of holding the whole document's words in memory.
    /// </param>
    public async Task<IReadOnlyList<PdfTextPage>> RecognizeDocumentAsync(
        PdfDocumentService documents,
        string filePath,
        string? password,
        IProgress<OcrProgress>? progress = null,
        Func<PdfTextPage, CancellationToken, Task>? onPageRecognized = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var pageCount = documents.OpenPageCount;
        var recognized = new List<PdfTextPage>();
        var recognizedCount = 0;
        var skippedCount = 0;

        for (var pageNumber = 1; pageNumber <= pageCount; pageNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The PDFium text layer is cheap for an empty page, and an existing OCR page
            // comes back through the same call; either way a page with words is done.
            var existing = await documents.GetTextPageAsync(pageNumber, cancellationToken)
                .ConfigureAwait(false);
            if (existing.Words.Count > 0)
            {
                skippedCount++;
                progress?.Report(new OcrProgress(pageNumber, pageCount, recognizedCount, skippedCount));
                continue;
            }

            var page = await RecognizePageAsync(
                    documents,
                    filePath,
                    password,
                    pageNumber,
                    cancellationToken)
                .ConfigureAwait(false);
            recognized.Add(page);
            recognizedCount++;

            if (onPageRecognized is not null)
            {
                await onPageRecognized(page, cancellationToken).ConfigureAwait(false);
            }

            progress?.Report(new OcrProgress(pageNumber, pageCount, recognizedCount, skippedCount));
        }

        return recognized;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _engine?.Dispose();
            _engine = null;
        }
    }
}
