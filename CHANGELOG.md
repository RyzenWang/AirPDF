# Changelog

All notable changes to AirPDF are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
semantic versioning once it reaches 1.0.

## [0.9.8] - 2026-12-24

### Added

- Middle-button autoscroll in the reading canvas. A middle-click places a 34px anchor fixed to
  the viewport; moving at least 12 DIP above or below it scrolls toward the start or end, speed
  rises linearly with distance and is capped at 960 DIP/s. Returning to the middle pauses; left
  click (consumed, so it cannot select text or hit a link), a second middle-click, `Esc`, the
  wheel, leaving the canvas, losing focus, zoom/layout changes and tab changes end the gesture.
  A left click or `Esc` stops it promptly without inertia. Reaching either document end keeps
  the gesture active and shows a localized boundary label, so reversing continues without
  another click. While scrolling, two seconds without meaningful pointer movement fade the
  HUD out and the page keeps moving; moving more than 2 DIP brings the same anchor back. The
  first activation shows a one-time hint, the HUD follows the light, dark and high-contrast
  themes, and state changes are announced through a polite live region.

## [0.9.7] - 2026-12-21

### Added

- Presentation playback. The new play button in the toolbar, or `F5`, starts a full-screen,
  single-page show from the current page. Pages dwell for 2 seconds by default, measured after
  the page settles; the 320 ms push/fade transition is extra. The floating dock shows a
  countdown ring, pause/resume, manual page controls, and an interval picker with 2, 5, 10
  and 15 second options. It hides after 2.4 seconds of pointer inactivity while playing
  (the first-entry key hint fades after 4.2 seconds) and comes back on pointer movement or a
  key press. `Space` pauses or resumes, arrow keys turn pages, and `Esc` or `F11` leaves the
  show. The last page stops playback and offers Replay from start and Exit instead of
  looping. Reader zoom, window state and chrome are restored on exit, and the reader lands
  on the page that was showing when the show ended. The transition is skipped when the OS
  requests reduced motion. The toolbar also tightens its icon rhythm at narrow window widths
  so the new button fits alongside the existing controls.
- Presentation mode v2. Entering a show now starts in manual browsing instead of
  auto-playing; `Space` or Play starts the countdown, and the existing 2/5/10/15 second
  interval picker remains. The dock adds temporary Ink, Eraser, Undo, and Browse tools,
  with a pen-shaped cursor and a 100–400% zoom group. The mouse wheel zooms around the
  pointer, dragging in Browse pans a zoomed page, and turning a page resets zoom and pan.
  Ink is per-page temporary data; switching from autoplay to Ink or Eraser pauses, and
  ending the presentation clears every stroke without touching reader annotations or the
  PDF. In Browse, clicking a stroke selects it; holding the left button drags it, and the
  small floating bar (or `Delete` / `Backspace`) deletes it. Move and delete actions are
  undoable, `Esc` clears a selection and leaves a tool before exiting, and an exit message
  reports how many temporary strokes were cleared.
- A labelled **More** menu (`⋯`) at the end of the right-hand toolbar group now holds Print,
  Hide/Show sidebar, Language, Theme and Document details. The reader tools Search, OCR,
  presentation playback and single/two-page view stay on the toolbar. Language and Theme
  show their current value and open checked submenus to the left; the sidebar row names the
  action it will take. Arrow keys, Tab, Enter, Left and Escape work through the menu, clicking
  outside closes it, and keyboard focus uses an accent outline. Existing shortcuts such as
  `Ctrl+P` are unchanged, and on home only the language and theme rows are present.

### Changed

- The bookmark sidebar is now a left-aligned index instead of inheriting the centered
  thumbnail rail. Rows share one text axis, have a light hover/pressed/focus treatment, and
  show a drag lift plus a 2px insertion line for the drop target. The add action is a quiet
  34px outlined row with its own `Ctrl+D` keycap; the empty state explains how to add the
  first bookmark.
- Generated page names are no longer repeated: an unnamed bookmark shows `第 N 页` / `Page N`
  once, while a renamed bookmark shows its name above a smaller page subtitle. Bookmark
  titles, the sidebar and the cross-document overview follow a language switch, including
  generated page names saved by older builds.
- The print dialog now uses a 44px AirPDF title bar on Windows instead of the native caption.
  It shows the document name on the left and only a close button on the right; minimize and
  maximize are no longer offered, while dragging the bar and resizing the window still work.
  A transparent, rounded window frame with a two-layer warm shadow lifts the dialog clear of
  the reader behind it. A stronger warm-gray outline, drawn above the clipped surface, keeps
  the rounded corners legible; invisible edge grips keep the window resizable. The print
  settings, preview and footer actions are unchanged, initial focus stays on the printer
  picker, and the close button follows the main window's hover/pressed treatment.

### Fixed

- Page-space conversions now include the origin of the visible media/crop box. Text selection,
  links and every annotation type stay aligned on documents whose crop box is not anchored at
  `(0, 0)`; rotated pages keep their existing quarter-turn mapping.
- Pen and eraser cursors now refresh when the mode or active tab changes while the pointer is
  stationary, and link hover no longer replaces the tool cursor. Switching tabs therefore keeps
  each tab's pen or eraser icon until that mode is actually turned off.
- Presentation-mode controls now use true visual centring: the keyboard-guide arrow
  symbols and keycap labels are no longer clipped or high in their keycaps, and the
  pause, play, page-chevron, replay, interval-chevron and check icons are centred inside
  their buttons and circles. Non-square path icons are now scaled via a square 24-unit
  viewbox instead of Avalonia's top-left-anchored uniform shape stretch. The toolbar's
  presentation entry uses the same square viewbox treatment, so its play triangle sits
  on the button's optical centre instead of leaning left.

