using System.Collections.Concurrent;
using AirPdf.Core.Models;
using AirPdf.Core.Pdfium;
using SkiaSharp;

namespace AirPdf.Core.Services;

/// <summary>
/// Opens PDF documents and renders pages with PDFium.
/// </summary>
/// <remarks>
/// The opened document keeps a PDFium handle for as long as it is displayed, so rendering
/// a page reuses one parsed document instead of reparsing the whole file per page. PDFium
/// is not thread-safe, so every native call is serialized through one process-wide gate.
/// </remarks>
public sealed class PdfDocumentService : IDisposable
{
    // Shared with the print service: one gate for the process, because PDFium is not
    // thread-safe and a print job renders pages from its own document handle.
    private static readonly PdfNativeGate RenderGate = PdfNativeGate.Shared;
    private static readonly RenderPriorityQueue RenderQueue = new();

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private PdfiumDocument? _session;
    private string? _sessionPath;
    private string? _sessionPassword;
    private string? _sessionRecoveryPath;
    private bool _disposed;

    /// <summary>
    /// Text layers produced by OCR, keyed by page. They live beside the PDFium session
    /// instead of inside it: PDFium cannot be given a synthetic text layer, but every text
    /// consumer already reads through <see cref="GetTextPageAsync"/>, so an override there
    /// is enough. The entries are cleared with the session.
    /// </summary>
    private readonly ConcurrentDictionary<int, PdfTextPage> _ocrTextPages = new();

    /// <summary>
    /// When an in-place save cannot replace the original file, the complete saved copy is
    /// kept here (and opened as the resident session) so the edits are not lost. Null when
    /// the last save succeeded or no save has failed.
    /// </summary>
    public string? RecoveryPath { get; private set; }

