using AirPdf.Core.Models;
using AirPdf.Core.Services;
using SkiaSharp;
using Xunit;

namespace AirPdf.Core.Tests;

/// <summary>
/// Where a text annotation's words land on the page. The reader sized the box on screen, so the
/// words have to stay inside it, and a Latin note must not drag a whole CJK font into the file.
/// </summary>
[Collection(PdfiumCollection.Name)]
public sealed class TextAnnotationLayoutTests : IDisposable
{
    private const double PageWidth = 612;
    private const double PageHeight = 792;
    private const int RenderWidth = 900;

    private static readonly string BlankAsset =
        Path.Combine(AppContext.BaseDirectory, "Assets", "outline.pdf");

    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), $"airpdf-text-layout-{Guid.NewGuid():N}");

    public TextAnnotationLayoutTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch
        {
            // A leftover temp directory must not fail a test run.
        }
    }

    private string CopyBlankPage(string name)
    {
        var path = Path.Combine(_directory, name);
        File.Copy(BlankAsset, path);
        return path;
    }

    /// <summary>
    /// The editor wraps a long line to the width of its box, so the annotation has to wrap the
    /// same way. A line that is only broken at the editor's newlines runs off the box and out of
    /// the page.
    /// </summary>
    [Fact]
    public async Task AddFreeText_LongText_WrapsInsideTheBoxItWasGiven()
    {
        var path = CopyBlankPage("wrap.pdf");
        using var service = new PdfDocumentService();
        await service.OpenAsync(path);
        using var before = await service.RenderPageAsync(path, 1, RenderWidth);

        // A 150pt box. The same words on one line would be several times wider than that.
        var box = new PdfQuad(200, 440, 350, 300);
        await service.AddFreeTextAsync(
            path,
            1,
            box,
            "Wrapping keeps every word inside the annotation box instead of one long line that runs off it",
            14);

        using var after = await service.RenderPageAsync(path, 1, RenderWidth);

        // An unwrapped line keeps going past the right edge of the box.
        var overflow = CountNewInk(
            before,
            after,
            left: box.Right + 6,
            right: PageWidth,
            bottom: box.Bottom,
            top: box.Top);
        Assert.True(overflow < 10, $"the text painted {overflow} samples past the box's right edge");

        // Wrapped to fit, the words fill several lines inside the box.
        var lines = CountInkLines(before, after, box);
        Assert.True(lines >= 3, $"the text is drawn in {lines} line(s) inside its box");
    }

    /// <summary>
    /// The embedded font only needs to be carried when the words need it. A Latin note must not
    /// add the whole CJK font to the document; SimHei alone is about 9 MB.
    /// </summary>
    [CjkFontFact]
    public async Task AddFreeText_ALatinNote_DoesNotEmbedTheCjkFontInTheFile()
    {
        var path = CopyBlankPage("latin-note.pdf");
        var original = new FileInfo(path).Length;

        using var service = new PdfDocumentService();
        await service.OpenAsync(path);
        await service.AddFreeTextAsync(path, 1, new PdfQuad(72, 700, 300, 680), "A short Latin note", 12);

        var copy = Path.Combine(_directory, "latin-note-copy.pdf");
        await service.SaveCopyAsync(path, copy);

        var growth = new FileInfo(copy).Length - original;
        Assert.True(growth < 1_000_000, $"a one-line Latin note grew the file by {growth:N0} bytes");
    }

    /// <summary>Dark samples the annotation added: present after the edit and absent before it.</summary>
    private static int CountNewInk(
        SKBitmap before,
        SKBitmap after,
        double left,
        double right,
        double bottom,
        double top)
    {
        var count = 0;
        for (var y = PixelY(after, top); y <= PixelY(after, bottom); y++)
        {
            for (var x = PixelX(after, left); x <= PixelX(after, right); x++)
            {
                if (IsNewInk(before, after, x, y))
                {
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>Counts the separate rows of new ink inside a box, from its top edge down.</summary>
    private static int CountInkLines(SKBitmap before, SKBitmap after, PdfQuad box)
    {
        var lines = 0;
        var inLine = false;
        for (var y = PixelY(after, box.Top); y <= PixelY(after, box.Bottom); y++)
        {
            var rowHasInk = false;
            for (var x = PixelX(after, box.Left); x <= PixelX(after, box.Right) && !rowHasInk; x++)
            {
                rowHasInk = IsNewInk(before, after, x, y);
            }

            if (rowHasInk && !inLine)
            {
                lines++;
            }

            inLine = rowHasInk;
        }

        return lines;
    }

    private static int PixelX(SKBitmap bitmap, double pdfX) =>
        (int)Math.Floor(pdfX * (bitmap.Width / PageWidth));

    private static int PixelY(SKBitmap bitmap, double pdfY) =>
        (int)Math.Floor((PageHeight - pdfY) * (bitmap.Width / PageWidth));

    private static bool IsInk(SKBitmap bitmap, int x, int y) =>
        x >= 0 && y >= 0 && x < bitmap.Width && y < bitmap.Height &&
        bitmap.GetPixel(x, y).Red < 160 && bitmap.GetPixel(x, y).Green < 160;

    private static bool IsNewInk(SKBitmap before, SKBitmap after, int x, int y) =>
        IsInk(after, x, y) && !IsInk(before, x, y);
}