## [0.9.6] - 2026-12-15

### Added

- Printing, on Windows. `Ctrl+P` or the new toolbar button opens an in-app print dialog with
  the printer, copies, portrait/landscape, all pages or a typed range, colour, and a live
  preview of the page that will print. The options start from the printer's own DEVMODE and
  the driver merges the changes. "Use the system print dialog…" still opens the native property sheet
  for paper size, duplex and driver-specific settings. The job prints a snapshot written with
  `FPDF_SaveAsCopy`, which means unsaved highlights, ink and notes come out on paper exactly
  as they appear on screen, and the reader keeps scrolling while pages spool. Each page is
  drawn through PDFium's EMF device, so text and lines stay vector at the printer's
  resolution. The status bar shows page progress and a cancel button, and cancelling aborts
  the spooled document instead of leaving it to print.
- Printing, on Linux. `Ctrl+P` opens the same print dialog with its live preview; the snapshot
  is then handed to CUPS: queues come from `lpstat -e`, the page range is passed as
  `page-ranges`, and copies are submitted one job each because `lp -n` was silently ignored by
  the CUPS-PDF queue on the test machine. Cancelling runs `cancel` on the jobs already queued.
  Orientation and colour go out as IPP attribute requests, which a real printer driver usually
  honours and a pure PDF queue may not. The system-dialog link is hidden (there is no native
  dialog to borrow). Needs `cups-client` (`lp` and `lpstat` on PATH); without it the toolbar
  button stays hidden, exactly as on an unsupported platform.
- Printing, on macOS. macOS is CUPS underneath too (Apple ships CUPS with `lp`, `lpstat` and
  `cancel`), so it uses the same CUPS service, the same dialog and the same mapping as Linux:
  queues from `lpstat -e`, page ranges as `page-ranges`, one submission per copy, cancel
  through `cancel`. The `.app` is not sandboxed, so starting `/usr/bin/lp` is allowed; the
  button hides when CUPS's command-line tools are missing. No native print panel yet.

### Fixed

- Cancelling the "Save Print Output As" dialog that Microsoft Print to PDF shows for each job
  no longer reports `StartDoc failed (Win32 error 1223)`. The driver's `ERROR_CANCELLED` is a
  cancelled print, not a failure: the reader gets the quiet "Printing cancelled" status.

## [0.9.5] - 2026-12-11

### Added

- Text recognition (OCR) for scanned PDFs. The toolbar OCR button runs the scope selected in
  its caret flyout: the whole document by default or the current page; the same two commands
  are in a new OCR submenu of the page right-click menu. Pages that already have a text layer
  are skipped, and the search panel offers the same whole-document pass when a search finds
  nothing. The status bar shows progress with a compact cancel button. Recognized text then
  behaves like any other text layer: search, selection, copy and highlights all work. The
  PP-OCRv6 tiny model is embedded in the app, inference is pure managed CPU code with no
  native OCR library, and nothing is downloaded; recognition is never started automatically.
- The OCR pass is now visible while it runs: a soft teal beam sweeps the page, the toolbar
  button carries a progress ring, the thumbnail rail marks the page being recognized and
  ticks each page as it finishes, and the status bar shows determinate progress with cancel.
  When the pass ends, the lines that just became searchable flash once. The animations are
  skipped when Windows' "show animations" setting is off.
- OCR can switch to a high-accuracy mode from the OCR flyout: the optional PP-OCRv6 small
  model is downloaded on first use (about 30 MB, SHA-256 verified, cached locally) and is
  roughly twice as slow as tiny but recognises hard scans more reliably. The switch is
  off by default; standard OCR stays fully embedded and offline. If the download fails, the
  toggle stays off and a localized error is shown.

### Fixed

- OCR selection rectangles now reach the first and last glyph on every line. CTC character
  boxes are slightly inset from the detector's line box, so a whole-line selection looked
  clipped at both ends, most visibly on short signature lines. The OCR text layer stretches
  only the two edge character boxes to the detected line box; the recognised text and the
  inner character alignment are unchanged.

## [0.9.4] - 2026-12-09

### Fixed

- Highlights, underlines, strikethroughs, and squiggles run continuously across the words of a
  line instead of stopping at every word boundary. Selection rectangles were built one per word,
  and every rectangle became its own annotation quad, so PDFium drew a separate mark for each
  word and left the spaces between them uncovered. Letter-spaced headings and the wide gaps after
  full-width punctuation are covered too.

## [0.9.3] - 2026-12-03

### Fixed

- A text annotation is written wrapped to the box the reader drew, and the box grows downwards when
  the wrapped words need more room. Before, a line longer than its box was clipped to the box, so
  the words past its edge were not drawn at all.
- Text in plain ASCII is drawn with the standard Helvetica, which the file does not need to carry.
  Before, a one-line note added about 5 MB to the saved file, because the whole CJK font was
  embedded; SimHei alone is 9 MB. Text that needs CJK still embeds a font that covers it.
- The inline text editor stays on its page while the document scrolls or zooms. Before, it stayed
  where it was on the screen, so the words were written at a different spot from the one the reader
  clicked. An open editor whose page scrolls out of the list is parked, and it comes back with the
  page.
- Clearing the words of an existing text annotation and confirming removes the annotation, as the
  bin does. Before, the editor closed and the old text stayed in the document.
- In text mode, a press on the words of an existing text annotation reopens that annotation for
  editing. Before, the press started a new box on top of it.
