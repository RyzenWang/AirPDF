# Architecture

AirPDF is split into a small, UI-free core and an Avalonia front end. The split
keeps PDF decoding testable and leaves room for a future CLI or alternative
front end.

## Layers

### AirPdf.Core

`PdfDocumentService`

- Validates and opens a file.
- Keeps one PDFium document handle open while the document is displayed, so rendering a
  page no longer reparses the whole file. Measured on a 9,277-page / 35 MB document, a page
  render went from 0.72 s to 0.023 s.
- Reads page count and page sizes from PDFium directly (see `AirPdf.Core/Pdfium`). The
  bindings are plain C ABI; the native library is the one PDFtoImage already ships for every
  target, so the platform matrix is unchanged.
- Reads metadata and the outline from PDFium (`FPDF_GetMetaText`, `FPDFBookmark_*`), only when
  the reader first opens the contents or document-information panel. PdfPig used to do this and
  is no longer a dependency.
- Does **not** read page rotation for every page when the document opens. Doing so requires
  parsing every page dictionary, which dominated open time on long documents (measured at
  45.1 s of a 54.7 s open on a 9,277-page file, and 18.5 s of 24.6 s on a 4,215-page one).
  The services that need it — links, search highlights, selection-to-annotation mapping — read
  it per page, for the pages they actually touch.
- Serializes every PDFium call behind one process-wide gate (`PdfNativeGate`), because PDFium
  is not thread-safe. The gate is priority-aware: when the current owner releases it, an
  interactive page render is handed the gate before queued text extraction, link loading, or
  search work, so a long scan yields between pages instead of blocking a visible page.
- Maps native and parsing failures to `PdfDocumentException` with a stable
  `PdfFailure` value.

`PdfSearchService`

- Opens the text layer with PDFium (`FPDFText_*`), the same handle pages render from.
- Builds an ordered token stream per page and searches it case-insensitively.
- Returns snippets and word rectangles normalized to the page (`0..1`, origin
  top-left).
- Caps results at 250 to keep the UI responsive on pathological documents.
- Rotated pages are searchable like any other. PDFium reports character boxes in the page's own
  unrotated space, so only the boxes are mapped through `PageGeometry`; the token order is
  already the reading order.

`OcrTextService` (`AirPdf.Core/Services/Ocr`)

- Renders a page without annotations at 200 DPI, runs PP-OCRv6 through
  `Sdcb.SimdPaddleOCR` (pure managed CPU inference, embedded tiny model, optional downloaded
small model), and converts the
  line/character boxes into the same `PdfTextPage` shape the PDFium text layer uses.
- Text pages keep the PDFium layer; OCR only runs for pages that have none. A document-wide
  pass skips pages that already have text and reports progress per page.
- `PdfDocumentService` keeps the resulting pages in a per-session override and returns them
  from `GetTextPageAsync`, including when a native `requiredQuery` prefilter is supplied:
  PDFium cannot store synthetic text, so the managed override has to win and search matches
  the managed words itself.
- `OcrTextPageBuilder` normalizes OCR pixel boxes by the raster size, splits Latin at spaces
  and CJK into one word per character, and keeps character boxes so selection stays
  character-precise - the same contract as `PdfTextPageBuilder`.

`SettingsService`

- Stores a small JSON document under the platform's per-user application data
  folder (`%APPDATA%`, `~/Library/Application Support`, or `~/.config`).
- Overwrites an existing file in place and only falls back to writing a temporary
  file and renaming it when there is nothing to overwrite. This is not a
  performance choice: a packaged (MSIX) build runs with AppData redirection, where
  *creating* a file sends it to the package's private cache, but *opening* a file
  that already exists at its real location does not. Writing through a temporary
  file always created one, so a Store build silently forked the user's settings.
- Keeps the previous copy as `settings.json.bak` and loads it when the live file is
  missing, empty, or truncated, because an interrupted in-place write is now
  possible.
- Never lets a settings failure block reading.
- Serializes through a source-generated `JsonSerializerContext`. The reflection-based
  overloads are marked as requiring unreferenced and dynamic code, and a trimmed build
  silently stopped writing the file, so this is not a style choice.

### AirPdf.App

- `MainWindowViewModel` owns document state, zoom, navigation, search, and the
  recent-file shelf. It has no direct dependency on Avalonia windows, only on
  `IUserDialogService`.