    public Task<PdfDocumentInfo> OpenAsync(
        string filePath,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);
        return Task.Run(() => OpenCore(fullPath, password, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Reads the optional document-information dictionary and outline through the resident
    /// PDFium handle. Kept separate from <see cref="OpenAsync"/> so it can be loaded only
    /// when the user opens the outline or document-information panel.
    /// </summary>
    public Task<PdfDocumentDetails> GetDetailsAsync(
        string filePath,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);
        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(PdfGatePriority.Background, cancellationToken)
                    .ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var session = _session;
                    if (session is null ||
                        !string.Equals(_sessionPath, fullPath, PathComparison))
                    {
                        throw new PdfDocumentException(
                            PdfFailure.Unknown,
                            "The document is no longer open.");
                    }

                    return session.GetDetails();
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    public Task<SKBitmap> RenderPageAsync(
        string filePath,
        int pageNumber,
        int targetWidth,
        string? password = null,
        CancellationToken cancellationToken = default,
        PdfRenderPriority priority = PdfRenderPriority.Page,
        bool renderAnnotations = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);
        var width = Math.Clamp(targetWidth, 160, 2600);

        // Rendering is CPU bound and must not run on the caller's thread. The priority lane
        // orders renders before they take the native gate, so a visible page is not stuck
        // behind thumbnails queued earlier.
        //
        // The annotation flag is part of the request key: an OCR render of the current page
        // must not supersede (or be superseded by) the visible page render.
        var key = new RenderRequestKey(
            this,
            fullPath,
            pageNumber,
            Thumbnail: priority == PdfRenderPriority.Thumbnail,
            RenderAnnotations: renderAnnotations);

        return RenderQueue.Enqueue(
            priority,
            key,
            cancellationToken,
            token => RenderPageCoreAsync(
                fullPath,
                pageNumber,
                width,
                password,
                priority,
                renderAnnotations,
                token));
    }

    private async Task<SKBitmap> RenderPageCoreAsync(
        string fullPath,
        int pageNumber,
        int width,
        string? password,
        PdfRenderPriority priority,
        bool renderAnnotations,
        CancellationToken cancellationToken)
    {
        // A page the reader can see must get the native gate before queued text/link work.
        // Thumbnails stay background so they never hold up an open document.
        var gatePriority = priority == PdfRenderPriority.Thumbnail
            ? PdfGatePriority.Background
            : PdfGatePriority.Interactive;

        await RenderGate.WaitAsync(gatePriority, cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var session = _session;
            if (session is not null && string.Equals(_sessionPath, fullPath, PathComparison))
            {
                return session.RenderPage(pageNumber, width, renderAnnotations);
            }

            // No resident handle for this file — for example a render that raced a
            // document switch. Render from a short-lived handle instead of failing.
            using var fallback = PdfiumDocument.Open(fullPath, password);
            return fallback.RenderPage(pageNumber, width, renderAnnotations);
        }
        finally
        {
            RenderGate.Release();
        }
    }

    /// <summary>
    /// Returns the link annotations of one page. Links are read from the resident document
    /// when it matches <paramref name="filePath"/>; otherwise an empty list is returned
    /// rather than reopening the file.
    /// </summary>
    public Task<IReadOnlyList<PdfLink>> GetLinksAsync(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var session = _session;
                    if (session is not null && string.Equals(_sessionPath, fullPath, PathComparison))
                    {
                        return session.GetLinks(pageNumber);
                    }

                    return (IReadOnlyList<PdfLink>)[];
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// Adds a highlight to the resident document.
    /// </summary>
    /// <remarks>
    /// Unlike rendering, this cannot fall back to a throwaway handle: a change applied to a copy
    /// that is then discarded would look like it worked and silently do nothing.
    /// </remarks>
    public Task AddHighlightAsync(
        string filePath,
        int pageNumber,
        IReadOnlyList<PdfQuad> quads,
        byte red = 255,
        byte green = 221,
        byte blue = 71,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentNullException.ThrowIfNull(quads);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ResidentSession(fullPath).AddHighlight(pageNumber, quads, red, green, blue);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Adds an underline, strikeout, or squiggly annotation to the resident document.</summary>
    public Task AddTextMarkupAsync(
        string filePath,
        int pageNumber,
        PdfTextMarkupKind kind,
        IReadOnlyList<PdfQuad> quads,
        byte red,
        byte green,
        byte blue,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentNullException.ThrowIfNull(quads);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ResidentSession(fullPath).AddTextMarkup(
                        pageNumber,
                        kind,
                        quads,
                        red,
                        green,
                        blue);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Removes the text markup matching a snapshot, for undo.</summary>
    public Task<bool> RemoveTextMarkupMatchingAsync(
        string filePath,
        PdfTextMarkup markup,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).RemoveTextMarkupMatching(
                        markup.PageNumber,
                        markup);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Annotation count of one page in the resident document.</summary>
    public Task<int> GetAnnotationCountAsync(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).GetAnnotationCount(pageNumber);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// Rotation of one page, read on demand.
    /// </summary>
    /// <remarks>
    /// Deliberately not part of <see cref="PdfDocumentInfo"/>: reading rotation for every page
    /// cost 45 s of a 55 s open on a 9,277-page document. Callers that need it ask for the pages
    /// they are touching, which is at most a handful.
    /// </remarks>
    public Task<int> GetPageRotationAsync(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).GetPageRotation(pageNumber);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// The page's visible box in unrotated PDF user space plus its rotation. Coordinates of
    /// text, links, and annotations all use this box; its origin is not necessarily (0,0).
    /// </summary>
    public Task<PdfPageBox> GetPageGeometryAsync(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).GetPageGeometry(pageNumber);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Subtype of one annotation, 9 for a highlight, for verification.</summary>
    public Task<int> GetAnnotationSubtypeAsync(
        string filePath,
        int pageNumber,
        int index,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).GetAnnotationSubtype(pageNumber, index);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }
    /// <summary>
    /// Removes the highlight whose geometry matches, which is how an added highlight is taken
    /// back without relying on an annotation index that later edits may have shifted.
    /// </summary>
    public Task<bool> RemoveHighlightMatchingAsync(
        string filePath,
        int pageNumber,
        IReadOnlyList<PdfQuad> quads,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).RemoveHighlightMatching(pageNumber, quads);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }
    /// <summary>
    /// Writes the resident document back over the file it was opened from.
    /// </summary>
    /// <remarks>
    /// The file cannot simply be overwritten: PDFium reads through an open stream, and the
    /// replacement needs the handle closed first. The order is therefore: write a temporary file
    /// beside the original, close the session, move the temporary over the original, then reopen
    /// it. If the reopen fails the service is left with no session, which degrades to transient
    /// handles for rendering and refuses edits, rather than crashing.
    /// </remarks>
    public Task SaveInPlaceAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var session = ResidentSession(fullPath);
                    var password = _sessionPassword;
                    var temporary = fullPath + ".airpdf-save";
                    var previousRecovery = _sessionRecoveryPath ?? RecoveryPath;
                    var keepTemporary = false;

                    // Check that the target can be written *before* giving up the session: a save
                    // that is going to fail anyway must not leave the document unusable.
                    AssertWritable(fullPath);

                    try
                    {
                        session.SaveCopy(temporary);

                        _session = null;
                        _sessionPath = null;
                        _sessionPassword = null;
                        _sessionRecoveryPath = null;
                        session.Dispose();

                        File.Move(temporary, fullPath, overwrite: true);

                        _session = PdfiumDocument.Open(fullPath, password);
                        _sessionPath = fullPath;
                        _sessionPassword = password;
                        RecoveryPath = null;
                        TryDeleteFile(previousRecovery);
                    }
                    catch
                    {
                        // The replacement failed. The temporary file is the only copy that has
                        // the reader's edits, so it must never be deleted in this path. Opening
                        // it as the session keeps those edits visible and retryable.
                        if (_session is null && File.Exists(temporary))
                        {
                            keepTemporary = true;
                            var recovery = fullPath + ".airpdf-recovered";

                            try
                            {
                                File.Move(temporary, recovery, overwrite: true);
                                keepTemporary = false;
                                RecoveryPath = recovery;

                                try
                                {
                                    _session = PdfiumDocument.Open(recovery, password);
                                    _sessionPath = fullPath;
                                    _sessionPassword = password;
                                    _sessionRecoveryPath = recovery;
                                }
                                catch
                                {
                                    // The recovery copy remains on disk; fall back below.
                                }
                            }
                            catch
                            {
                                // Keep the temporary file where it is rather than losing it.
                                RecoveryPath = temporary;
                            }
                        }

                        if (_session is null && File.Exists(fullPath))
                        {
                            try
                            {
                                _session = PdfiumDocument.Open(fullPath, password);
                                _sessionPath = fullPath;
                                _sessionPassword = password;
                            }
                            catch
                            {
                                // Left with no session: rendering degrades to transient handles.
                            }
                        }

                        throw;
                    }
                    finally
                    {
                        if (!keepTemporary)
                        {
                            TryDeleteFile(temporary);
                        }
                    }
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    private static void TryDeleteFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // A leftover recovery file must not mask the real result.
        }
    }

