using AirPdf.Core.Models;
using AirPdf.Core.Services;
using AirPdf.Core.Services.Ocr;
using Xunit;

namespace AirPdf.Core.Tests;

/// <summary>
/// The OCR builder has to produce exactly the shape the PDFium text layer produces, or
/// search, selection and copy would behave differently on scanned pages. These tests pin
/// the word splitting, the character boxes and the normalisation down.
/// </summary>
public sealed class OcrTextPageBuilderTests
{
    private const int PixelWidth = 100;
    private const int PixelHeight = 100;

    [Fact]
    public void CharacterBoxes_AreNormalisedAndSplitIntoWordsAtSpaces()
    {
        var line = new OcrLine(
            "hello world",
            Rect(0, 10, 100, 20),
            DetectionScore: 0.99f,
            RecognitionScore: 0.98f,
            Characters:
            [
                Char("h", 0), Char("e", 10), Char("l", 20), Char("l", 30), Char("o", 40),
                Char("w", 60), Char("o", 70), Char("r", 80), Char("l", 90), Char("d", 100)
            ]);

        var page = OcrTextPageBuilder.Build(1, new OcrPage([line]), PixelWidth, PixelHeight);

        Assert.Equal(2, page.Words.Count);
        Assert.Equal("hello", page.Words[0].Text);
        Assert.Equal("world", page.Words[1].Text);
        Assert.Equal(5, page.Words[0].CharCount);
        Assert.Equal(5, page.Words[1].CharCount);
        Assert.Equal(["h", "e", "l", "l", "o"], page.Words[0].Chars.Select(character => character.Text));
        Assert.Equal(0.1, page.Words[0].Bounds.Y, 6);
        Assert.Equal(0.1, page.Words[0].Bounds.Height, 6);
        Assert.Equal(0, page.Words[0].Bounds.X, 6);
        Assert.Equal(0.5, page.Words[0].Bounds.Width, 6);
        Assert.Equal(0.6, page.Words[1].Bounds.X, 6);
    }

    [Fact]
    public void CjkCharacters_BecomeOneWordEach()
    {
        var line = new OcrLine(
            "中文",
            Rect(10, 10, 30, 20),
            DetectionScore: 0.99f,
            RecognitionScore: 0.99f,
            Characters: [Char("中", 10), Char("文", 20)]);

        var page = OcrTextPageBuilder.Build(3, new OcrPage([line]), PixelWidth, PixelHeight);

        Assert.Equal(2, page.Words.Count);
        Assert.Equal("中", page.Words[0].Text);
        Assert.Equal("文", page.Words[1].Text);
        Assert.Equal(0.1, page.Words[0].Bounds.X, 6);
        Assert.Equal(0.2, page.Words[1].Bounds.X, 6);
        Assert.All(page.Words, word => Assert.Single(word.Chars));
        Assert.Equal(3, page.PageNumber);
    }

    [Fact]
    public void LineWithoutCharacterBoxes_FallsBackToEvenlyDistributedBoxes()
    {
        var line = new OcrLine(
            "abc",
            Rect(0, 0, 30, 10),
            DetectionScore: 0.9f,
            RecognitionScore: 0.9f,
            Characters: []);

        var page = OcrTextPageBuilder.Build(1, new OcrPage([line]), PixelWidth, PixelHeight);

        var word = Assert.Single(page.Words);
        Assert.Equal("abc", word.Text);
        Assert.Equal(3, word.CharCount);
        Assert.Equal(0.1, word.Chars[0].Bounds.Width, 6);
        Assert.Equal(0.1, word.Chars[1].Bounds.X, 6);
        Assert.Equal(0.2, word.Chars[2].Bounds.X, 6);
    }

    [Fact]
    public void LowConfidenceAndEmptyLines_AreDropped()
    {
        var page = OcrTextPageBuilder.Build(
            1,
            new OcrPage(
            [
                new OcrLine("noise", Rect(0, 0, 50, 10), 0.9f, OcrTextPageBuilder.MinLineScore - 0.01f,
                    [Char("noise", 0)]),
                new OcrLine("   ", Rect(0, 20, 50, 30), 0.9f, 0.9f, [])
            ]),
            PixelWidth,
            PixelHeight);

        Assert.Empty(page.Words);
    }