- `PageViewModel` owns the rendered bitmap for one page and a cancellable
  render generation. A page is rendered only while its view is attached to the
  visual tree; stale renders are discarded.
- `ThumbnailViewModel` uses the same renderer at a fixed preview width.
- `TextLayerLoader` extracts PDFium word geometry lazily for the pages that are
  visible or needed by a selection. Requests are batched and cancelled when the
  document closes. `PublishAsync` is the one seam that lets an externally produced (OCR)
  text layer enter the same cache and page-view-model path; a PDFium batch that was already
  in flight when the OCR page landed is discarded instead of overwriting it.
- `AppServices` owns one `OcrTextService` for the process, because loading the model is the
  expensive part and every window can share it. The engine serialises inference.
- `PdfPageList` is a `ListBox` with a custom template that exposes the internal
  `ScrollViewer`. The list virtualizes page containers; scrolling drives the
  current-page calculation.
- `PageLayout` precomputes page tops for the current zoom. Scroll and
  navigation use binary search instead of walking every page.
- `SearchHighlightOverlay` paints normalized rectangles over the bitmap. The
  active match gets a border and a lighter fill.

## Rendering pipeline

```
file
  │
  ├─ PDFium (one document handle per open document) ──► SKBitmap ──► WriteableBitmap ──► Image
  │        (serialized)                                  (copy pixels, no PNG round-trip)
  │
  └─ PDFium ──► characters + boxes ──► words ──► normalized search rectangles
```

### Why a resident document handle?

PDFtoImage's public API takes a path, byte array or stream per call, and its document type
is `internal`, so every render used to reload and reparse the file. On a 35 MB document that
cost 0.72 s per page, which caps scrolling at about 1.4 pages/second. `AirPdf.Core/Pdfium`
keeps one `FPDF_DOCUMENT` for the lifetime of the display, reads the file through a
`FPDF_FILEACCESS` callback over a `FileShare.ReadWrite` stream (so the file is never locked
against other programs), and renders pages straight into the page bitmap.

`PdfDocumentService` still references the PDFtoImage package, but only for its native
payload — `bblanchon.PDFium.*` and the SkiaSharp native assets for every published RID.

### Why render to a bitmap?

PDFium has no managed, cross-platform Avalonia integration that is both free
and maintained for this use case. Rasterizing pages into a virtualized list is
simple, predictable, and fast enough for reading. The cost is that the visual layer carries no
text: selection and search run on a separate PDFium text layer (see *Text selection*), and UI
Automation cannot read the bitmap the way it would read a text control (see *Accessibility*).

### Render sizing

- A page is displayed at `points × (96 / 72) × zoom`.
- The bitmap is rendered at display size multiplied by the monitor scale, capped
  by width (2400 px) and area (7 MP).
- This keeps text crisp at 100–200% and prevents a single zoomed page from
  exhausting memory.
- Page bitmaps are trimmed once a page is more than 6 pages from the current one, and then
  farthest-first until the working set is under a 128 MB budget. The current page and its
  immediate neighbours are always kept, even if they alone exceed it.
- Thumbnails and parsed text layers use a tighter radius of 4 pages.

### Threading

- PDF calls run on the thread pool through `Task.Run`.
- One process-wide, priority-aware gate serializes PDFium calls.
- Bitmap conversion happens on the UI thread after the native render completes.
- Text-layer extraction runs on the thread pool; page callbacks are marshaled to
  the UI thread before touching view models.
- Cancellation is cooperative: queued work is cancelled, and an in-flight native
  render is discarded when it returns.

### Idle cost, and how it was measured

The window is idle when nothing is being read: no layout passes, no scroll events, no page
renders. That was checked rather than assumed, with a counter per second and a CPU sample:

```powershell
$p = Start-Process .\AirPdf.exe -ArgumentList 'sample.pdf' -PassThru
Start-Sleep -Seconds 12
$t = $p.TotalProcessorTime
Start-Sleep -Seconds 8
$p.Refresh()
100 * ($p.TotalProcessorTime - $t).TotalSeconds / 8
```