    /// <summary>Every highlight on a page, read from the resident document.</summary>
    public Task<IReadOnlyList<PdfHighlight>> GetHighlightsAsync(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var session = ResidentSession(fullPath);
                    var highlights = new List<PdfHighlight>();
                    for (var index = 0; index < session.GetAnnotationCount(pageNumber); index++)
                    {
                        if (session.TryReadHighlight(pageNumber, index) is { } highlight)
                        {
                            highlights.Add(highlight);
                        }
                    }

                    return (IReadOnlyList<PdfHighlight>)highlights;
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }
    /// <summary>Draws ink strokes into the resident document.</summary>
    public Task AddInkAsync(
        string filePath,
        int pageNumber,
        IReadOnlyList<PdfInkStroke> strokes,
        byte red = 32,
        byte green = 33,
        byte blue = 36,
        float width = 1.5f,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentNullException.ThrowIfNull(strokes);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ResidentSession(fullPath).AddInk(pageNumber, strokes, red, green, blue, width);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Every markup annotation on a page, for hit-testing the pointer against.</summary>
    public Task<IReadOnlyList<PdfMarkup>> GetMarkupAsync(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).GetMarkup(pageNumber);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }
    /// <summary>Reads every page's markup in one resident-session pass.</summary>
    public Task<IReadOnlyList<PdfMarkup>> GetAllMarkupAsync(
        string filePath,
        CancellationToken cancellationToken = default) =>
        GetAllMarkupAsync(filePath, progress: null, cancellationToken);