    [Fact]
    public void NoLines_ProduceAnEmptyPage()
    {
        var page = OcrTextPageBuilder.Build(2, new OcrPage([]), PixelWidth, PixelHeight);

        Assert.Equal(2, page.PageNumber);
        Assert.Empty(page.Words);
        Assert.False(page.HasText);
    }

    [Fact]
    public void EdgeCharacterBoxes_ExtendToTheDetectedLineBox()
    {
        // CTC boxes at the line edges are often narrower than the line detector box; a
        // whole-line selection painted from them stopped short of the first/last glyph.
        var line = new OcrLine(
            "ab",
            Rect(0, 10, 100, 20),
            DetectionScore: 0.99f,
            RecognitionScore: 0.99f,
            Characters: [Char("a", 10), Char("b", 20)]);

        var page = OcrTextPageBuilder.Build(1, new OcrPage([line]), PixelWidth, PixelHeight);

        var word = Assert.Single(page.Words);
        Assert.Equal(0, word.Chars[0].Bounds.X, 6);
        Assert.Equal(1.0, word.Chars[1].Bounds.X + word.Chars[1].Bounds.Width, 6);
        Assert.Equal(1.0, word.Bounds.Width, 6);
    }

    private static OcrCharacter Char(string text, float left) =>
        new(text, Rect(left, 10, left + 10, 20), 0.99f);

    private static OcrBox Rect(float left, float top, float right, float bottom) =>
        new(left, top, right, top, right, bottom, left, bottom);
}

/// <summary>
/// The managed override must be indistinguishable from a PDFium text layer to every
/// consumer, and a search must be able to find text that only exists in the override.
/// </summary>
[Collection(PdfiumCollection.Name)]
public sealed class OcrIntegrationTests
{
    private static readonly string SamplePath =
        Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");

    [Fact]
    public async Task OcrTextLayer_OverridesTheNativeTextLayerForPageReads()
    {
        using var documents = new PdfDocumentService();
        await documents.OpenAsync(SamplePath);

        var nativePage = await documents.GetTextPageAsync(1);
        Assert.NotEmpty(nativePage.Words);

        var ocrPage = BuildOcrPage(1, "zebraocr");
        documents.SetOcrTextPage(ocrPage);

        var returned = await documents.GetTextPageAsync(1);
        Assert.Same(ocrPage, returned);

        // The native-query fast path must not bypass the override: search matches the
        // managed words itself.
        var returnedWithQuery = await documents.GetTextPageAsync(1, "zebraocr");
        Assert.Same(ocrPage, returnedWithQuery);

        Assert.True(documents.HasOcrTextPage(1));
    }

    [Fact]
    public async Task Search_FindsTextThatOnlyExistsInAnOcrOverride()
    {
        using var documents = new PdfDocumentService();
        await documents.OpenAsync(SamplePath);

        documents.SetOcrTextPage(BuildOcrPage(3, "zebraocr"));

        var search = new PdfSearchService(documents);
        var hits = await search.SearchAsync(SamplePath, "zebraocr");

        var hit = Assert.Single(hits);
        Assert.Equal(3, hit.PageNumber);
        Assert.Contains("zebraocr", hit.Snippet);
        Assert.NotEmpty(hit.Rects);
    }