- The editor's line pitch is the one the annotation is written with: 1.25 times the font size.
- Rewriting a text annotation rebuilds it instead of editing it in place. PDFium keeps an
  annotation's appearance at its old rectangle, so words written into a moved or resized box were
  clipped away and the edit looked like it never reached the page.
- Deleting a text annotation repaints the page, so the deleted words no longer stay on screen.
- A note that is being re-edited is no longer drawn on the page under the editor, so its words
  appear once instead of twice at slightly different positions. The annotation is only kept off
  the screen while the editor is open: committing, cancelling or saving puts it back.
- The package carries a resource index. Without `resources.pri` Windows cannot resolve the
  `targetsize` and `altform-unplated` icon variants, so it drew the unqualified icon on a plate: the
  taskbar squared off the app icon and filled its rounded corners with the user's accent colour. The
  build now generates the index and fails if it is missing or has no unplated entries.
- Any plate that still appears uses the brand colour instead of the accent colour: the manifest said
  `BackgroundColor="transparent"`, which Windows fills with the accent colour.

### Changed

- The text annotation tool is offered again: its toolbar button and the page menu's **Add text**
  item are visible while a document is open.
- The text palette says that its colour covers the whole note. A text annotation carries one
  colour, so selecting a few words and picking a colour recolours all of it; the line in the
  palette is there so that stops reading as a bug.

## [0.9.2] - 2026-12-01

### Changed

- Vertical scrollbars keep a constant 10 dp thumb in every state instead of a 2 dp
  hairline that swelled to the full 16 dp gutter on hover. Hover and press now change
  only the colour; the 16 dp hit area is unchanged, and the thumb stays visible on both
  the warm chrome and the white page it floats over.
- Scrolling renders newly revealed pages at 80% of the display width (was 65%) and
  refines them 120 ms after the last scroll (was 220 ms), without the extra 90 ms
  debounce. The upscale drops from 1.54x to 1.25x, and the sharp bitmap arrives about
  180 ms sooner on a 150% display.

### Fixed

- The sidebar's navigation tabs no longer run under the collapse button: the chevron
  moved to the NAVIGATE row, so Pages / Outline / Bookmarks / Markup fit the rail
  instead of Markup being clipped at its edge.


## [0.9.1] - 2026-11-27

### Added

- The document tabs that were open when the last window closed are restored on the next
  launch, in their previous order and with the same tab selected. Missing files are skipped.
- A document tab's context menu can now open the file's containing folder.
- Opening the containing folder now brings the Explorer window to the foreground instead
  of leaving it behind the reader.
- Selected text now has a floating markup bar for underlines, strikethrough, squiggly
  underlines, and the existing highlight, with a shared colour palette.
- The sidebar has a **Markup** tab listing highlight, underline, strikethrough, squiggly,
  ink, note, and text annotations by page; clicking one scrolls to the annotation's
  position on the page rather than only selecting the page.
- Loading the Markup tab streams the current page and then annotation batches, releases the
  PDFium gate between pages so rendering and editing can interleave, and caches the result
  across tab switches.
- New markups are appended to an open Markup tab instead of rescanning the whole document;
  undo/redo only mark the list dirty for the next tab activation.

### Fixed

- The floating text-markup bar no longer triggers Avalonia's "infinite layout loop" on a
  very long document. Its position is updated by bounded one-shot retries rather than a
  layout-updated handler.
- Markup navigation now re-aligns against the live page view after the virtualized canvas
  settles, so a 9,000-page document lands on the annotation instead of a neighbouring page.
- Starting an edit during the Markup tab's background scan no longer cancels and restarts
  the scan or blocks rendering behind one long lock.
- Switching tabs while a deferred page, reading-position, or markup jump is still retrying no
  longer scrolls the newly selected document to the old document's page. The retry chains now
  carry the tab they were started for and stop as soon as it is no longer the one on screen.
- A markup read that finishes after an edit no longer writes its pre-edit result back into the
  markup cache. That write re-seeded the cache the edit had just cleared, so the next
  right-click or eraser hit test could target an annotation that was already gone.
- A failure while confirming or releasing documents on close no longer escapes the window's
  `async void` close handler. The window stays open with the unsaved markup intact, the failure
  is logged, and the reader is told why the window did not close.
- A text prompt that fails while adding a note is reported through the normal error path instead
  of propagating out of the menu item's `async void` handler.

### Changed

- The text annotation tool is built but not offered yet: its toolbar button and the page menu's
  **Add text** item are hidden while its placement behaviour is reworked. The command, the inline
  editor, the annotation rendering and their tests stay in place, so bringing it back is a matter
  of showing the two entry points again.

## [0.9.0] - 2026-11-14

### Added

- The toolbar now has a view-mode button for single-page and two-page spreads. Pages are
  paired side by side in the same virtualized canvas, and the mode keeps the current page.
- `F11` now enters a true content-only reading mode: tab strip, toolbar, status bar and
  thumbnail rail are hidden until the reader leaves fullscreen.
- Entering reading mode refits the page to the newly available width; leaving fullscreen
  restores the zoom and zoom mode that were active before.
- In reading mode, moving the pointer to the top edge reveals the titlebar and toolbar so
  the window can be dragged or fullscreen exited; moving back into the page hides them
  again. The sidebar and status bar stay hidden.

### Fixed

- Icons in the packaged app no longer draw smaller than their neighbours. Every app-list
  canvas carried the artwork inset at 64% of its size, and no `altform-unplated` variants
  existed at all, so Windows shrank the icon again in the Start menu. The app-list family
  now fills its canvas edge to edge and covers all 14 target sizes in the plain, unplated
  and light-unplated forms, and the medium tile mark went from 66px to 108px in its 150px
  tile.