    /// <summary>
    /// Reads every page's markup, reporting small page batches so a very long document can
    /// fill the sidebar while the scan is still running.
    /// </summary>
    public Task<IReadOnlyList<PdfMarkup>> GetAllMarkupAsync(
        string filePath,
        IProgress<IReadOnlyList<PdfMarkup>>? progress,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                var markup = new List<PdfMarkup>();
                var batch = new List<PdfMarkup>();
                var pageCount = 0;

                // Do not hold the annotation gate for the whole document. A 9,000-page PDF
                // used to block rendering, text selection and new annotations behind a single
                // ten-second scan. Taking the gate a page or a small batch at a time lets those
                // higher-priority operations interleave with the background scan.
                for (var pageNumber = 1; pageNumber <= pageCount || pageNumber == 1; pageNumber++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        var session = ResidentSession(fullPath);
                        if (pageCount == 0)
                        {
                            pageCount = session.PageCount;
                        }

                        var pageMarkup = session.GetMarkup(pageNumber);
                        markup.AddRange(pageMarkup);
                        batch.AddRange(pageMarkup);
                    }
                    finally
                    {
                        RenderGate.Release();
                    }

                    if (pageNumber % 64 == 0)
                    {
                        if (batch.Count > 0)
                        {
                            progress?.Report(batch);
                            batch = [];
                        }

                        // Yield to queued renders/edits between batches.
                        await Task.Delay(1, cancellationToken).ConfigureAwait(false);
                    }
                }

                if (batch.Count > 0)
                {
                    progress?.Report(batch);
                }

