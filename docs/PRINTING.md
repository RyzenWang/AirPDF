# Printing

Status: **spike only (M0)**. The Windows render-to-printer path, the page geometry and the
spooler integration exist and are tested; there is no Print command in the UI yet, so the
reader still behaves exactly as documented in `README.md`. This file records what was proved,
how to run it, and what the next milestones are.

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
plausible size, both pages the same size, ink on the page (not a blank sheet), cancellation
before the first page leaving no file, and an unknown queue failing with
`ERROR_INVALID_PRINTER_NAME`.

Geometry is unit tested separately (`PrintLayoutTests`) with fake printers, including the
quarter-turn case where a landscape page must end up on portrait paper without stretching.

## What still has to be checked by hand

The tests cannot press a button in a modal dialog, cross a process boundary into MSIX, or
publish with NativeAOT. Before the feature is announced:

1. **Dialog.** Run the app, open a document, and confirm `WindowsPrintDialog.Show` returns a
   ticket: pick a printer, change orientation and copies, cancel once, print to
   `Microsoft Print to PDF` once. On Windows 11 22H2+ the dialog is the out-of-process
   "unified" one; its preview pane says it cannot be filled by a Win32 app. That is Windows
   behaviour, not a defect here.

   The dialog is the one part with no automated coverage. `PD_RETURNDEFAULT` is documented as
   a way to query the default printer without UI, but on the development machine it returns
   `ERROR_INVALID_HANDLE` (`0x80070006`) from both an STA and an MTA thread with the correct
   136-byte `PRINTDLGEX`, so the wrapper has never actually been driven. Expect the first
   manual run to need a fix in `BuildTicket` or in the flag set.
2. **Packaged build.** Install the MSIX produced by `packaging/msix/Build-Msix.ps1` and repeat
   step 1. The package is full-trust, so it needs no new capability, but the dialog needs a
   real owner handle and that is the part worth proving.
3. **NativeAOT.** `dotnet publish -c Release -r win-x64 -p:PublishAot=true` must stay free of
   IL warnings and under the 90 MB budget. It does today (63.5 MB, no IL warnings), but the
   trimmer removes the printing code until the UI calls it, so the check only becomes
   meaningful for this feature once M1 wires up the command. Nothing in the path uses
   reflection, so the risk is small; it is listed because it is cheap to repeat.
4. **Real hardware.** One page each on a PCL and a PostScript printer, a duplex job, and a
   document with a rotated page. `FPDF_SetPrintMode` also supports PostScript passthrough
   (`FPDF_PRINTMODE_POSTSCRIPT3_PASSTHROUGH`), which is worth trying if a PS driver renders
   text badly as EMF.

## Next milestones

- **M1 — Windows 1.0.** Print command in the toolbar and on `Ctrl+P`, snapshot the document
  with `FPDF_SaveAsCopy` before printing (so unsaved annotations print and the reader keeps
  its own handle), progress and cancel in the status bar, errors in the existing message
  dialog.
- **M2 — paper options.** Page range input, scale mode, auto-rotate toggle, remembered
  printer. The dialog already returns all of this; this milestone is the app-side UI.
- **M3 — macOS and Linux.** A temporary PDF snapshot handed to CUPS (`lp -d …`), printer list
  from `lpstat`, and a small Avalonia dialog because those platforms have no dialog a desktop
  app can borrow. Linux is the one platform where nothing is built in.

Deliberately out of scope for M1: N-up, booklet, posters, print preview. If a preview is
wanted later it can reuse the existing page renderer at paper aspect ratio.