- The `.pdf` icon no longer draws small and off-centre on the desktop. The file type
  association pointed `uap:Logo` at the 44px app-list logo, and the shell renders that
  reference as a single bitmap without resolving `targetsize` variants: at the desktop's
  48px it pasted the 44px image into the top-left corner, and at 96px and above it wrapped
  the same 44px image in a much larger canvas. The file type now has its own 256px logo,
  which covers every size Explorer asks for.
- The build measures both icon families after packing — app-list coverage, file-type
  coverage and tile mark size — so a padded or undersized asset fails instead of shipping.
- The fullscreen hint no longer points at the hidden top-right exit button; `Esc` and `F11`
  remain the exit paths.

## [0.8.0] - 2026-11-09

### Added

- White is now available in the shared markup palette, including the ink colour picker.

### Changed

- The selected ink colour in the palette now has a thick accent ring and a check mark, with
  a contrasting dark/light check so it stays visible on every swatch including white.
- Document metadata and the outline now load on demand from the resident PDFium handle,
  only when the reader first opens the contents or document-information panel. Opening a
  document no longer pays for either parse, and the separate PdfPig dependency is gone.
- PDFium's native gate is priority-aware: a visible page render is handed the gate before
  queued text extraction, link loading, or search work. A long search now yields between
  pages instead of making the visible page wait for the whole scan.
- Scrolling and zooming now render new pages at 65% width and use medium-quality bitmap
  interpolation; once the reader pauses for 220ms, affected pages refine to the full
  target size and high-quality interpolation.
- Retired page bitmaps go through a small generation-scoped pool instead of being
  reallocated from scratch on every render. When the source and target strides match, the
  pixel copy is one bulk block instead of one copy per row.
- Page trims now walk a set of pages that actually hold bitmaps, thumbnails track their own
  populated set, and text trimming walks the loader's loaded pages. Zoom updates only the
  realised page views; scroll layout is computed from page points and the zoom factor.
  Long documents no longer scan every page for each turn or zoom tick.
- Thumbnails reuse the page's decoded bitmap when it is already available and downscale it
  instead of asking PDFium to render the page a second time at thumbnail size.
- Large-document searches use PDFium's native text search to reject non-matching pages
  before their words and character boxes are materialized. Search progress updates are
  throttled to 100ms instead of posting once per page.
- Queued page renders are coalesced by document/page/kind, so a newer request supersedes
  an older queued render instead of making the worker execute stale pages first.

### Fixed

- Indeterminate progress bars now only animate while their operation is active. The busy
  overlay's spinner had continued repainting the hidden welcome screen after a document
  finished opening, keeping one CPU core busy until the window was minimised. Page,
  thumbnail, and search spinners are gated the same way.
- Toolbar clicks are no longer mistaken for text-selection presses when a page is scrolled
  partly behind the toolbar. Position-based page hit-testing is now clipped to the page
  list bounds, and a selection press must originate inside a page view.
- Search previous/next controls stay hidden until a search returns results and while a
  search is running, so the loading bar no longer overlaps them.

## [0.7.0] - 2026-11-08

### Added

- The Windows custom titlebar now opens the native window system menu on right-click or
  `Alt+Space`.
- Caption buttons dim while the window is inactive.
- A system tray icon can restore, hide, or open a new AirPDF window, and exit the app.
  Closing a window still exits; use **Hide to tray** to keep reading sessions alive.
- Tabs can be dragged into a new order. Dragging near either edge auto-scrolls the strip,
  and tabs slide into their new positions instead of snapping. Right-clicking a tab offers
  **Close tab** and **Close other tabs**; both use the existing unsaved-changes confirmation.

### Changed

- Text selection is character-granular: dragging selects the characters between the two
  points instead of snapping out to the words they fall in, so a copy takes exactly what was
  highlighted. Double-click still takes a whole word. Each word keeps the box of every
  character PDFium reported, and adjacent characters are merged into runs before they are
  painted, so a highlight is still a few rectangles rather than one per glyph.
- The arrow keys now scroll the page canvas by a small step, and `Home` / `End` jump to the
  start and end of the document. The canvas is a list of pages, so its own keyboard handling
  answered every arrow press by selecting the next item - a whole page - which threw the reader
  off the line they were following. `Page Up` / `Page Down` still scroll one screen.
- Page navigation now sits at the far left of the toolbar, aligned with the thumbnail rail;
  the remaining document tools stay centred.
- The app icon now uses the orange brand tile and white paper plane from the titlebar
  instead of the dark navy tile. Windows ICO, macOS ICNS, Linux PNG and Store artwork were
  regenerated from the same mark.

## [0.6.0] - 2026-11-05

### Changed

- Page renders now go through one process-wide priority lane: visible pages run before
  thumbnails, and one worker keeps PDFium calls serialized without a FIFO queue.
- Search reports progress while it scans and says when the result list was cut off at 250
  matches.
- Closing a tab or window now releases its PDFium session off the UI thread. Opening a
  several-thousand-page document measures page sizes in chunks instead of holding the
  process-wide PDFium gate for the whole open.
- Page bitmaps are capped at 128 MB in addition to the page-distance rule, and the first
  render of a page no longer waits 90 ms before showing anything.
- Zooming keeps the reader's position within the current page instead of re-centring the
  page on every step.
- The tab strip scrolls horizontally when there are more tabs than fit, and `Ctrl+N` now
  opens a new window as documented.
- The brand, Open button, and document tabs now share one workspace bar above the
  toolbar. The selected tab is a warm pill with light/dark/high-contrast tokens; at the
  minimum window width the two fit shortcuts fold into the existing zoom menu.
