using AirPdf.Core.Models;
using AirPdf.Core.Services;
using SkiaSharp;
using Xunit;

namespace AirPdf.Core.Tests;

/// <summary>
/// Rewriting a text annotation: the new words have to reach the page wherever the new box is, and
/// the words of the old box have to go. PDFium clips an appearance to the rectangle it was built
/// with, which is what a rewrite has to work around.
/// </summary>
[Collection(PdfiumCollection.Name)]
public sealed class TextAnnotationEditTests : IDisposable
{
    private const double PageWidth = 612;
    private const double PageHeight = 792;
    private const int RenderWidth = 900;

    private static readonly string BlankAsset =
        Path.Combine(AppContext.BaseDirectory, "Assets", "outline.pdf");

    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), $"airpdf-text-edit-{Guid.NewGuid():N}");

    public TextAnnotationEditTests() => Directory.CreateDirectory(_directory);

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
    /// Moving a note: the words are drawn at the new box, and nothing is left at the old one.
    /// </summary>
    [Fact]
    public async Task UpdateFreeText_MovingTheBox_DrawsAtTheNewBoxAndClearsTheOldOne()
    {
        var path = CopyBlankPage("move.pdf");
        using var service = new PdfDocumentService();
        await service.OpenAsync(path);

        var oldBox = new PdfQuad(150, 500, 500, 440);
        var newBox = new PdfQuad(150, 300, 500, 240);

        using var baseline = await service.RenderPageAsync(path, 1, RenderWidth);
        var oldBase = CountInk(baseline, oldBox);
        var newBase = CountInk(baseline, newBox);

        await service.AddFreeTextAsync(path, 1, oldBox, "Moved text", 24);
        var existing = Assert.Single(await service.GetFreeTextsAsync(path, 1));

        var written = await service.UpdateFreeTextAsync(path, existing, existing with { Bounds = newBox });
        Assert.NotNull(written);
        Assert.Equal(1, (await service.GetFreeTextsAsync(path, 1)).Count);

        using var after = await service.RenderPageAsync(path, 1, RenderWidth);
        var oldInk = CountInk(after, oldBox) - oldBase;
        var newInk = CountInk(after, newBox) - newBase;

        Assert.True(newInk > 200, $"the new box rendered {newInk} samples");
        Assert.True(oldInk < 10, $"the old box still renders {oldInk} samples");
    }

    /// <summary>
    /// Replacing a long note with a short one leaves only the short one: the old words are not kept
    /// underneath the new drawing.
    /// </summary>
    [Fact]
    public async Task UpdateFreeText_ReplacingTheWords_RemovesTheOldOnes()
    {
        var path = CopyBlankPage("shorten.pdf");
        using var service = new PdfDocumentService();
        await service.OpenAsync(path);

        var box = new PdfQuad(150, 500, 500, 440);
        using var baseline = await service.RenderPageAsync(path, 1, RenderWidth);
        var boxBase = CountInk(baseline, box);

        await service.AddFreeTextAsync(path, 1, box, "AAAAAAAA", 24);
        using var added = await service.RenderPageAsync(path, 1, RenderWidth);
        var longInk = CountInk(added, box) - boxBase;

        var existing = Assert.Single(await service.GetFreeTextsAsync(path, 1));
        var written = await service.UpdateFreeTextAsync(path, existing, existing with { Text = "I" });
        Assert.NotNull(written);

        using var after = await service.RenderPageAsync(path, 1, RenderWidth);
        var shortInk = CountInk(after, box) - boxBase;

        var reread = Assert.Single(await service.GetFreeTextsAsync(path, 1));
        Assert.Equal("I", reread.Text);
        Assert.True(longInk > 200, $"the long note rendered {longInk} samples");
        Assert.True(
            shortInk * 3 < longInk,
            $"the short note rendered {shortInk} samples against {longInk} for the long one");
    }

    /// <summary>
    /// A note that is being edited is kept off the page's drawing, so the editor is the only place
    /// its words show. Showing it again puts them back.
    /// </summary>
    [Fact]
    public async Task HiddenFreeText_LeavesThePageUntilItIsShownAgain()
    {
        var path = CopyBlankPage("hidden.pdf");
        using var service = new PdfDocumentService();
        await service.OpenAsync(path);

        var box = new PdfQuad(150, 500, 500, 440);
        using var baseline = await service.RenderPageAsync(path, 1, RenderWidth);
        var boxBase = CountInk(baseline, box);

        await service.AddFreeTextAsync(path, 1, box, "Edited here", 24);
        using var shown = await service.RenderPageAsync(path, 1, RenderWidth);
        var shownInk = CountInk(shown, box) - boxBase;

        var target = Assert.Single(await service.GetFreeTextsAsync(path, 1));
        Assert.True(await service.SetFreeTextHiddenAsync(path, target, true));

        using var hidden = await service.RenderPageAsync(path, 1, RenderWidth);
        var hiddenInk = CountInk(hidden, box) - boxBase;

        // Hiding is a screen state: the annotation is still in the document.
        Assert.Single(await service.GetFreeTextsAsync(path, 1));

        Assert.True(await service.SetFreeTextHiddenAsync(path, target, false));
        using var again = await service.RenderPageAsync(path, 1, RenderWidth);
        var againInk = CountInk(again, box) - boxBase;

        Assert.True(shownInk > 200, $"the note rendered {shownInk} samples");
        Assert.True(hiddenInk < 10, $"the hidden note still rendered {hiddenInk} samples");
        Assert.True(againInk > 200, $"the note rendered {againInk} samples once shown again");
    }

    private static int CountInk(SKBitmap bitmap, PdfQuad box)
    {
        var scale = bitmap.Width / PageWidth;
        var x0 = (int)Math.Floor(box.Left * scale);
        var x1 = (int)Math.Ceiling(box.Right * scale);
        var y0 = (int)Math.Floor((PageHeight - box.Top) * scale);
        var y1 = (int)Math.Ceiling((PageHeight - box.Bottom) * scale);

        var count = 0;
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                if (x >= 0 && y >= 0 && x < bitmap.Width && y < bitmap.Height &&
                    bitmap.GetPixel(x, y).Red < 160 && bitmap.GetPixel(x, y).Green < 160)
                {
                    count++;
                }
            }
        }

        return count;
    }
}