**Measure this on hardware with a GPU.** The first run of this exercise reported 78-96% of one
core with a document open and concluded there was a rendering defect. It was measured on a
VMware VM with "Microsoft Basic Display Adapter", where every frame is composited in software;
minimising the window dropped it to 0.3%, which located the cost in presentation rather than in
application code. On real hardware the same build idles in the low single digits, and the
earlier reading was an artefact of the environment. Forcing a different composition mode in
`Win32PlatformOptions` did not help there either (DirectComposition 67%, RedirectionSurface
115%, LowLatencyDxgiSwapChain 121%), which is another sign the cost was the software adapter.

Setting `AIRPDF_PROBE=1` turns on the render diagnostic: every document open appends a block to
`%TEMP%\airpdf-render-probe.txt` with the page size, whether each page is active, whether it has a
bitmap, and the viewer extent; `Ctrl+Shift+D` appends one on demand. It is the fastest way to tell
"never activated" from "rendered blank" in a report from a machine you cannot look at.
The page and thumbnail placeholders used to carry an always-running indeterminate `ProgressBar`,
so every visible item ran its own animation clock. The bars are now bound to `IsRendering`, and a
placeholder that is not rendering hides its bar, so an idle window has no animation left to run.
## Navigation

Vertical page positions are deterministic: a 24 px top padding, a 28 px gap, and
known display heights. This lets the window calculate the current page from the
scroll offset without walking realized visuals, and lets it jump to a page
before that page has been virtualized into existence.

Search result navigation adds the active match's normalized `Y` coordinate to
the page offset, placing the highlight near the upper third of the viewport.

## Reading position

`ReadingPositionController` records `(page, within-page offset)` in the settings
file for each opened document, keyed by its absolute path. The entry also
stores the file size and last-write ticks; if either changes, the old position
is ignored. Scroll updates are debounced for 1.2 seconds, and closing a document
or the window flushes the latest position immediately.

On open, the saved position is held until the window has applied its initial zoom
and laid out the page heights, then the scroll viewer is placed at
`pageTop + offset × pageHeight`. The fraction is used rather than a raw pixel
offset so the position survives a different window size or zoom level.

The same entry also stores the zoom: `ZoomMode` is `fit-width`, `fit-page`, or
`manual`, and `Zoom` is only applied for `manual`. Storing the mode rather than a
frozen number matters because fit-width depends on the window width — reopening
the document maximized would otherwise keep a zoom that no longer fits.
`ApplyInitialZoom` resolves the mode once the viewport is known; older settings
files have no mode and fall back to fit-width.

## Navigation history

`MainWindowViewModel` keeps a bounded stack of `(page, offset)` points. Every
deliberate jump — outline, thumbnail, search result, page-number input, previous
and next page — pushes the position it is leaving. Plain scrolling never pushes,
so `Alt+Left` only walks back through jumps. The view model raises
`ReturnToPositionRequested`; the window reuses the same scroll path as reading
position restore, so the jump is clamped to the document and suppresses the
scroll-to-page feedback loop.

## Links

Link annotations are read per page with `FPDFLink_Enumerate` when the page view
attaches, and cached on the page view model. Bounds are normalized exactly like
search rectangles, so hit-testing is the same math at any zoom. Internal
destinations resolve through `FPDFDest_GetDestPageIndex` and are followed with the
normal page navigation, which means they join the back history.

Clicking is handled before text selection starts, so a click on a link follows it
instead of beginning a drag. Only `http`, `https` and `mailto` targets are handed to
the shell: `Launch` and remote `GoTo` actions are ignored on purpose, so a document
cannot start a program.

Rotated pages report links too. PDFium returns annotation bounds in the page's unrotated space,
so `GetLinks` reads the visible page box and `/Rotate`, maps each rectangle through
`PageGeometry`, and normalizes it exactly like a search rectangle. The box carries its own
origin: a crop box may start at `(54, 72)` instead of `(0, 0)`, and both the text layer and
`PdfPageBox`-based annotation mappings have to subtract or add that origin. The rotated and
cropped-page tests check each quarter turn against pixels rather than trusted arithmetic.

## Text selection

`PdfTextService` extracts ordered geometry from PDFium on demand. Each `PdfTextPage`
carries normalized word rectangles, and every word keeps the box of each character it was
grouped from. Selection state is stored as `(page, word index, character index)` in
`TextSelectionController`; dragging maps the pointer to a page through the realized
`PdfPageView` controls and expands the range across pages. `TextSelectionOverlay` paints the
selected characters, and the status bar exposes copy/select-all actions.

