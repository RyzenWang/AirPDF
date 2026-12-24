<p align="center">
  <strong>English</strong> &nbsp;·&nbsp; <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <img src="docs/welcome.png" alt="AirPDF welcome screen" width="860" />
</p>

<h1 align="center">AirPDF</h1>

<p align="center">
  A feather-light, cross-platform PDF reader built with .NET and Avalonia.
</p>

<p align="center">
  <a href="https://apps.microsoft.com/detail/9pnsx3223qh1"><strong>Microsoft Store</strong></a>
  &nbsp;·&nbsp;
  <a href="https://github.com/RyzenWang/AirPDF/releases/latest">Latest releases</a>
</p>

<p align="center">
  <a href="https://github.com/RyzenWang/AirPDF/actions/workflows/ci.yml">
    <img alt="CI" src="https://github.com/RyzenWang/AirPDF/actions/workflows/ci.yml/badge.svg" />
  </a>
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square" />
  <img alt="Avalonia 11" src="https://img.shields.io/badge/Avalonia-11.3-8B44AC?style=flat-square" />
  <img alt="MIT license" src="https://img.shields.io/badge/license-MIT-2E6F63?style=flat-square" />
  <img alt="Platforms" src="https://img.shields.io/badge/platforms-Windows%20%7C%20macOS%20%7C%20Linux-E3563B?style=flat-square" />
</p>

AirPDF opens PDFs quickly, renders them natively, and stays out of the way. It
has no account, no cloud, no telemetry, and no web view. The whole reader is a
small .NET application with a hand-built Avalonia interface.