- The new-tab button now follows the last tab, then pins to the visible edge of the tab
  strip once the tabs start scrolling, so it never scrolls out of reach.
- Windows now uses a managed custom titlebar: the 44px workspace bar also carries the
  minimise, maximise/restore and close controls, with a drag region and double-click
  maximise. Windows 11 Snap Layouts are enabled on the maximize control. The titlebar
  system menu is not wired yet. macOS and Linux keep their native decorations.
- The info panel's update button is hidden in Store and portable builds, where Velopack
  has no installed app to update.

### Fixed

- Windows 11 Snap Layouts work for the custom titlebar: the maximize/restore button is
  marked as `HTMAXBUTTON` and keeps its custom hover state.
- Microsoft Store/MSIX square logos are generated with the standard inset and include
  app-list `targetsize-*` assets. The old full-bleed 150×150 and 44×44 artwork made the
  installed app's Start icon look oversized.
- The theme button shows a monitor glyph while following the system theme. Theme cycling
  now skips the explicit light/dark mode that matches the current system appearance, so
  every click changes the palette: a light system cycles through Dark → Light → high
  contrast → System, and a dark system through Light → Dark → high contrast → System.
- High contrast now has its own yin-yang contrast glyph instead of reusing the dark-mode
  sun.
- In fullscreen, the top edge of the custom titlebar now starts a window drag and leaves
  fullscreen instead of being consumed by the resize border.
- The maximize control becomes an exit-fullscreen button in fullscreen. Exiting via that
  button, `Esc`, or `F11` restores the previous normal or maximized state.
- Entering fullscreen shows a top-centre, click-through hint for 3.5 seconds with the exit
  shortcuts and the exit button, on every entry.
- Closing a tab or window, or replacing the open file from a bookmark, now asks before
  discarding unsaved highlights, ink or notes. **Save** must succeed before the document is
  closed; **Discard** and **Cancel** are explicit choices.
- When an in-place save cannot replace the original file, the saved copy is kept and opened
  as the recovery session instead of being deleted. The error message names the recovery
  file, and a retry after the other handle is gone writes the changes through.
- Closing a tab now flushes its reading position before the stream is disposed, and closed
  tabs are removed from the window's tab list instead of being retained until exit.
- A scroll that was still being applied no longer reports an older page after the reader has
  moved on. Closing a tab right after opening a document used to save page one and reopen
  there, discarding the page the reader had actually reached.
- The text layer is no longer parsed for every page that scrolls past. Parsed words are kept
  only around the current page (or pages in the active selection), and `Ctrl+A` refuses
  documents above 1,000 pages rather than loading every page at once.
- Thumbnail rail items release their bitmaps once they are far from the current page, and a
  reused rail container deactivates its previous thumbnail.
- A superseded scroll callback can no longer clear the scroll-sync guard or write its old
  position after a newer navigation.
- The tab strip's horizontal scrollbar is capped at a 4px hairline instead of expanding
  over the tabs while scrolling.
- The fit-width toolbar icon is now vertically centred like the other toolbar glyphs.

## [0.5.0] - 2026-11-04

### Added

- Erasing: a button beside the pen rubs out whatever markup the pointer passes over, and a whole
  drag becomes one undo step.
- Removing markup: **Remove annotation** in the page menu takes away whatever sits under the
  pointer - a highlight, a stroke or a note - as one action and one undo step.
- Clicking a sticky note shows its text in a small popup. The text is an annotation, so
  there was nothing on the page to click before this.
- Ink annotations: `Ctrl+Shift+K` (or the pen button) turns on drawing, and a drag on the page
  becomes a freehand stroke stored as an ink annotation. The stroke is drawn under the pointer in
  the colour it will keep, and both ink and notes can be undone and redone like any other markup.
- Sticky notes: **Add note** in the page menu asks for the text and pins it to the point you
  right-clicked. The text is stored in the annotation itself, so it travels with the file.
- A colour palette for markup, with the highlight colour and the ink colour chosen separately.
- The undo model records an action as a pair of closures rather than as highlight geometry, which
  is what let ink and notes join it without special cases.

### Changed

- Undo keeps the last 100 markup edits instead of growing for the whole session. Each step holds
  a snapshot of what it changed - an ink step holds all of that stroke's points - so an unbounded
  history kept data that could never be reached again. Older steps are dropped from the history;
  they stay in the document.
- One file is one tab: opening a document that a window already has focuses its tab instead of
  opening a second one, and **Open in new tab** is gone from the page menu. Two tabs over the
  same file meant two document sessions, and saving in either failed because the other held the
  file open.
- The pen and the arrow that opens its palette are one segmented control now: the group carries
  the hover and the active background, and a bar under the nib shows the colour the next stroke
  will have. The arrow used to be a smaller button with its own hover, which made the pair look
  unrelated.
- The ink palette previews the chosen thickness as a stroke sample in the current colour, so the
  slider shows what 3 means instead of only naming it.
- The drawing and erasing cursors are real bitmap cursors built from the tool icons, set once
  when the pointer enters a page. Drawing a glyph on every pointer move is what made those
  modes feel slow, and the glyph itself was painted behind the page, which is why no cursor was
  visible at all.
- The eraser sits directly beside the pen, before the zoom controls, rather than after them.
- Highlighting the same text twice stacks again, which is what a reader expects from pressing the
  same thing twice; the skip policy is still one property away.
- While a drawing or erasing tool is active, the pointer carries that tool over a page and
  stays an arrow everywhere else, so the tool is visible without guessing where it works.
- The status bar texts share one vertical alignment instead of sitting at different heights.
- **Highlight** in the page menu is a submenu now, so the colours appear on hover instead of after
  a click, and choosing one highlights the selection in it.