The character boxes are free: PDFium reports characters in reading order, so grouping them into
words already had the geometry in hand and only had to keep it. Hit-testing stays one scan over
words followed by one over the characters of the word that was hit, which keeps a click
deterministic even where two glyph boxes overlap.

Adjacent characters, and then adjacent words on the same line, are merged into runs before they
are painted. A rectangle per glyph would outline every letter of a selection, and a rectangle per
word would leave the spaces uncovered, so a saved highlight or underline broke into one piece per
word. Words still decide where a copied line breaks and whether a space belongs between two pieces
of text; CJK text is one word per character, so it is merged into runs the same way.

## OCR

Scanned PDFs have no text layer at all, so search and selection find nothing. The toolbar's
OCR button (and the "may be scanned" hint in the search panel) runs the embedded PP-OCRv6 tiny
model over the selected scope: the whole document by default, or only the current page when
chosen in the caret flyout. The same two commands are in a new OCR submenu of the page
right-click menu. The scope is persisted as `AppSettings.OcrScope`; the flyout rows show the
selection with a check and the toolbar button's tooltip follows it. The flyout also switches
to the optional high-accuracy small model. This is deliberately reader-initiated: recognition
costs 0.25-0.55 s per page on the AOT baseline and is never started just because a document
opened.

The path is:

1. `MainWindowViewModel.RecognizePrimaryTextAsync` dispatches to
   `RecognizeDocumentTextAsync` (whole document) or `RecognizePageTextAsync` (one page) based
   on the persisted scope. The page variant checks the page's text layer first so a page with
   words is not rendered again. Pages that already have a PDFium text layer are skipped (and
   counted as skipped in the progress), so OCR-ing a mixed document only renders and
   recognizes the image-only pages.
2. `OcrTextService` asks `PdfDocumentService` for a render at 1654 px (A4 at 200 DPI) in the
   background lane, with `renderAnnotations: false` so the reader's highlights and ink do not
   become OCR input. The annotation flag is part of the render request key, so an OCR render
   cannot supersede the visible page render.
3. `Sdcb.SimdPaddleOCR` (PP-OCRv6 tiny by default; optional small, CPU backend) returns
   lines with quads, scores and CTC character boxes. The tiny model and dictionary are
   assembly resources: no download, no temporary files, no native OCR library, and the same
   managed files on every RID. `OcrTextService.Quality` selects tiny or small; the small
   model is an optional download, not part of the installer. The OCR flyout's switch calls
   `OcrModelDownloader`, which downloads the pinned three files (about 30 MB) into
   `%LOCALAPPDATA%\AirPdf\models\<version>`, verifies their SHA-256 hashes, writes a
   completion marker, and only then changes the quality. Mirrors are tried in order; a
   failed or cancelled download never enables the mode. Switching quality disposes the
   current engine so the next pass loads the other model; small roughly doubles recognition
   time while the AOT output stays around 63 MB. The choice is persisted as
   `AppSettings.OcrQuality`, and the switch is disabled while a pass is running. The line
   orientation classifier stays embedded in both modes.
4. `OcrTextPageBuilder` normalizes the boxes to 0..1 top-left display space (rotation is
   already applied by the renderer), splits Latin words at spaces and CJK into one word per
   character, and keeps per-character boxes. CTC alignment leaves the first and last
   character boxes inset from the detector's line box, so the builder stretches only those
   two edge boxes to the line bounds; recognized text is untouched, but selection and
   highlight reach the first and last glyph on the line.
5. The page is stored with `PdfDocumentService.SetOcrTextPage` and delivered through
   `TextLayerLoader.PublishAsync`. From there the existing search, selection, copy and
   highlight code paths see an ordinary text layer; the only special case is the
   `requiredQuery` fast path, which cannot ask PDFium to find text it never had.

Recognition is cancellable between pages, and the per-tab `_ocrCancellation` is cancelled on
close. English and Chinese share the tiny model; the reader UI reports progress in the status
bar.

The scan animation is deliberately App-only and never touches the page bitmap or the OCR
thread. `MainWindowViewModel` exposes `OcrProgress`, `IsOcrRunning` and a completion state;
each `PageViewModel` gets `IsOcrRunning` plus an `OcrFlashToken`, and each
`ThumbnailViewModel` gets "current" and "done" flags. Two small controls render it:
`OcrProgressRing` draws the progress arc/check around the existing OCR glyph, and
`OcrScanOverlay` draws the beam and the one-shot highlight with a 16 ms dispatcher timer.
Both are skipped when `MotionSettings` reads Windows' "show animations" preference as off,
and the overlay refuses to replay a flash for a page scrolled into view long after the pass.