                return (IReadOnlyList<PdfMarkup>)markup;
            },
            cancellationToken);
    }

    /// <summary>Removes whatever markup is under a page-space point.</summary>
    public Task<IReadOnlyList<PdfMarkup>> RemoveMarkupAtAsync(
        string filePath,
        int pageNumber,
        double x,
        double y,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).RemoveMarkupAt(pageNumber, x, y);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }
    /// <summary>Removes the ink annotation matching the snapshot, for undo.</summary>
    public Task<bool> RemoveInkMatchingAsync(string filePath, PdfInk ink, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var fullPath = NormalizePath(filePath);
        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).RemoveInkMatching(ink.PageNumber, ink);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Removes the sticky note matching the snapshot, for undo.</summary>
    public Task<bool> RemoveNoteMatchingAsync(string filePath, PdfNote note, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var fullPath = NormalizePath(filePath);
        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).RemoveNoteMatching(note.PageNumber, note);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }
    /// <summary>Every ink annotation on a page.</summary>
    public Task<IReadOnlyList<PdfInk>> GetInksAsync(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var session = ResidentSession(fullPath);
                    var inks = new List<PdfInk>();
                    for (var index = 0; index < session.GetAnnotationCount(pageNumber); index++)
                    {
                        if (session.TryReadInk(pageNumber, index) is { } ink)
                        {
                            inks.Add(ink);
                        }
                    }

                    return (IReadOnlyList<PdfInk>)inks;
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Adds a sticky note with text at a page-space point.</summary>
    public Task AddNoteAsync(
        string filePath,
        int pageNumber,
        PdfPoint position,
        string text,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ResidentSession(fullPath).AddNote(pageNumber, position, text ?? string.Empty);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// Adds a free-text annotation in page-space bounds and returns the box it was written in,
    /// which can be taller than the one asked for when the wrapped words need the room.
    /// </summary>
    public Task<PdfQuad> AddFreeTextAsync(
        string filePath,
        int pageNumber,
        PdfQuad bounds,
        string text,
        float fontSize = 12,
        byte red = 0,
        byte green = 0,
        byte blue = 0,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath)
                        .AddFreeText(pageNumber, bounds, text ?? string.Empty, fontSize, red, green, blue);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// Rewrites an existing free-text annotation and returns the box it was written in. Returns null
    /// when the annotation is no longer on the page, which is what a second edit after an undo would look like.
    /// </summary>
    public Task<PdfQuad?> UpdateFreeTextAsync(
        string filePath,
        PdfFreeText existing,
        PdfFreeText updated,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(updated);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).UpdateFreeText(existing.PageNumber, existing, updated);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Every free-text annotation on a page.</summary>
    public Task<IReadOnlyList<PdfFreeText>> GetFreeTextsAsync(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var session = ResidentSession(fullPath);
                    var texts = new List<PdfFreeText>();
                    for (var index = 0; index < session.GetAnnotationCount(pageNumber); index++)
                    {
                        if (session.TryReadFreeText(pageNumber, index) is { } freeText)
                        {
                            texts.Add(freeText);
                        }
                    }

                    return (IReadOnlyList<PdfFreeText>)texts;
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// Shows or hides one free-text annotation on screen without changing its words, so an open
    /// editor does not draw on top of the annotation it is editing.
    /// </summary>
    public Task<bool> SetFreeTextHiddenAsync(
        string filePath,
        PdfFreeText freeText,
        bool hidden,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(freeText);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).SetFreeTextHidden(freeText.PageNumber, freeText, hidden);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Removes the free-text annotation matching a snapshot, for undo.</summary>
    public Task<bool> RemoveFreeTextMatchingAsync(
        string filePath,
        PdfFreeText freeText,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).RemoveFreeTextMatching(freeText.PageNumber, freeText);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Every sticky note on a page.</summary>
    public Task<IReadOnlyList<PdfNote>> GetNotesAsync(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var session = ResidentSession(fullPath);
                    var notes = new List<PdfNote>();
                    for (var index = 0; index < session.GetAnnotationCount(pageNumber); index++)
                    {
                        if (session.TryReadNote(pageNumber, index) is { } note)
                        {
                            notes.Add(note);
                        }
                    }

                    return (IReadOnlyList<PdfNote>)notes;
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }
    /// <summary>Removes the highlights under a page-space point.</summary>
    public Task<IReadOnlyList<PdfHighlight>> RemoveHighlightsAtAsync(
        string filePath,
        int pageNumber,
        PdfQuad point,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ResidentSession(fullPath).RemoveHighlightsAt(pageNumber, point);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }
    /// <summary>
    /// Writes the resident document, annotations included, to <paramref name="destination"/>.
    /// The file that was opened is never written to.
    /// </summary>
    public Task SaveCopyAsync(
        string filePath,
        string destination,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullPath = NormalizePath(filePath);

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ResidentSession(fullPath).SaveCopy(destination);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// Fails early when the file cannot be written, so a doomed save does not first throw away
    /// the open document. Opening for write does not modify the file; it only asks the sharing
    /// rules of whoever else has it open.
    /// </summary>
    private static void AssertWritable(string fullPath)
    {
        try
        {
            if (File.GetAttributes(fullPath).HasFlag(FileAttributes.ReadOnly))
            {
                throw new PdfDocumentException(PdfFailure.AccessDenied, "The file is read-only.");
            }

            using var probe = new FileStream(fullPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        }
        catch (PdfDocumentException)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            throw new PdfDocumentException(PdfFailure.AccessDenied, "The file cannot be written.");
        }
        catch (IOException)
        {
            throw new PdfDocumentException(PdfFailure.AccessDenied, "The file is in use by another program.");
        }
    }
    private PdfiumDocument ResidentSession(string fullPath)
    {
        var session = _session;
        if (session is null || !string.Equals(_sessionPath, fullPath, PathComparison))
        {
            throw new PdfDocumentException(
                PdfFailure.Unknown,
                "The document is no longer open, so it cannot be edited.");
        }

        return session;
    }
    /// <summary>Page count of the open document, or 0 when nothing is open.</summary>
    public int OpenPageCount => _session?.PageCount ?? 0;

    /// <summary>Reads one page's text layer through the resident document handle.</summary>
    public Task<PdfTextPage> GetTextPageAsync(int pageNumber, CancellationToken cancellationToken = default) =>
        GetTextPageAsync(pageNumber, null, cancellationToken);

    /// <summary>
    /// Reads one page's text layer. When <paramref name="requiredQuery"/> is set, PDFium's
    /// native search runs before character boxes are built, so a page with no match is
    /// rejected cheaply.
    /// </summary>
    public Task<PdfTextPage> GetTextPageAsync(
        int pageNumber,
        string? requiredQuery,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        // OCR text layers are managed, not part of the PDFium session. A native query
        // prefilter cannot see them, so the override wins even when requiredQuery is set;
        // PdfSearchService performs the same case-insensitive match over these words.
        if (_ocrTextPages.TryGetValue(pageNumber, out var ocrPage))
        {
            return Task.FromResult(ocrPage);
        }

        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(PdfGatePriority.Background, cancellationToken)
                    .ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var session = _session;
                    if (session is null || pageNumber > session.PageCount)
                    {
                        return new PdfTextPage { PageNumber = pageNumber, Words = [] };
                    }

                    return session.GetTextPage(pageNumber, requiredQuery);
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    /// <summary>Installs an OCR text layer for a page, replacing any earlier one.</summary>
    public void SetOcrTextPage(PdfTextPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentOutOfRangeException.ThrowIfLessThan(page.PageNumber, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _ocrTextPages[page.PageNumber] = page;
    }

    /// <summary>True when OCR has produced a text layer for the page.</summary>
    public bool HasOcrTextPage(int pageNumber) => _ocrTextPages.ContainsKey(pageNumber);

    /// <summary>Drops every OCR text layer; called when the resident document changes.</summary>
    public void ClearOcrTextPages() => _ocrTextPages.Clear();

    /// <summary>Releases the resident PDFium handle for the open document.</summary>
    public void CloseDocument()
    {
        RenderGate.Wait();
        try
        {
            ReleaseSession();
        }
        finally
        {
            RenderGate.Release();
        }
    }

    /// <summary>
    /// Releases the resident handle without blocking the caller's thread. UI close paths use
    /// this so a slow PDFium call in another window cannot freeze the window being closed.
    /// </summary>
    public Task CloseDocumentAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(
            async () =>
            {
                await RenderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    ReleaseSession();
                }
                finally
                {
                    RenderGate.Release();
                }
            },
            cancellationToken);
    }

    private void ReleaseSession()
    {
        _ocrTextPages.Clear();
        var session = _session;
        var recovery = _sessionRecoveryPath;
        _session = null;
        _sessionPath = null;
        _sessionPassword = null;
        _sessionRecoveryPath = null;
        RecoveryPath = null;
        session?.Dispose();
        TryDeleteFile(recovery);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseDocument();
    }

    private PdfDocumentInfo OpenCore(
        string fullPath,
        string? password,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(fullPath))
        {
            throw new PdfDocumentException(PdfFailure.NotFound, "The file does not exist.");
        }

        var fileInfo = new FileInfo(fullPath);

        int pageCount;
        List<PdfPageSize> pageSizes = [];

        RenderGate.Wait(cancellationToken);
        var gateHeld = true;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var session = PdfiumDocument.Open(fullPath, password);

            // A dispose can land while the document is being parsed. Do not install a session
            // the service will never close again.
            if (_disposed)
            {
                session.Dispose();
                throw new ObjectDisposedException(nameof(PdfDocumentService));
            }

            // Measure the new document before swapping it in, so a failure leaves the
            // currently open document untouched.
            try
            {
                pageCount = session.PageCount;
                if (pageCount <= 0)
                {
                    throw new PdfDocumentException(PdfFailure.Corrupt, "The PDF contains no readable pages.");
                }

                pageSizes = new List<PdfPageSize>(pageCount);
                for (var page = 1; page <= pageCount; page++)
                {
                    // A several-thousand-page open must not hold the process-wide PDFium gate
                    // for its whole duration; give queued renders a chance between chunks.
                    if (page > 1 && (page - 1) % 256 == 0)
                    {
                        RenderGate.Release();
                        gateHeld = false;
                        RenderGate.Wait(cancellationToken);
                        gateHeld = true;
                    }

                    pageSizes.Add(session.GetPageSize(page));
                }
            }
            catch
            {
                session.Dispose();
                throw;
            }

            var previous = _session;
            var previousRecovery = _sessionRecoveryPath;
            _session = session;
            _sessionPath = fullPath;
            _sessionPassword = password;
            _sessionRecoveryPath = null;
            RecoveryPath = null;
            _ocrTextPages.Clear();
            previous?.Dispose();
            TryDeleteFile(previousRecovery);
        }
        finally
        {
            if (gateHeld)
            {
                RenderGate.Release();
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var pages = new List<PdfPageInfo>(pageCount);
        for (var index = 0; index < pageCount; index++)
        {
            var size = pageSizes[index];
            pages.Add(new PdfPageInfo(index + 1, size.Width, size.Height));
        }

        return new PdfDocumentInfo
        {
            FilePath = fullPath,
            PageCount = pageCount,
            Pages = pages,
            FileSizeBytes = fileInfo.Length,
            PdfVersion = 1.7
        };
    }

    private static string NormalizePath(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new PdfDocumentException(PdfFailure.NotFound, "No file was selected.");
        }

        try
        {
            return Path.GetFullPath(filePath);
        }
        catch (Exception ex)
        {
            throw new PdfDocumentException(PdfFailure.NotFound, "The selected path is not valid.", ex);
        }
    }
}