> **Status:** 0.9.7. Windows builds are available from the
> [Microsoft Store](https://apps.microsoft.com/detail/9pnsx3223qh1) and
> [GitHub Releases](https://github.com/RyzenWang/AirPDF/releases/latest); macOS and Linux
> ship as portable archives. The Store listing can trail the GitHub release. Highlights,
> underlines, strikethrough, squiggly underlines, ink, notes, bookmarks, tabs, a custom
> Windows titlebar, undo/redo, saving, and printing on Windows, Linux and macOS are in. See the
> [roadmap](#roadmap).

---

## Screenshots

| Reading, light | Reading, dark |
| --- | --- |
| ![AirPDF reading a document in light theme](docs/reading-light.png) | ![AirPDF reading a document in dark theme](docs/reading-dark.png) |

![Search with page highlights](docs/search.png)

![The in-app print dialog: printer, copies, orientation, page range, colour, and a live preview](docs/print-dialog.png)

![A highlighted paragraph and an ink stroke under it](docs/markup.png)

![Per-document bookmarks in the sidebar](docs/bookmarks.png)

![OCR makes a scanned page selectable, then Select all picks the whole page](docs/ocr-select-all.gif)

All screenshots are from the current Windows build: the document tabs and window controls
share the top row, and macOS and Linux keep their native window frame with the tab bar below
it. The OCR recording starts with the page as an image, adds a text layer in the recognition
pass, and **Select all** in the page menu then marks every recognized character in the
document.

## Features

- **Native PDFium rendering** at the exact display scale, with high-DPI support.
- **Continuous, virtualized pages** — only pages near the viewport are decoded. Visible pages
  render before thumbnails, bitmaps are bounded by count and memory, and closing a tab
  releases its PDFium session off the UI thread.
- **Middle-button autoscroll** — middle-click the reading canvas to place a viewport-fixed
  anchor. Move above or below it to scroll toward the start or end, with speed rising with
  distance from the centre line. Left-click (the click is consumed), middle-click again,
  `Esc`, the wheel, leaving the canvas or losing focus ends the gesture; reaching either end
  leaves it active so reversing continues. After two seconds without pointer movement while
  scrolling, the anchor fades out and the page keeps moving; moving more than 2 DIP brings it
  back.
- **Windows titlebar, with the tabs in it** — on Windows the 44px workspace bar also carries
  the window controls. Brand, Open, document tabs and minimize/maximize/close share one row;
  the toolbar below is unchanged. Drag the empty area to move the window, double-click it to
  maximize, and hover the maximize button for Windows 11 Snap Layouts. `F11` enters a
  content-only reading mode: the tab strip, toolbar, status bar and thumbnail rail are
  hidden, the page refits to the wider canvas, and only the page content remains on screen.
  Moving the pointer to the top edge temporarily reveals the titlebar and toolbar, so the
  window can be dragged or fullscreen exited from its button; moving back into the page
  hides them again. Press `Esc` or `F11` to leave reading mode and restore the previous
  zoom, or drag the top edge to leave fullscreen; exiting restores the previous normal or
  maximized state and all chrome. Right-click the empty titlebar area or press `Alt+Space` for the native window
  menu, and the window buttons dim while the window is inactive. macOS and Linux keep their
  native window frame.
- **Presentation playback** — the ▶ toolbar button or `F5` starts a full-screen show from the
  current page. Every page dwells for 2 seconds by default, measured after the page settles
  (the 320 ms push/fade transition comes on top); the dock offers 2, 5, 10 and 15 second
  intervals. It shows a countdown ring, pause/resume, manual page controls and exit. While
  playing, the dock hides after 2.4 seconds of pointer inactivity (the first-entry key hint
  fades after 4.2 seconds) and returns on pointer movement or any playback key. `Space`
  pauses or resumes, arrow keys turn pages, and `Esc` or `F11` leaves the show. The last page
  stops playback and offers Replay from start and Exit instead of looping. Leaving restores
  the previous window state and zoom and lands the reader on the page that was showing.
  Animations follow the OS reduced-motion setting.
- **More menu** — the `⋯` button at the far right of the toolbar holds Print, Hide/Show
  sidebar, Language, Theme and Document details. Search, OCR, presentation playback and
  single/two-page view stay on the toolbar. Language and Theme show their current value and
  open checked submenus to the left; the menu works with arrow keys, Tab, Enter and Escape.
- **Page navigation on the left** — previous/next and the current-page box sit at the far
  left of the toolbar, aligned with the thumbnail rail; editing and zoom tools stay centred.
- **Single-page and two-page views** — the toolbar view button shows one page per row by
  default; the second mode places consecutive pages side by side in the same virtualized
  canvas.
- **Thumbnail rail and document outline** for fast navigation.
- **Full-text search** with page-grouped results, in-page match highlights, and progress
  while a long document is scanned.
- **Text recognition (OCR) for scanned PDFs** — the toolbar OCR button runs the recognition
  scope chosen in its caret flyout: the whole document by default, or the current page.
  The same OCR commands are available from the page right-click menu. Pages that already
  have a text layer are skipped. A **high-accuracy mode** downloads the larger PP-OCRv6
  small model (about 30 MB, one time only) and is roughly twice as slow but more reliable on
  hard scans; the standard tiny model is embedded, so normal OCR works completely offline
  and never downloads anything. While OCR runs, a scan beam crosses the page, the button
  shows live progress, and each finished page ticks in the thumbnail rail; the lines that
  become searchable flash once at the end. Inference is pure managed CPU code with no native
  OCR library.
- **Text selection and copy** — drag across text and pages, double-click a
  word, `Ctrl+A` selects the document (up to 1,000 pages), and `Ctrl+C` copies the result.
- **Remembers your place** in every document, including the offset within the
  page; the position is restored on the next open.
- **Remembers your zoom** too — fit width, fit page, or an exact factor, per
  document.
- **Zoom** with fit width, fit page, actual size, presets, and `Ctrl` + wheel.
- **Printing (Windows, Linux, macOS)** — `Ctrl+P` or **More → Print** opens a print dialog with a
  live preview: printer, copies, portrait or landscape, all pages or a typed range, and colour.
  On Windows, 「Use the system print dialog…」 opens the native property sheet for paper size,
  duplex and other driver settings; on Linux and macOS the snapshot goes to CUPS with `lp`. The job
  prints a snapshot of the document, which means unsaved highlights and ink reach the paper
  too, and the reader keeps scrolling while the job spools. Page progress and a cancel button
  live in the status bar.
- **Password-protected PDFs** with a proper unlock prompt.
- **Light, dark, and high-contrast themes**, following the system on first launch, chosen from
  **More → Theme**.
- **Status bar** with the page position and a reading-progress percentage.
- **Highlights, underlines, strikethrough, squiggly underlines, ink, and notes** — select text
  and use the floating markup bar to highlight it, underline it, strike it through, or add a
  squiggly underline; the colour swatch on the bar uses the same palette as highlighting.
  Turn on drawing with `Ctrl+Shift+K` or the pen button and write on the page; the arrow beside
  the pen opens the ink colours and the thickness slider, which previews the stroke it will
  draw. Sticky notes come from the page menu, and a text markup can be removed from it too;
  **Add text** places a text annotation instead of opening a dialog: the pointer carries a T
  marker with a preview of the box, a click opens an inline editor there, and the bar above it
  sets the colour and size. New text starts in a colour that can be read against the page under
  the click. The mode stays on for the next piece until `Esc` leaves it, `Esc` places the text,
  `Enter` starts a new line, and double-clicking a placed text annotation reopens the editor over
  it. In text mode, a click on a placed text annotation reopens that annotation instead of starting a new one. The toolbar's text button enters the mode too.
  The sidebar's **Markup** tab lists every annotation by page and jumps to it when clicked.
  Every markup change can be undone and redone, from the toolbar or with `Ctrl+Z` and `Ctrl+Y`
  (the last 100 steps are kept), and `Ctrl+S` writes them into the document itself.
- **Per-document bookmarks** — `Ctrl+D` marks the current spot and the sidebar keeps them
  per file. Double-click one to rename it, drag them into the order you want, and the
  welcome screen lists bookmarks from every document so you can jump straight back in.
- **Links** — internal destinations jump to their page, `http`/`https`/`mailto`
  links open in your browser or mail client, and the cursor turns into a hand.
- **Multiple windows** (`Ctrl+N`, or open the current file in a new window) sharing
  one settings store, theme, and language.
- **System tray** — the AirPDF tray icon restores a hidden window; its menu can hide all
  windows, open a new window, or exit. Closing a window still exits the app; choose
  **Hide to tray** to keep documents open. On Linux, tray support depends on
  StatusNotifier/AppIndicator availability.
- **Tabs keep the whole document session** — `Ctrl+T` adds a document to the same window,
  and each tab keeps its own zoom, scroll position, search results, and reading position.
  Closing the last window restores the open tabs, their order, and the selected tab next launch;
  files that no longer exist are skipped. Closing a tab offers **Open containing folder**.
  The active tab is a warm pill, the strip scrolls when it runs out of room, and `+` follows
  the last tab before pinning to the visible edge. Drag tabs to reorder them; holding one
  near either edge scrolls a long strip, and tabs slide into their new positions. Right-click
  a tab to close it or close every other tab. The brand block is Home; there is no separate
  visible Home tab.
- **NativeAOT** — every release is compiled ahead of time, so the
  window appears in well under a second instead of several.
- **Back navigation** with `Alt+Left` after any outline, thumbnail, search, or
  page jump.
- **Right-click menu** for copy, select all, and showing the file in the folder.
- **Accessible controls** — toolbar buttons, inputs, and lists expose names to
  screen readers.
- **English by default, Simplified Chinese on demand** — switch live from the
  **More → Language** menu or with `Ctrl+Shift+L`.
- **Drag and drop**, command-line opening, and a recent-files shelf.
- **Automatic updates** in installed Velopack builds: they check GitHub, download in the
  background, and offer a restart. Microsoft Store builds update through the Store; portable
  and source builds do not self-update.
- **Keyboard-first navigation** and a quiet, information-dense status bar.
- **No network access on the reading path**; installed Velopack builds only contact
  GitHub when checking for updates.

## Tech stack

| Layer | Choice | Why |
| --- | --- | --- |
| Runtime | .NET 10 (LTS) | One modern runtime for Windows, macOS, and Linux. |
| UI | Avalonia 11 | Native desktop windows from a single XAML codebase. |
| Window chrome | Avalonia + `Win32Properties` | The Windows tab bar doubles as a managed titlebar; `HTMAXBUTTON` restores Windows 11 Snap Layouts. macOS and Linux keep native decorations. |
| Rendering | PDFium | The same open-source engine used by browsers; one document handle stays open while reading. |
| Raster transport | SkiaSharp | Fast, predictable pixel handling. |
| Text layer | PDFium (`FPDFText_*`) | Characters arrive in reading order from the engine that renders the page, so search, selection, and rotated pages agree with what is drawn. PDFium also supplies metadata and the outline, loaded only when the reader opens those panels. |
| OCR | `Sdcb.SimdPaddleOCR` (PP-OCRv6 tiny; small downloaded on demand) | Pure managed PP-OCRv6 inference; tiny is embedded and works offline, while the optional high-accuracy small model downloads once on request. Scanned pages become searchable without a native OCR library. |
| MVVM | CommunityToolkit.Mvvm | Small, source-generated, no framework lock-in. |
| Compilation | NativeAOT (Windows, Linux, macOS) | No JIT at startup: measured 0.7 s to first window against 5.0 s on Windows. |

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download) for building.
- Windows 10/11, macOS 13+, or a modern Linux desktop (X11 or Wayland). Windows 11 is
  required for Snap Layouts from the custom maximize button; Windows 10 uses the same
  titlebar without the Snap flyout.
- On Linux, the usual Avalonia desktop dependencies (X11/Wayland, fontconfig,
  and OpenGL or a software renderer) must be installed. Rendering uses the
  fontconfig-enabled SkiaSharp build, so system fonts are required. Install a CJK
  font such as `fonts-noto-cjk` to read Chinese or Japanese documents.

The published builds are self-contained; end users do not need .NET installed.

The Linux build is produced on Ubuntu 22.04 and therefore needs glibc 2.35 or newer
(Ubuntu 22.04+, Debian 12+). NativeAOT links against the build machine's glibc, so an
older distribution will refuse to start the binary.
Building the NativeAOT release additionally needs a C++ toolchain: the MSVC build tools
and the Windows SDK on Windows, Xcode on macOS, clang on Linux. A plain `dotnet build`
does not.

## Run from source

```bash
git clone https://github.com/RyzenWang/AirPDF.git
cd AirPDF
dotnet run --project src/AirPdf.App
```

Open a PDF with the **Open** button, drag one onto the window, or pass a path:

```bash
dotnet run --project src/AirPdf.App -- /path/to/document.pdf
```

## Build and test

```bash
dotnet restore AirPdf.sln
dotnet build AirPdf.sln -c Release
dotnet test AirPdf.sln -c Release
```

The suite currently has **297 tests** (124 Core, 173 App). It uses
`tests/Assets/sample.pdf`, an eight-page document that exercises Latin and Chinese text,
mixed typography, and search geometry. `AirPdf.App.Tests` adds headless Avalonia coverage
for the XAML and tab strip, opening, search, selection, zoom, language switching,
reading-position restore, and the Windows Snap Layout hit-test marker.

## Publish

Framework-dependent build:

```bash
dotnet publish src/AirPdf.App -c Release -r linux-x64 --self-contained false
```

Self-contained single file:

```bash
dotnet publish src/AirPdf.App -c Release -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true
```

NativeAOT, which is what every release ships:

```bash
dotnet publish src/AirPdf.App -c Release -r win-x64 `
  -p:PublishAot=true `
  -p:StripSymbols=true
```

Supported runtime identifiers include `win-x64`, `win-arm64`, `linux-x64`,
`linux-arm64`, `osx-x64`, and `osx-arm64`.

### Packages, installers, and automatic updates

Tagged releases are packaged with [Velopack](https://velopack.io/):

- **Windows x64: [Microsoft Store](https://apps.microsoft.com/detail/9pnsx3223qh1)** — recommended,
  and updates arrive through the Store
- Windows x64 portable: `AirPDF-win-Portable.zip` — unzip anywhere and run `AirPdf.exe`
- macOS arm64 / x64: `AirPDF-osx-*-Portable.zip` — unzip and drag `AirPDF.app` to Applications
- Linux x64: portable `.tar.gz`

**The installers are not published yet.** The builds are unsigned, so `Setup.exe` and the
`.pkg` would be stopped by SmartScreen and Gatekeeper on first launch, and that reads as a fault
in the reader rather than in its distribution. The portable archives stay available; the first
launch may still need *More info → Run anyway* on Windows, or right-click → *Open* on macOS.
The installers return once a signing certificate is configured.

Installed Velopack builds check GitHub for a newer stable release, download it in the
background, and show a **Restart to update** action. Microsoft Store builds update through
the Store. Portable and source builds do not self-update.

The workflow also contains optional Windows code-signing and macOS
codesign/notarization steps. See [docs/SIGNING.md](docs/SIGNING.md) for how to
obtain the certificates and store them as secrets, and
[docs/DISTRIBUTION.md](docs/DISTRIBUTION.md) for the exact release process.

`packaging/signing/Set-SigningSecrets.ps1` validates a certificate and uploads
it. The **Signing check** workflow verifies the configuration without publishing
anything, and passes once the certificates are in place:

```bash
gh workflow run signing-check.yml --repo RyzenWang/AirPDF
```

> Release binaries are currently unsigned. Windows SmartScreen and macOS
> Gatekeeper may ask for confirmation until signing is added.

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+O` / `Cmd+O` | Open a PDF |
| `Ctrl+W` / `Cmd+W` | Close the tab (asks before discarding unsaved markup) |
| `Ctrl+N` / `Cmd+N` | Open a new window |
| `Ctrl+T` / `Cmd+T` | Open a new tab |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / previous tab |
| `Ctrl+F` / `Cmd+F` | Find in document |
| `Ctrl+P` / `Cmd+P` | Print (Windows, Linux, macOS) |
| `Ctrl+D` / `Cmd+D` | Add a bookmark at the current position |
| `Ctrl+Shift+H` / `Cmd+Shift+H` | Highlight the selected text |
| `Ctrl+Shift+K` / `Cmd+Shift+K` | Turn drawing on or off (freehand ink) |
| `Ctrl+S` / `Cmd+S` | Save the document, highlights included |
| `Ctrl+Shift+S` / `Cmd+Shift+S` | Save as… |
| `Ctrl+Z` / `Cmd+Z` | Undo the last markup change (last 100 steps are kept) |
| `Ctrl+Y` / `Cmd+Y` | Redo |
| `F3` / `Shift+F3` | Next / previous search match |
| `Alt+Left` | Return to the previous position |
| `Alt+Space` | Open the window system menu (Windows) |
| Drag on text | Select characters |
| Double-click | Select a word |
| `Ctrl+C` / `Cmd+C` | Copy the selected text |
| `Ctrl+A` / `Cmd+A` | Select all document text (up to 1,000 pages) |
| `Enter` | Jump to the typed page, or run a search |
| `Esc` | Leave drawing or erasing mode, clear the selection, close search, dismiss an error, or leave full screen |
| `Ctrl++` / `Ctrl+-` | Zoom in / out |
| `Ctrl+0` | Fit page |
| `Ctrl+1` | Actual size |
| `Ctrl+2` | Fit width |
| `Ctrl` + wheel | Zoom |
| `Ctrl+Shift+L` | Toggle English / 简体中文 |
| `F5` | Play presentation from the current page |
| `F11` | Toggle full screen |
| `↑` / `↓` | Scroll up or down a step |
| `Page Up` / `Page Down` | Scroll up or down a screen |
| `Home` / `End` | Jump to the start or the end of the document |

Right-clicking the page canvas opens a menu for copying the selection, selecting
the whole document, and showing the file in its folder.

## Architecture

```
┌─────────────────────────────┐
│ AirPdf.App (Avalonia)       │
│  views · view models        │
│  bitmap conversion · input  │
└──────────────┬──────────────┘
               │
┌──────────────▼──────────────┐
│ AirPdf.Core                 │
│  PdfDocumentService         │  PDFium
│  PdfSearchService           │  PDFium text layer
│  SettingsService            │  JSON in the user profile
└─────────────────────────────┘
```

- `AirPdf.Core` has no Avalonia dependency and can be reused by a CLI, tests,
  or another front end.
- PDFium is single-threaded by design, so all native calls are serialized
  through one process-wide priority gate.
- Pages are rendered to `WriteableBitmap` objects, reused through a small
  generation-scoped pool, and evicted when they move outside a small window
  around the current page.
- The page list is a virtualizing `ListBox` with a custom template; the scroll
  position drives current-page detection and thumbnail selection.
- On Windows, `SystemDecorations.BorderOnly` plus an extended client area replace
  the non-client caption with the existing top bar. The maximize button is exposed
  as `HTMAXBUTTON`, and a small `WM_NCMOUSEMOVE` hook keeps its hover state while
  Windows 11 handles Snap Layouts. Right-clicking the caption strip or pressing `Alt+Space`
  opens the native system menu through `GetSystemMenu`/`TrackPopupMenu`, and the
  `Activated`/`Deactivated` events drive caption opacity. Other platforms leave window
  chrome alone.
- Search reads the PDF text layer once, groups matches by page, and maps word
  bounding boxes back to normalized overlay rectangles.

More detail: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Project layout

```
src/
  AirPdf.Core/          PDF services, models, settings
  AirPdf.App/           Avalonia desktop application
tests/
  AirPdf.Core.Tests/    Open, render, search, and failure tests
  AirPdf.App.Tests/     Headless view-model, XAML, and end-to-end tests
  Assets/               Reproducible sample PDF and its HTML source
docs/                   Screenshots and architecture notes
```

## Limitations

- No form filling or PDF text editing.
- Printing works on Windows, Linux and macOS (the Unix side needs CUPS's `lp` and `lpstat`, and
  the queue's driver decides whether orientation and colour are honoured).
- Only `http`, `https`, and `mailto` link targets are followed; `Launch` and
  remote-`GoTo` actions are ignored so a document cannot start a program.
- Tabs are document sessions. The brand block returns to Home and is not a separate tab;
  closing the last document tab returns to Home. `Ctrl+W` asks before discarding unsaved
  markup.
- Windows 11 Snap Layouts are supported; Windows 10 has the same custom buttons but no Snap
  flyout.
- Custom titlebar integration is Windows-only. macOS and Linux keep their native
  decorations and place the tab bar below them.
- Release binaries are signed only when the maintainer signing secrets are
  configured. Unsigned Windows/macOS builds may show platform warnings.
- Mobile and browser targets are out of scope for the desktop reader.
- OCR covers Chinese, English and common Latin text through the embedded PP-OCRv6 tiny
  model. It is tuned for legibility rather than archival accuracy, and recognition is never
  started automatically; a scanned page stays a plain image until the reader asks for OCR.

## Roadmap

- [x] PDF hyperlinks and internal link navigation
- [x] Native printing on Windows, Linux and macOS
- [x] Per-document bookmarks
- [x] Rotated pages (links, search highlights, text selection)
- [x] Highlight, underline, strikethrough, and squiggly annotations, saved with "Save a copy"
- [x] Ink and sticky-note annotations, plus a markup sidebar
- [x] Multiple windows
- [x] Tabs
- [x] Unified tab/title bar with Windows 11 Snap Layouts
- [x] Windows titlebar system menu and inactive caption states
- [ ] Additional UI languages (English and Simplified Chinese are available)
- [ ] Configure production Windows signing and Apple notarization credentials
- [x] NativeAOT (Windows, Linux, and macOS)
- [x] UI/end-to-end coverage for zoom, search, language switching, and updates
- [x] OCR for scanned PDFs: image-only pages can be recognized on demand, after which text
  can be selected, searched and copied. The embedded PP-OCRv6 tiny model keeps the feature
  offline and free of native dependencies.

Contributions and issue reports are welcome. If you want to pick up a roadmap
item, open an issue first so we can keep the design coherent.

## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request. The
project follows the [Contributor Covenant](CODE_OF_CONDUCT.md). Security issues
should follow [SECURITY.md](SECURITY.md), not the public issue tracker.

## License

AirPDF is released under the [MIT License](LICENSE). Third-party components and
their licenses are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

---

<sub>Also available in [简体中文](README.zh-CN.md).</sub>