## Annotations and saving

Annotations are added to the resident PDFium document in memory and leave it by one of two
routes: **Save** (`Ctrl+S`) writes them back into the file the reader opened, and **Save a copy**
(`Ctrl+Shift+S`) writes a new file through `FPDF_SaveAsCopy` instead. Until either runs,
`HasUnsavedAnnotations` marks the title and closing asks first. The test for the copy route
hashes the original before and after.

Two things make this less trivial than it sounds:

- **Page space versus display space.** Selections are stored normalized, with the origin at the
  top-left, because that is what the overlays draw. Annotations are written in page space: points,
  origin bottom-left, Y up. `PdfPageBox` carries the visible media/crop-box intersection,
  including its origin, and `/Rotate`. `PageGeometry.ToPageQuad` is the exact inverse of the
  mapping that produced the selection, and its test round-trips through the forward function for
  every quarter turn on zero and non-zero origins. Getting this wrong shifts annotations by the
  crop origin on documents whose visible box is not anchored at `(0,0)`.
- **Box and rotation are read per page, on demand.** Opening a document deliberately does not
  read them for every page: doing so cost 45 s of a 55 s open on a 9,277-page file. The geometry
  is cached per page and the highlight path asks only for the pages the selection touches.

`PdfDocumentService.AddHighlightAsync` and `SaveCopyAsync` take the render gate like every other
PDFium call, but unlike rendering they refuse to fall back to a throwaway handle. A render can
reopen the file for one page; an edit cannot, because a change written to a copy that is then
discarded would look like it succeeded and silently do nothing.

Saving in place cannot simply overwrite the file: PDFium reads it through an open stream, and a
replacement needs that handle closed first. The order is write a temporary file beside the
original, close the session, move the temporary over the original, reopen it. Reopening also
means the annotation geometry stays live for undo, which would otherwise point at a document that
no longer exists.
Undo works on snapshots rather than on indices. Removing a highlight captures its quads and
colour first, so the undo entry is a complete description of what to put back; adding pushes the
same shape, and undoing it removes the annotation whose geometry matches. An annotation index
would be cheaper and wrong: any later edit shifts it.

A step is a reader action, not an annotation. Highlighting a selection that covers eight pages
produces eight annotations and **one** undo step, because that is what the reader did and what
they expect Ctrl+Z to take back.
Until a copy is written, `HasUnsavedAnnotations` is set and the window title carries a marker.
Annotations that vanish on close would be the kind of bug a reader never forgives.

## Printing

Printing is a second rendering pipeline, not a mode of the first one. The reader's pages are
bitmaps sized for the screen (capped at 2400 px wide and 7 MP), and an A4 page at a printer's
600 dpi is 139 MB as a bitmap. A printed page therefore never becomes a bitmap: PDFium draws
it into the printer's device context with `FPDF_RenderPage` after
`FPDF_SetPrintMode(FPDF_PRINTMODE_EMF)`, and the GDI driver resolves the recorded EMF at its
own resolution. Both entry points are declared under `#if defined(_WIN32)` in pdfium's public
header, so this layer is Windows-only by construction.

```
saved file ──► SaveCopy snapshot ──► PdfiumDocument ──► FPDF_RenderPage(HDC) ──► EMF ──► driver ──► spooler
                                          ▲                      ▲
                                    PdfNativeGate        PrintLayout (points ► device px)
```

The pieces live in `AirPdf.Core/Printing`: `PrintPageRange` parses what the reader typed,
`PrintLayout` turns a page's points into a device rectangle and a quarter turn,
`WindowsPrintJob` owns the device context and the `StartDoc`/`StartPage`/`EndPage`/`EndDoc`
sequence, and `PdfPrintService` runs the loop. `WindowsPrintDialog` wraps `PrintDlgExW` and
hands back the DEVMODE, which is how paper size, duplex and copies reach the driver without
the app understanding any of them.

