# Printing

Status: **printing is in the app on Windows, Linux and macOS**. `Ctrl+P` and the toolbar button open
an in-app print dialog with printer, copies, orientation, page range, colour and a live
preview. On Windows the native property sheet is one click away for paper size, duplex and
driver options; on Linux and macOS the snapshot goes to CUPS with `lp`. The job prints a
snapshot of the document, and the status bar carries progress and cancel. This file records
what was proved, how it is wired, how to run the tests, and what is left.

## How the app prints

1. `MainWindowViewModel.PrintCommand` writes a snapshot of the open document with
   `FPDF_SaveAsCopy`. It has to be a snapshot, not the file on disk: highlights and ink that
   have not been saved yet exist only in the resident PDFium document, and printing the path
   would print an older document than the one on screen.
2. `IPrintService` shows the in-app `PrintDialog`: printer list, copies, portrait/landscape,
   all pages or a typed range, colour, and a preview rendered from the snapshot through the
   same `PdfDocumentService` the reader uses. The dialog is platform-neutral; an
   `IPrintDialogHost` (implemented by each print service) supplies the printer list, each
   printer's defaults, and whether a native dialog exists. On Windows the host reads the
   selected printer's DEVMODE (`DocumentProperties`), and the service turns the selection
   back into a ticket by editing `dmCopies` / `dmOrientation` / `dmColor` and letting the
   driver merge the result (`DM_IN_BUFFER | DM_OUT_BUFFER`). "Use the system print dialog…" closes
   the dialog and shows `PrintDlgExW`, which is still the only place paper size, duplex and
   driver-specific options can be edited.
3. `PdfPrintService` opens the snapshot, places each page with `PrintLayout`, and draws it
   into the printer's device context through PDFium's EMF mode. PDFium calls take the shared
   gate one page at a time, so the reader keeps rendering while the job runs.
4. Cancelling aborts the spooled document; the snapshot is deleted in a `finally`.

Closing a driver prompt is a cancellation, not a failure: Microsoft Print to PDF asks for an
output file inside `StartDoc`, and cancelling that dialog makes `StartDoc` return 0 with
`ERROR_CANCELLED` (1223). `WindowsPrintJob.Failure` maps that to `OperationCanceledException`,
so the reader gets the quiet "Printing cancelled" status instead of an error dialog.

The print service is per window, because it owns the dialog and the dialog needs that
window's handle. A platform without an implementation gets `UnsupportedPrintService`, which
reports `IsSupported == false`; the command is disabled and the button hidden.

## Linux and macOS (CUPS)