- The test suite no longer writes into its own fixture: several tests saved edits into the copied
  sample, and the next run inherited them. Each test now works on a private copy.
- Undo and redo sit next to each other in the toolbar; the pen moved after them.
- The page menu only offers what applies to what was clicked: a highlight can be highlighted, a
  note read, and any markup removed only when the pointer is actually on one.

### Fixed

- `Esc` now leaves eraser mode as well as drawing mode, so either tool can be dismissed from the
  keyboard. It used to clear drawing only, leaving the eraser active until its button was pressed
  again.
- Switching to the pen or the eraser left the selected word highlighted, which made selection
  and drawing look like modes that could be on at the same time. Entering either tool now clears
  the text selection; ink and eraser already turned each other off, so exactly one of select,
  draw, and erase owns the pointer.
- Opening a file that already had a tab created a second tab and a second document session over
  the same file. Saving in the new tab then failed with "the change could not be applied",
  because the first session still held the file open while the save tried to replace it. Opening
  a file now selects the tab that already has it - including a tab whose document is still
  loading - and drag and drop take the same path. A save that still finds the file locked by
  another window says so instead of showing a generic failure.
- Closing a tab could leave the window pointed at the tab it had just closed. Removing the
  selected item cleared the tab strip's two-way selection before the close handler looked at it,
  so Home was never selected; the welcome screen still appeared because the disposed view model
  reported no document, but opening the file from its recent list ran on that dead view model.
  The document loaded with a disposed renderer behind it - every page blank at the right reading
  position - and the next click crashed on the closed document service. Closing a tab now
  selects Home before the item is removed, the window falls back to Home if the selection is
  ever null, and a disposed view model or document service refuses to open a document again.
- Erasing a highlight or a stroke and then undoing it used to bring the markup back black.
  Rendering a page makes PDFium generate the annotation's appearance stream, and it discards the
  standard `/C` and `/IC` colour entries while doing so; the eraser's snapshot then had no colour
  left to restore. The colour is now also written to a private `AirPdfColor` key that survives the
  render and the save, and read from there first. Annotations from other applications still read
  through the standard entries, and a saved copy keeps this application's colours even after its
  pages have been viewed.
- The stroke under the pointer was always drawn two units thick, whatever the palette said, and
  jumped to the chosen width when the page was re-rendered. It is now sized in points scaled by the
  page's zoom, with the same round caps as the committed annotation, so releasing the pointer
  changes nothing.
- Choosing a pen colour while the eraser was on left both modes active: the pen looked selected
  while the pointer still erased, and clicking the pen seemed to do nothing. Picking a colour now
  leaves erasing, and the pen toggle always turns the eraser off.
- Highlighting the same text twice no longer stacks a second annotation on top of the first, which
  made it darker every time. The behaviour is a property (Skip for now, Stack available), so
  stacking later is a setting rather than a rewrite.
- A press that started on the toolbar could be taken for the start of a stroke, which swallowed the
  click: the whole toolbar went dead while drawing was on, including the pen that would turn it off.
  A stroke now only begins when the press starts inside the page list.
- The pen button is a plain toggle again. It no longer opens the palette from its own press handler,
  so it works both before and after a stroke; the ink colours moved to **Ink colour** in the page menu.
- Ink written by this app was read back with the wrong colour slot in some files, so removing a
  stroke and undoing it brought it back black. Ink is written to both slots and read from either,
  and its width is read back instead of being replaced with a default.
- A context menu still would not close when clicking elsewhere. Popups are their own visual root,
  so walking the window for open menus found nothing; the menus are now looked up from the
  controls that own them, and the note popup is dismissed on a press too.
- A stroke was drawn in the theme colour rather than the chosen ink colour, and it disappeared for a
  moment between the pointer being released and its own render. It now uses the ink brush while
  being drawn and stays on screen until the page has been redrawn with it.
- The pen button now leaves drawing mode when pressed again, instead of only Escape doing it.
- Clicking away from a selection, or pressing Escape, clears it: a select-all had no way back.
  Escape also leaves drawing mode, and right-clicking away from a selection clears it while keeping
  it when the click lands on the selection itself.
- A context menu stayed open when clicking elsewhere in the window. The page pointer handler
  marked the press as handled before the popup could see it, so the popup never dismissed itself.
## [0.4.0] - 2026-11-04

### Added