The document is snapshotted first, with `FPDF_SaveAsCopy` into a temporary file, and the job
prints that copy rather than the path the reader opened. This is not an optimisation: markup
that has not been saved exists only in the resident PDFium document, so printing the path
would print an older document than the one on screen. The snapshot also lets the reader keep
editing while pages spool, and it is deleted when the job ends. `MainWindowViewModel` owns
that step, the progress line, the cancel button and the error dialog; `IPrintService` is the
per-window seam that shows the dialog and hands the snapshot to the core job. Platforms
without an implementation report `IsSupported == false`, which hides the toolbar button.

Three rules matter more than the code:

- **GDI is thread-affine.** The whole job runs inside one `Task.Run`, because `StartDoc`
  through `EndDoc` must happen on the thread that opened the device context.
- **PDFium is serialized by one gate.** `PdfNativeGate.Shared` is the same gate the reader
  renders through, acquired per page, so a long print job yields between pages instead of
  freezing the window, and can never overlap a page render.
- **An unfinished job is aborted.** Disposing a job calls `AbortDoc`, so a cancelled print
  does not appear on paper ten seconds later.

`PrintLayout` is deliberately pure and has no P/Invoke, because the geometry is the part that
is easy to get wrong: PDFium maps a page into the rectangle it is given independently per
axis, so a rectangle with the wrong aspect ratio stretches the page instead of scaling it.
Its tests use fake printers and cover the quarter-turn cases.

The Windows integration test prints to `Microsoft Print to PDF` and inspects the file the
driver wrote, so it needs no hardware and runs in CI. See `docs/PRINTING.md` for what the
spike measured, how to run it, and what still needs a human.

On Linux and macOS the dialog is the same XAML; an `IPrintDialogHost` supplies the printer list
(`lpstat -e`), the defaults and whether a native dialog exists (it does not). The snapshot is
handed to CUPS with `lp`, so there is no page loop and no PDFium render: `CupsPrintService`
submits it once per copy (CUPS-PDF ignored `lp -n`), passes `page-ranges`, sends orientation
and colour as best-effort IPP attributes, and cancels through `cancel`. The tools run through
`IPrintProcessRunner` with `LC_ALL=C` and an argument list, never a shell. `IsSupported` is
Linux or macOS plus `lp` and `lpstat` on PATH; without them the toolbar button stays hidden.
macOS shares this path because it is CUPS underneath too and ships the same tools; only the
platform gate differs.

## Windows and shared state

Each window owns its document, page view models, renderer, and dialog service, so closing
one window cannot disturb another. Everything that is process-wide lives in a single
`AppServices` instance created by `App` and handed to every window:

- one `SettingsService` and one `AppSettings`, so two windows cannot overwrite each
  other's changes when both save;
- one `LocalizationService`, because applying a language swaps an application-level
  resource dictionary;
- one `ThemeService`, because `RequestedThemeVariant` and the merged high-contrast
  dictionary are application-level; it raises `Changed` so each window refreshes its
  own icon and tooltip;
- one `UpdateService`, with a process-wide guard so only the first window checks the
  update feed and downloads.

`WindowService` owns the open windows. Only the first window restores the remembered
position and size; later windows cascade from the window they were opened from, and a
position that would land off every screen is dropped rather than applied.

## Tabs

A window hosts a `WindowViewModel` that owns an `ObservableCollection` of tabs, and each
tab is a complete `MainWindowViewModel` — its own document, page view models, renderer,
search state, and reading position. The window's `DataContext` is the *active tab*, so the
existing markup and input handling keep binding to a document view model. The tab list
gets its own `DataContext` and compiled data type from the host; the workspace bar around
it stays on the document so its brand and Open action use the active tab's commands.

Switching tabs swaps the `DataContext`, moves the event subscriptions in
`HookViewModel`/`UnhookViewModel`, and restores that tab's scroll position from
`CurrentPosition`. Nothing is reloaded. Work that a tab posts to the dispatcher (scroll to
a search result, apply the initial zoom) re-checks that the tab is still active, so a
switch in between cannot move another tab's document.

The last tab is never removed: closing it closes its document, which is exactly what
`Ctrl+W` did before tabs existed.

## Theming and typography

- `Colors.axaml` defines light and dark theme dictionaries.
- Avalonia 11 has no high-contrast theme variant, so `HighContrast.axaml` is a
  flat dictionary merged on top of `Colors.axaml` while that theme is selected.
  Merged dictionaries are resolved in reverse order, so it must define every
  brush key; a missing one falls through to the light/dark value and produces
  unreadable combinations.