    [Fact]
    public async Task ClearingTheOverride_RestoresTheNativeTextLayer()
    {
        using var documents = new PdfDocumentService();
        await documents.OpenAsync(SamplePath);

        documents.SetOcrTextPage(BuildOcrPage(1, "zebraocr"));
        Assert.True(documents.HasOcrTextPage(1));

        documents.ClearOcrTextPages();
        Assert.False(documents.HasOcrTextPage(1));

        var page = await documents.GetTextPageAsync(1);
        Assert.NotEmpty(page.Words);
        Assert.DoesNotContain(page.Words, word => word.Text.Contains("zebraocr", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RecognizePage_UsesTheRenderedPageAndTheEngineResult()
    {
        using var documents = new PdfDocumentService();
        await documents.OpenAsync(SamplePath);

        var engine = new FakeOcrEngine();
        using var ocr = new OcrTextService(engine);

        var page = await ocr.RecognizePageAsync(documents, SamplePath, null, 2);

        Assert.Equal(2, page.PageNumber);
        Assert.Equal(2, page.Words.Count);
        Assert.Equal("scanned", page.Words[0].Text);
        Assert.Equal("text", page.Words[1].Text);
        Assert.Equal(OcrTextService.RenderWidth, engine.Width);
        Assert.True(engine.Height > 0);
        Assert.Equal(OcrTextService.RenderWidth * 4, engine.Stride);
    }

    [Fact]
    public async Task RecognizePage_WithARealEngine_ProducesSearchableWords()
    {
        // End-to-end proof that the embedded PP-OCRv6 models load and inference works in
        // the test process; the sample page is digital text, so the exact wording can vary.
        using var documents = new PdfDocumentService();
        await documents.OpenAsync(SamplePath);

        using var ocr = new OcrTextService();
        var page = await ocr.RecognizePageAsync(documents, SamplePath, null, 1);

        Assert.NotEmpty(page.Words);
        Assert.Contains(page.Words, word => word.Text.Contains("PDF", StringComparison.OrdinalIgnoreCase));
        Assert.All(page.Words, word =>
        {
            Assert.InRange(word.Bounds.X, 0, 1);
            Assert.InRange(word.Bounds.Y, 0, 1);
            Assert.True(word.Bounds.Width > 0);
            Assert.True(word.Bounds.Height > 0);
        });
    }

    [Fact]
    public void OcrTextService_QualityCanBeSelected()
    {
        using var engine = new FakeOcrEngine();
        using var service = new OcrTextService(engine);

        Assert.Equal(OcrQuality.Fast, service.Quality);

        service.Quality = OcrQuality.Accurate;

        Assert.Equal(OcrQuality.Accurate, service.Quality);
    }

    private static PdfTextPage BuildOcrPage(int pageNumber, string text)
    {
        var line = new OcrLine(
            text,
            new OcrBox(10, 10, 110, 10, 110, 30, 10, 30),
            0.99f,
            0.99f,
            []);
        return OcrTextPageBuilder.Build(pageNumber, new OcrPage([line]), 200, 200);
    }

    private sealed class FakeOcrEngine : IOcrEngine
    {
        public bool IsAvailable => true;

        public int Width { get; private set; }

        public int Height { get; private set; }

        public int Stride { get; private set; }

        public OcrPage Recognize(ReadOnlySpan<byte> pixels, int width, int height, int stride)
        {
            Assert.False(pixels.IsEmpty);
            Width = width;
            Height = height;
            Stride = stride;

            return new OcrPage(
            [
                new OcrLine(
                    "scanned text",
                    new OcrBox(0, 0, 100, 0, 100, 20, 0, 20),
                    0.99f,
                    0.99f,
                    [
                        new OcrCharacter("s", new OcrBox(0, 0, 10, 0, 10, 20, 0, 20), 0.99f),
                        new OcrCharacter("c", new OcrBox(10, 0, 20, 0, 20, 20, 10, 20), 0.99f),
                        new OcrCharacter("a", new OcrBox(20, 0, 30, 0, 30, 20, 20, 20), 0.99f),
                        new OcrCharacter("n", new OcrBox(30, 0, 40, 0, 40, 20, 30, 20), 0.99f),
                        new OcrCharacter("n", new OcrBox(40, 0, 50, 0, 50, 20, 40, 20), 0.99f),
                        new OcrCharacter("e", new OcrBox(50, 0, 60, 0, 60, 20, 50, 20), 0.99f),
                        new OcrCharacter("d", new OcrBox(60, 0, 70, 0, 70, 20, 60, 20), 0.99f),
                        new OcrCharacter("t", new OcrBox(80, 0, 90, 0, 90, 20, 80, 20), 0.99f),
                        new OcrCharacter("e", new OcrBox(90, 0, 100, 0, 100, 20, 90, 20), 0.99f),
                        new OcrCharacter("x", new OcrBox(100, 0, 110, 0, 110, 20, 100, 20), 0.99f),
                        new OcrCharacter("t", new OcrBox(110, 0, 120, 0, 120, 20, 110, 20), 0.99f)
                    ])
            ]);
        }

        public void Dispose()
        {
        }
    }
}