- Windows builds are available from the
  [Microsoft Store](https://apps.microsoft.com/detail/9pnsx3223qh1), which is now the recommended way
  to install on Windows: updates arrive through the Store and no unsigned installer has to be downloaded.
- Highlight annotations. Select text and press `Ctrl+Shift+H`; the selection becomes a highlight in
  the document and is drawn immediately. Right-click a highlight to remove it, `Ctrl+Z` and
  `Ctrl+Y` take either back, and the toolbar carries undo and redo buttons next to the navigation
  icons. One reader action is one undo step, so a highlight spanning eight pages goes back in one
  press.
- Saving. `Ctrl+S` writes into the document you opened: it saves to a temporary file beside it,
  swaps that in, and reopens, because PDFium reads through an open stream that has to be closed
  first. `Ctrl+Shift+S` is **Save as** and leaves the original alone.
- Per-document bookmarks: `Ctrl+D` marks the current page and scroll offset, the sidebar gains a
  Bookmarks tab, a bookmark can be renamed by double-clicking it, dragged into a different order,
  and the welcome screen lists bookmarks from every document.
- The welcome screen is the first tab, so the tab strip exists from the first document, and going
  home no longer closes what you were reading. The logo and wordmark are one button back to it, and
  a document already open in another tab is focused rather than opened twice.
- A crash log: unhandled exceptions on any thread are appended to `crash.log` next to
  `settings.json`.
- End-to-end tests that drive a real window with real key events, covering zoom, search, language
  switching, undo/redo, and the update banner.

### Changed

- The release page no longer offers the Windows installer or the macOS `.pkg` while the builds are
  unsigned: SmartScreen and Gatekeeper would stop the first launch and it would read as a fault in
  the reader. Portable archives stay, and Windows users have the Store.
- The toolbar's zoom controls share one size, and the new undo/redo buttons sit with the navigation
  icons rather than inside the zoom group.

### Fixed

- A highlight stayed invisible until the document was saved and reopened: the page already had a
  bitmap at that width, so the re-render that should have shown it returned early.
- Switching tabs left the previous document's pages active, keeping their bitmaps and re-rendering
  them in the background as memory crept up.
- Scrolling after a tab switch could overflow the stack, because the thumbnail list was scrolled
  from inside a layout pass.
- A save that could not replace the file used to strand the document: the session was closed before
  the file was swapped, so editing failed and rendering fell back to a transient handle per page. A
  read-only or busy file is now detected before the session is released.

## [0.3.2] - 2026-11-02

Every platform is now compiled ahead of time.

### Changed

- The Linux and macOS builds are published with NativeAOT too, so all three platforms start
  in well under a second instead of several. The Linux runner installs `clang` and
  `zlib1g-dev` for the native link; macOS uses the Xcode toolchain already on the runner.
- The release jobs and every pull request now fail on any AOT warning for each platform
  separately, because Windows says nothing about Linux or macOS: they have different
  toolchains and different native assets.

### Changed

### Fixed

- The Linux build no longer demands `GLIBC_2.38`. NativeAOT links against the build machine's
  glibc, and building on `ubuntu-latest` (24.04) produced a binary that died on 22.04 with
  "version `GLIBC_2.38' not found". The Linux jobs are pinned to `ubuntu-22.04` (glibc 2.35),
  and both workflows read the required symbol version off the produced binary and fail if it
  creeps above 2.35, since the failure is invisible until somebody runs it on an older
  distribution. Measured on the shipped binary: it needs at most `GLIBC_2.34`, which covers
  Ubuntu 22.04+, Debian 12+, and RHEL 9+.

## [0.3.1] - 2026-11-02

The Windows build is compiled ahead of time, and starts in well under a second.

### Changed

- The Windows build is published with NativeAOT. Milestone tracing put the previous 5.0 s
  to first window almost entirely in JIT compilation, spread evenly across Avalonia
  initialisation, XAML loading and first layout rather than in one slow call, so no cheaper
  change recovers the bulk of it. Nothing is compiled at startup now: 0.7 s to first window.
  The download grows only from 33.4 MB to 35.0 MB because Velopack compresses the payload,
  even though the uncompressed output is 60 MB against 28 MB.

  The publish step and every pull request now fail on any AOT or trimming warning, since
  either can remove a reflection path that only breaks at runtime. Velopack is no longer
  rooted for trimming: rooting it made the AOT compiler compile a COM shortcut class whose
  IL cannot be compiled, which warned that it would always throw. The app never reaches that
  code, so leaving it trimmable removes the warning and 1.1 MB.

  The update path was verified on the AOT build rather than assumed: installed from the
  Setup package, it reports IsInstalled, reads the real release feed, and against a local
  feed advertising a newer package it downloads and unpacks it.

## [0.3.0] - 2026-11-02

Rotated pages work end to end, and the Windows download halves.

### Changed

- The Windows build is trimmed, taking the download from 53 MB to 28 MB. The release
  step fails on any IL warning rather than shipping a build whose reflection paths were
  removed; the same check runs on every pull request. macOS and Linux are unchanged for
  now.
- The text layer is read through PDFium's text API instead of PdfPig, using the document
  handle pages are already rendered from. PdfPig applies `/Rotate` to its letters before
  grouping them, so rotated pages came back as single letters or reversed text; PDFium
  reports characters in reading order with boxes in unrotated page space. PdfPig still
  supplies metadata and the outline, and CJK text keeps its own per-character selection
  units because the search text no longer invents spaces between them.

### Changed

### Fixed

- Rotated pages are fully supported: links, search highlights, and text selection. Two
  halves were broken. Geometry: the document's page box already accounts for `/Rotate`
  while content rectangles do not, so they are mapped through a shared `PageGeometry`
  transform. Ordering: the text layer now supplies characters in reading order. Verified
  by rendering rotated fixtures and checking that every reported rectangle covers the ink
  that was drawn, rather than comparing a transform against itself.

## [0.2.1] - 2026-10-31

A packaging release. The application binaries are unchanged from 0.2.0; this
version publishes the signing tooling and makes the release pipeline state
explicit.

### Added

- `packaging/signing/Set-SigningSecrets.ps1` validates a Windows or macOS
  code-signing certificate (private key present, Code Signing extended key usage,
  not expired) and uploads it as the repository secrets the release workflow
  reads.
- `packaging/signing/New-TestCertificate.ps1` mints a throwaway self-signed
  certificate so the signing pipeline can be exercised without a purchased
  certificate.
- A `Signing check` workflow that inspects the configured credentials without
  publishing anything, and otherwise proves the signing path end to end with a
  temporary certificate.
- `docs/SIGNING.md` covering certificate acquisition, secret names, verification,
  rotation, and cost.

### Changed

- The release workflow now fails when signing is half configured (a certificate
  without its password, or a macOS certificate without the Apple credentials)
  instead of silently publishing an unsigned build, and records the signing state
  in the run summary.
- Certificate and key files are ignored by git so private material cannot be
  committed by accident.

### Notes

- No code-signing credentials are configured in this repository yet, so the
  published installers are unsigned.

## [0.2.0] - 2026-10-29

### Added

- Windows installer and portable package built with Velopack.
- macOS `.pkg` and portable package built with optional Developer ID signing
  and Apple notarization.
- In-app update checks, background downloads, and a restart-to-update action for
  installed Windows and macOS builds.
- Distribution guide covering release assets, required signing secrets, and
  end-to-end update testing.
- macOS `.icns` application icon.
- Back navigation: `Alt+Left` (and a toolbar button) returns to the position you
  were at before the last outline, thumbnail, search, or page-number jump.
- Clickable links: internal destinations jump to their page (and take part in back
  navigation), and `http`, `https`, and `mailto` links open in the system handler.
  A link shows a hand cursor and takes precedence over starting a text selection.
  `Launch` and remote-`GoTo` actions are deliberately ignored so a document cannot
  start programs.
- Per-document zoom memory: the zoom mode (fit width, fit page, or a manual
  factor) is restored the next time the document is opened.
- Reading progress percentage in the status bar.
- A high-contrast theme, selectable from the theme button.
- Right-click menu on the page canvas: copy selection, select all, and show the
  file in the system file manager.
- `F3` / `Shift+F3` for the next / previous search match.
- Accessible names for the toolbar buttons, inputs, and lists, so screen readers
  can announce them.
- Command line: `--help`, `--version`, a `--` path terminator, and a message
  when extra files were ignored.
- Multiple windows: `Ctrl+N` opens an empty one and the page menu can open the
  current document in a new window. New windows cascade instead of stacking on the
  first one, and only the first window restores the remembered position.
- Tabs: `Ctrl+T` adds a document to the current window, `Ctrl+Tab` cycles, and the
  page menu can open the current document in a new tab. Each tab keeps its own
  document handle, zoom, scroll position, search results, and reading position, so
  switching does not reload. The tab strip only appears once a second tab exists.

### Changed

- Windows now share one settings store, language, theme, and update channel
  instead of each loading and rewriting the settings file, where the last window
  to save discarded the others' changes. The automatic update check runs once per
  process rather than once per window.
- Release workflow now publishes Velopack installers and update manifests
  instead of plain archives for Windows and macOS.
- The theme button now cycles System → Light → Dark → High contrast instead of
  toggling two states, and "System" follows the OS while the app is running.
- Window position is remembered and validated against the current screens, so a
  window saved on a disconnected monitor no longer reopens off-screen.
- The recent-files shelf now shows all ten remembered documents; it used to show
  six while storing ten.
- Search-result navigation uses the result index instead of scanning the list.
- Text layers are loaded lazily as pages become visible instead of parsing the
  whole document when it opens.
- Page layout is precomputed so scrolling uses a binary search rather than
  walking every page.
- Selection and reading-position state moved into dedicated controllers.
- Release builds now run the full test suite before packaging, and CI runs the
  new headless Avalonia tests.

### Notes

- Windows Authenticode and Apple Developer ID credentials are supplied as
  repository secrets. Without them the workflow produces unsigned packages and
  skips notarization.

### Changed

### Fixed

- Rendering keeps the PDFium document handle open while a document is displayed instead of
  reparsing the file for every page. Measured on a 9,277-page / 35 MB document: a page
  render dropped from 0.72 s to 0.023 s, and opening dropped from 7.1 s to 1.9 s. Page
  counts and rendering results are unchanged apart from a one-pixel rounding difference in
  the derived page height.
- The page list now actually virtualizes. Its control template was missing the
  `ItemsPanel` binding, so the `VirtualizingStackPanel` was never used and every page in
  the document was realized at once. A 4,215-page document allocated 3 GB within 30
  seconds and stopped responding; it now stays around 300 MB and remains interactive.
- Opening a long document no longer scans every page dictionary just to record its
  rotation, which nothing read. Opening a 9,277-page document dropped from 54.7 s
  to 7.1 s, and a 4,215-page one from 24.6 s to 3.6 s.
- Opening a document no longer queues a page render at 100% and then renders
  again for fit-width.
- Closing a maximized window no longer overwrites the remembered restore size.

## [0.1.0] - 2026-10-28

First public preview.

### Added

- Cross-platform Avalonia desktop shell with a custom light and dark palette.
- PDFium page rendering with high-DPI sizing and a virtualized continuous page
  list.
- Thumbnail rail, document outline, page navigation, and zoom controls.
- Full-text search with page-grouped results and in-page match highlights.
- Word-level text selection across visible pages, with `Ctrl+C` copy, `Ctrl+A`
  select all, double-click word selection, and a status-bar copy action.
- Per-document reading position memory, storing the page, within-page offset,
  and a file fingerprint so changed files do not restore a stale position.
- English and Simplified Chinese interfaces with live switching from the toolbar
  or `Ctrl+Shift+L`; the choice is persisted.
- Password-protected PDF support.
- Drag and drop, command-line opening, recent files, and persistent settings.
- Atomic JSON settings storage in the platform application-data folder.
- MIT license, third-party notices, architecture notes, and CI workflows.

### Changed

### Fixed

- Zooming in and out could terminate the process. Cancellation tokens are now
  retired safely, and replaced page bitmaps are released after the compositor
  has had a chance to finish the frame.

### Known limitations

- Text selection is word-granular rather than character-granular.
- Text selection and search highlights are unavailable on pages with a non-zero
  `/Rotate` value.
- No annotations, form filling, printing, or PDF editing.
- One document per window; no tabs.
- Release binaries are unsigned.