- The theme button cycles System, Light, Dark, and High contrast. The state lives in
  `ThemeService` rather than in a view model, because it is process-wide: System sets
  `RequestedThemeVariant` to `Default` and listens to
  `PlatformSettings.ColorValuesChanged`, so the app follows the OS live instead of
  reading the theme once at startup.
- `Controls.axaml` contains the button, field, list, and page-list templates.
- Inter is embedded, with system fallbacks for CJK text.
- The document page always renders on white; only the application chrome changes
  with the theme.

## Accessibility

Icon-only buttons carry `AutomationProperties.Name` fed from the same localization
catalog as their tooltips, and the page, thumbnail, outline, search-result, and
recent-file lists expose names. The document text itself is a bitmap, so UI
Automation cannot read it; the PDFium text layer is the only source of readable
text today.

## Command line

`CommandLineOptions` parses the arguments before the window is created. A desktop
build is a `WinExe` with no console, so `--help`, `--version`, unknown options,
and ignored extra files are reported through the app's message dialog instead of
stdout. `--` terminates option parsing so paths that begin with `-` remain
usable. One document per window means only the first existing path is opened and
the rest are reported.

## Localization

`LocalizationService` holds the English and Simplified Chinese catalogs. Applying
a language swaps a runtime `ResourceDictionary` in the application resources, so
XAML text bound with `DynamicResource` keys (`L.Open`, `L.SearchTitle`, …)
updates without recreating the window. Strings that include counts, dates, or
failure details go through `T` / `Format` in the view model. The selection is
stored as `language` in the settings file; English is the default when the key
is missing.

## Deliberate limits

- No PDF editing. AirPDF is a reader.
- No cloud sync or telemetry.
- No web view. The UI and renderer are native to the process.
- No plugin system yet. Keep changes small and composable.
- OCR never runs automatically and never uploads our documents: the standard model ships in
  the app, and a scanned page stays an image until the reader asks for recognition. The
  optional high-accuracy model is the only OCR download, and it is fetched only when the
  reader turns that mode on.

## Tests

Four layers, and a defect is usually caught by the lowest one that can see it:

| Layer | Project | Drives | Catches |
| --- | --- | --- | --- |
| Storage and PDF | `AirPdf.Core.Tests` | services directly | parsing, geometry, persistence |
| View models | `AirPdf.App.Tests` (`MainWindowViewModelTests`) | view models with a window | command wiring, state machines |
| XAML | `AirPdf.App.Tests` (`MainWindowXamlTests`) | a real `MainWindow` | bindings, templates, compiled-binding data types |
| End to end | `AirPdf.App.Tests` (`EndToEndTests`) | a real window plus real key events | anything that depends on routing, focus, or the visual tree |

The end-to-end tests are the newest layer precisely because the other three all missed the
defects they were supposed to catch: a bookmark jump that left the page blank, a tab switch that
crashed, and a scroll-triggered stack overflow were each invisible to the unit tests that existed
at the time. The suite is 297 tests today.

Two rules make them reliable in a headless process:

- **Send input, do not call commands.** `window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control)`
  goes through Avalonia's input pipeline, so a missing handler, a wrong gesture, or an
  unfocused text box fails the test. Calling `SearchCommand.Execute` directly would not.
- **Assert something the reader can observe.** The bitmap width after a zoom, the highlight
  rectangles after a search, a `TextBlock` showing `书签` after the language switch. A bare
  property change proves the view model works, not that the window does.

Headless has no real layout: the page list reports a zero-extent scroll viewer, so anything
derived from a scroll offset (the current page number, the reading position) is not reliable
there. Assertions should use state that does not depend on layout.

Pixel assertions are not used. The test app runs with `UseHeadlessDrawing`, which installs a stub
drawing backend, so a captured frame proves nothing; page bitmaps are asserted instead, which are
produced by our own SkiaSharp renderer and are therefore real.
## Adding a feature

1. Put PDF parsing and file work in `AirPdf.Core`, with a unit test against the
   sample PDF or a focused fixture.
2. Add view state to a view model, not to a control.
3. Keep UI-thread work in the view layer and long-running work cancellable.
4. Update `README.md`, `CHANGELOG.md`, and `THIRD-PARTY-NOTICES.md` when a
   dependency or user-facing behavior changes.