`CupsPrintService` is the Linux and macOS `IPrintService` and the host for the same dialog.
There is no
page loop and no PDFium render: the snapshot already is a PDF, and CUPS's filter chain
(`pdftopdf`, then the queue's driver) does the rest. The pieces live in
`AirPdf.Core/Printing/Cups`: `CupsCommandLine` builds the arguments and reads the C-locale
output, `CupsPrintClient` lists destinations (`lpstat -e`), finds the default (`lpstat -d`),
submits (`lp`) and cancels (`cancel`), all through `IPrintProcessRunner`.

What the Ubuntu 22.04 / CUPS 2.4.1 spike measured decided the mapping:

- **page ranges work**: `-o page-ranges=2-3` was applied by `pdftopdf` before the driver, so
  the CUPS-PDF output had exactly the requested pages. Always sent.
- **copies do not**: `-n 3` and `-o copies=3` both produced 8 pages instead of 24 on
  CUPS-PDF. So `CupsPrintService` submits the snapshot once per copy, and a cancellation
  runs `cancel` on the jobs already queued.
- **orientation and colour are requests**: `orientation-requested=4` and
  `print-color-mode=monochrome` were carried in `argv` to the filters and ignored by
  CUPS-PDF (the pdftocairo path even warned that it cannot convert to grayscale). A real
  printer driver usually honours them, so the dialog still offers them, as best effort.
- `lp` exits 1 with the reason on stderr for an unknown queue or missing file; an unknown
  `-o` option is silently accepted. Errors become `PrintException` with `lp`'s message.
- the snapshot can be deleted as soon as `lp` returns: the job already sits in the spool.
- `LC_ALL=C` is set by the runner because a zh_CN locale translates `lp`/`lpstat` output.

The "system print dialog" link is hidden on Linux (the host reports no native dialog). The
toolbar button is shown only when `lp` and `lpstat` are on `PATH`; without `cups-client`
the app behaves as it did before printing existed.

**macOS is the same path.** Apple's macOS is CUPS underneath as well and still ships
`lp`, `lpstat` and `cancel` (CUPS 2.3.4, even after the web interface was removed); the
`.app` is not sandboxed, so starting `/usr/bin/lp` is allowed, and `/usr/bin` is on the
short `PATH` a Finder-launched app gets. The only difference in code is the platform gate:
`CupsPrintService.IsCupsPlatform` is `IsLinux || IsMacOS`, and the factory returns the CUPS
service on both. A macOS-only test (`MacOS_ShipsTheCupsCommandLineTools`) asserts the tools
exist on the macOS CI runner, which is the assumption the gate rests on.

Not done for macOS: the native print panel. PDFKit's
`PDFDocument.printOperation(for:scalingMode:autoRotate:)` would give the system sheet
(preview, presets, paper/duplex, Save as PDF) through Objective-C interop, and plugs into
`IPrintDialogHost.SupportsSystemPrintDialog`. The CUPS path above does not need it.

## Why a spike first

Printing a PDF looks like one feature and is three different problems:

1. **Getting the page onto paper.** A reader renders pages into bitmaps, and that path cannot
   print: an A4 page at 600 dpi is 4962 × 7014 pixels, about 139 MB, per page. Printing must
   ask PDFium for EMF through a printer device context instead, and that is a different
   PDFium entry point (`FPDF_RenderPage`, Windows-only) from the one the reader uses.
2. **Geometry.** Paper size, orientation, printable margins, page rotation and the `fit`
   policy all meet in one small piece of arithmetic that is easy to get subtly wrong.
3. **The platform.** Windows has a native dialog that carries DEVMODE; macOS and Linux have
   CUPS and no dialog a desktop app can borrow.

Only the first was genuinely uncertain, so the spike answered it and left the UI alone.

## What was measured

On the Windows build of this branch, using the `pdfium.dll` that `PDFtoImage` already ships:

| Check | Result |
| --- | --- |
| Exported symbols | `FPDF_RenderPage`, `FPDF_SetPrintMode`, `FPDF_RenderPageBitmapWithMatrix`, `FPDF_SaveAsCopy` |
| Print target | `Microsoft Print to PDF`, 600 × 600 dpi, A4 |
| One page | 0.5–1.0 s including the driver's conversion to PDF |
| Eight pages | 4.4 s, 483 KB, no image XObjects in the output |
| Geometry | 595.3 × 841.9 pt output page for a 595 × 842 pt source page |
| Fidelity | mean per-pixel difference 1.03/255 against the same page rendered at 1000 px |

The output has no text layer: PDFium's EMF path draws glyphs as outlines, so the spool file
contains vectors, not text. That is fine for paper (the printer still gets device-resolution
curves), but it matters for one thing: **do not build "export to PDF" on the print path**. A
saved copy goes through `FPDF_SaveAsCopy`, which keeps the text as text.

The test suite then reproduces the important parts of that table on every run, on any
machine with the PDF writer installed.

## How it is put together

| Piece | Where | Role |
| --- | --- | --- |
| `PrintPageRange` | `AirPdf.Core/Printing` | Parses `"1-3,7,9-"`, clamps to the document, dedupes, orders |
| `PrintLayout` | `AirPdf.Core/Printing` | Page points → device pixels: scaling, centring, quarter turns. Pure, no P/Invoke |
| `WindowsPrinterCatalog` | `AirPdf.Core/Printing` | Spooler queue enumeration and the default queue |
| `WindowsPrintTicket` | `AirPdf.Core/Printing` | The driver/queue/port/DEVMODE tuple GDI needs |
| `WindowsPrintJob` | `AirPdf.Core/Printing` | `CreateDC` + `StartDoc`/`StartPage`/`EndPage`/`EndDoc`; aborts on dispose |
| `WindowsPrintDialog` | `AirPdf.Core/Printing` | `PrintDlgExW` wrapper; returns a ticket and page ranges |
| `PdfPrintService` | `AirPdf.Core/Printing` | The job loop: open, place, draw, finish, cancel |
| `PdfiumDocument.RenderToDeviceContext` | `AirPdf.Core/Pdfium` | `FPDF_SetPrintMode(EMF)` + `FPDF_RenderPage`, Windows-only |
| `IPrintService` / `WindowsPrintService` | `AirPdf.App/Services` | Per-window seam: dialog owner, then the core job |
| `CupsCommandLine` / `CupsPrintClient` | `AirPdf.Core/Printing/Cups` | `lpstat`/`lp`/`cancel` arguments, C-locale output parsing, process runner |
| `CupsPrintService` | `AirPdf.App/Services` | Linux/macOS `IPrintService`: shared dialog, then one `lp` submission per copy |
| `PrintDialog` + `IPrintDialogHost` | `AirPdf.App/Views`, `Services` | Shared dialog; the host supplies printers, defaults and whether a native dialog exists |
| `MainWindowViewModel.PrintCommand` | `AirPdf.App/ViewModels` | Snapshot, progress, cancel, status and error reporting |

Three rules hold the design together:

- **One thread per job.** GDI requires `StartDoc` through `EndDoc` on the thread that opened
  the device context, so the service runs the whole loop inside one `Task.Run`.
- **One PDFium gate.** Every native call takes `PdfNativeGate.Shared`, which is the same gate
  the reader renders through, acquired per page. A 300 page job yields between pages instead
  of freezing the window, and cannot overlap a page render (PDFium crashes rather than
  failing when two threads touch it).
- **A job that is not completed is aborted.** `WindowsPrintJob.Dispose` calls `AbortDoc`, so a
  cancelled or failed print does not come out of the printer later.

The native dialog is used rather than an Avalonia one on purpose. Paper size, orientation,
duplex, copies, collation, trays and driver-specific features all live in the DEVMODE that
the dialog edits and returns; rebuilding that in XAML would be a large amount of work that
still gets the driver's own features wrong.

## Running the tests

The integration tests print to `Microsoft Print to PDF` and then inspect the file the driver
wrote, so they need no hardware:

```bash
dotnet test tests/AirPdf.Core.Tests -c Release --filter "Category=Printing"
```

| Behaviour | Why |
| --- | --- |
| Skips when the queue is missing | A developer machine without the PDF writer is not a regression |
| Fails on CI when the queue is missing | A Windows runner without it means the test silently stopped covering anything |
| `AIRPDF_PRINT_TEST_PRINTER` | Run against another queue; the assertions are paper- and locale-independent, but the test is written for a PDF writer |
| Never falls back to the default printer | `WindowsPrinterCatalog.TryResolve` does; the test does not, so it can never print on real paper by accident |

What the test covers: page range honoured, output page count, a real portrait sheet at a
plausible size, both pages the same size, ink on the page (not a blank sheet), the printed
page matching the requested source page rather than a neighbour, cancellation before the first
page leaving no file, and an unknown queue failing with `ERROR_INVALID_PRINTER_NAME`.

The view-model side is covered in `AirPdf.App.Tests/PrintCommandTests`: the command is
disabled without a document or without a print service, the snapshot exists when the service
is called and is gone afterwards, a cancelled dialog changes nothing, a failure reaches the
error dialog, and cancelling a running job says so. `EndToEndTests` presses `Ctrl+P` on a real
window and asserts the command ran for the active tab, which is what catches a shortcut that
never reaches the handler.

Geometry is unit tested separately (`PrintLayoutTests`) with fake printers, including the
quarter-turn case where a landscape page must end up on portrait paper without stretching.

## What still has to be checked by hand

The tests cannot press a button in a modal dialog, cross a process boundary into MSIX, or
publish with NativeAOT. Before the feature is announced:

1. **Dialog.** The in-app dialog has been driven on Windows 10: opened, preview rendered,
   Print clicked, and the driver's "Save Print Output As" cancelled — which now leaves no
   error. Still worth a pass on Windows 11 and with a device: change orientation and copies,
   type a page range, and check the output follows. "Use the system print dialog…" opens the native
   property sheet; on Windows 11 22H2+ that is the out-of-process "unified" dialog whose
   preview pane says it cannot be filled by a Win32 app — Windows behaviour, not a defect.
2. **Packaged build.** Install the MSIX produced by `packaging/msix/Build-Msix.ps1` and repeat
   step 1. The package is full-trust, so it needs no new capability, but the dialog needs a
   real owner handle and that is the part worth proving.
3. **NativeAOT.** `dotnet publish -c Release -r win-x64 -p:PublishAot=true` must stay free of
   IL warnings and under the 90 MB budget. With the command wired in it publishes at 63.6 MB
   with no IL warnings, and the print path is reachable from `MainWindowViewModel`, so the
   trimmer keeps it and the check covers it for real.
4. **Real hardware.** One page each on a PCL and a PostScript printer, a duplex job, and a
   document with a rotated page. `FPDF_SetPrintMode` also supports PostScript passthrough
   (`FPDF_PRINTMODE_POSTSCRIPT3_PASSTHROUGH`), which is worth trying if a PS driver renders
   text badly as EMF.

## What the dialog actually demands

The first build that reached a real user died in `PrintDlgEx` with
`E_INVALIDARG` (`0x80070057`) before any window appeared. A throwaway probe that calls
`PrintDlgExW` with the same block, auto-clicks the property sheet and reads the result back
found three things worth writing down:

- **`nStartPage` must be `START_PAGE_GENERAL` (`0xFFFFFFFF`).** It is not "the first page":
  it indexes the application-supplied property pages in `lphPropertyPages`, and the print
  dialog adds none. Left at 0 — the struct's default — PrintDlgEx rejects the whole call.
  `CreateDialog` is internal so `WindowsPrintDialogTests` can assert the field stays set.
- **`hDevNames` and `hDevMode` are HGLOBAL handles, not pointers.** They must go through
  `GlobalLock` before reading; the handle and the locked pointer differ (measured:
  `0x226EA7F00C8` vs `0x226E8CDF130`). Reading through the handle faults or reads garbage.
  The lock is released with `GlobalUnlock`; the blocks themselves are still freed with
  `GlobalFree` after the ticket has copied what it needs.
- **`hwndOwner` cannot be NULL.** With a zero owner PrintDlgEx answers `E_HANDLE`
  (`0x80070006`); with a valid window it gets as far as the validation above. A hidden
  top-level window created on the calling thread is enough.

The probe also clicked Print and checked what came back: `S_OK`, action `PD_RESULT_PRINT`,
a driver/device pair parsed from the locked DEVNAMES (`winspool`), a DEVMODE block of
`dmSize` 220 plus 1044 bytes of driver data, and an HDC reporting 4960 × 7015 px at 600 dpi.
That is the whole ticket path `BuildTicket` uses.

## Next milestones

- **M1 — Windows 1.0.** Done: print command in the toolbar and on `Ctrl+P`, snapshot written
  with `FPDF_SaveAsCopy` before printing, progress and cancel in the status bar, errors in the
  existing message dialog.
- **M2 — paper options.** Page range input, scale mode, auto-rotate toggle, remembered
  printer and a preview. The dialog already returns the ranges; the rest is app-side UI.
- **M3 — Linux.** Done: `CupsPrintService` shows the shared dialog and submits the snapshot
  with `lp`; page ranges are applied by CUPS, copies are submitted one job each and cancel
  goes through `cancel`. Orientation and colour are best-effort IPP attributes. The opt-in
  `CupsIntegrationTests` (`AIRPDF_CUPS_TEST_PRINTER`) is the real-queue check.
- **M4 — macOS.** Done as the same CUPS service: `IsCupsPlatform` is `IsLinux || IsMacOS` and
  the factory returns `CupsPrintService` on macOS too. The macOS CI runner asserts that
  `lp` and `lpstat` exist there. Not done: the native print panel (PDFKit
  `printOperation`, via Objective-C interop, behind `IPrintDialogHost.SupportsSystemPrintDialog`).
  Real-hardware QA on a Mac is still needed.
- **Optional polish.** Linux paper size and duplex, a portal-provided native dialog, the
  macOS native panel.

Deliberately out of scope for M1: N-up, booklet, posters, print preview. If a preview is
wanted later it can reuse the existing page renderer at paper aspect ratio.
