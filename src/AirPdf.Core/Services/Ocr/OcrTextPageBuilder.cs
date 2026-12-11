using System.Text;
using AirPdf.Core.Models;
using AirPdf.Core.Pdfium;

namespace AirPdf.Core.Services.Ocr;

/// <summary>
/// Builds the reader's normalised text layer from an OCR raster result: each OCR line is
/// split into words (one word per CJK character, matching the PDFium text layer), and every
/// word keeps character boxes so selection stays character-precise.
/// </summary>
/// <remarks>
/// OCR boxes are in the pixels of the raster that was scanned, so dividing by the raster
/// size gives exactly the 0..1 top-left space <see cref="PdfTextWord.Bounds"/> uses. Page
/// rotation needs no special handling: the raster is rendered after rotation was applied,
/// so the OCR boxes already match what the reader displays.
/// </remarks>
public static class OcrTextPageBuilder
{
    /// <summary>Lines below this recognition score are treated as noise and dropped.</summary>
    public const float MinLineScore = 0.30f;

    public static PdfTextPage Build(int pageNumber, OcrPage page, int pixelWidth, int pixelHeight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelHeight);
        ArgumentNullException.ThrowIfNull(page);

        var words = new List<PdfTextWord>();
        foreach (var line in page.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Text) || line.RecognitionScore < MinLineScore)
            {
                continue;
            }

            var characters = BuildCharacters(line);
            AddWords(words, line.Text, characters, pixelWidth, pixelHeight);
        }

        return new PdfTextPage
        {
            PageNumber = pageNumber,
            Words = words
        };
    }

    /// <summary>
    /// One entry per UTF-16 unit of <see cref="OcrLine.Text"/>. Whitespace entries carry no
    /// box; they only tell <see cref="AddWords"/> where a word ends.
    /// </summary>
    private static CharEntry[] BuildCharacters(OcrLine line)
    {
        var entries = new CharEntry[line.Text.Length];
        var characterBoxes = line.Characters;

        // The engine reports boxes for emitted tokens; the spaces in the recognised text are
        // inserted by the CTC decoder and have no token. When the non-space text and the box
        // sequence line up one-for-one, use the exact boxes; otherwise distribute the line
        // evenly so selection still works on unusual dictionaries/ligatures.
        var useExactBoxes = characterBoxes.Count > 0 && HasOneBoxPerNonSpaceCharacter(line.Text, characterBoxes);
        var boxIndex = 0;

        for (var index = 0; index < line.Text.Length; index++)
        {
            var value = line.Text[index];
            if (char.IsWhiteSpace(value))
            {
                entries[index] = new CharEntry(value, null);
                continue;
            }

            OcrBox? box = null;
            if (useExactBoxes)
            {
                box = characterBoxes[boxIndex].Box;
                boxIndex++;
            }

            entries[index] = new CharEntry(value, box);
        }

        if (!useExactBoxes)
        {
            entries = DistributeEvenly(line);
        }
        else
        {
            // CTC alignment tends to leave the first and last glyph boxes inset from the
            // detector's line box. The selection overlay paints those boxes literally, so a
            // whole-line selection stopped a few pixels short of the first and last glyphs.
            // Stretch only the two edge boxes to the detection box; inner glyph alignment is
            // unchanged and the recognised text is untouched.
            entries = AlignEdgeBoxes(line, entries);
        }

        return entries;
    }

    private static CharEntry[] AlignEdgeBoxes(OcrLine line, CharEntry[] entries)
    {
        if (line.Box.Width <= 0)
        {
            return entries;
        }

        var firstIndex = Array.FindIndex(entries, entry => entry.Box is not null);
        var lastIndex = Array.FindLastIndex(entries, entry => entry.Box is not null);
        if (firstIndex < 0 || lastIndex < 0)
        {
            return entries;
        }

        if (firstIndex == lastIndex)
        {
            var only = entries[firstIndex].Box!.Value;
            entries[firstIndex] = new CharEntry(
                entries[firstIndex].Value,
                StretchHorizontal(
                    only,
                    MathF.Min(only.Left, line.Box.Left),
                    MathF.Max(only.Right, line.Box.Right)));
            return entries;
        }

        var first = entries[firstIndex].Box!.Value;
        entries[firstIndex] = new CharEntry(
            entries[firstIndex].Value,
            StretchHorizontal(first, MathF.Min(first.Left, line.Box.Left), first.Right));

        var last = entries[lastIndex].Box!.Value;
        entries[lastIndex] = new CharEntry(
            entries[lastIndex].Value,
            StretchHorizontal(last, last.Left, MathF.Max(last.Right, line.Box.Right)));
        return entries;
    }

    private static OcrBox StretchHorizontal(OcrBox box, float left, float right) =>
        new(left, box.Top, right, box.Top, right, box.Bottom, left, box.Bottom);

    private static bool HasOneBoxPerNonSpaceCharacter(string text, IReadOnlyList<OcrCharacter> characters)
    {
        var nonSpaceCharacters = 0;
        foreach (var value in text)
        {
            if (!char.IsWhiteSpace(value))
            {
                nonSpaceCharacters++;
            }
        }

        if (nonSpaceCharacters != characters.Count)
        {
            return false;
        }

        foreach (var character in characters)
        {
            if (character.Text.Length != 1 || char.IsWhiteSpace(character.Text[0]))
            {
                return false;
            }
        }

        return true;
    }

    private static CharEntry[] DistributeEvenly(OcrLine line)
    {
        var entries = new CharEntry[line.Text.Length];
        var count = 0;
        foreach (var value in line.Text)
        {
            if (!char.IsWhiteSpace(value))
            {
                count++;
            }
        }

        if (count == 0)
        {
            return entries;
        }

        var left = line.Box.Left;
        var width = MathF.Max(1, line.Box.Width);
        var top = line.Box.Top;
        var height = MathF.Max(1, line.Box.Height);
        var step = width / count;
        var slot = 0;

        for (var index = 0; index < line.Text.Length; index++)
        {
            var value = line.Text[index];
            if (char.IsWhiteSpace(value))
            {
                entries[index] = new CharEntry(value, null);
                continue;
            }

            entries[index] = new CharEntry(
                value,
                new OcrBox(
                    left + (slot * step),
                    top,
                    left + ((slot + 1) * step),
                    top,
                    left + ((slot + 1) * step),
                    top + height,
                    left + (slot * step),
                    top + height));
            slot++;
        }

        return entries;
    }

    private static void AddWords(
        List<PdfTextWord> words,
        string text,
        CharEntry[] characters,
        int pixelWidth,
        int pixelHeight)
    {
        var wordText = new StringBuilder();
        var wordCharacters = new List<PdfTextCharBox>();

        void Flush()
        {
            if (wordText.Length == 0)
            {
                return;
            }

            var bounds = Union(wordCharacters);
            if (bounds.Width > 0.0001 && bounds.Height > 0.0001)
            {
                words.Add(new PdfTextWord
                {
                    Index = words.Count,
                    Text = wordText.ToString(),
                    Bounds = bounds,
                    Chars = wordCharacters.ToArray()
                });
            }

            wordText.Clear();
            wordCharacters.Clear();
        }

        for (var index = 0; index < text.Length; index++)
        {
            var entry = characters[index];
            if (entry.Box is not { } box)
            {
                Flush();
                continue;
            }

            var value = entry.Value;
            var charBox = new PdfTextCharBox(
                value.ToString(),
                Normalize(box, pixelWidth, pixelHeight));

            // CJK has no word spaces: one word per character keeps search and selection
            // behaviour identical to the PDFium text layer.
            if (PdfTextChar.IsCjkChar(value))
            {
                Flush();
                var single = new List<PdfTextCharBox> { charBox };
                var bounds = Union(single);
                if (bounds.Width > 0.0001 && bounds.Height > 0.0001)
                {
                    words.Add(new PdfTextWord
                    {
                        Index = words.Count,
                        Text = value.ToString(),
                        Bounds = bounds,
                        Chars = single.ToArray()
                    });
                }

                continue;
            }

            wordText.Append(value);
            wordCharacters.Add(charBox);
        }

        Flush();
    }

    private static PdfSearchRect Normalize(OcrBox box, int pixelWidth, int pixelHeight)
    {
        var left = Math.Clamp(box.Left / pixelWidth, 0, 1);
        var top = Math.Clamp(box.Top / pixelHeight, 0, 1);
        var right = Math.Clamp(box.Right / pixelWidth, 0, 1);
        var bottom = Math.Clamp(box.Bottom / pixelHeight, 0, 1);
        return new PdfSearchRect(
            left,
            top,
            Math.Max(0, right - left),
            Math.Max(0, bottom - top));
    }

    private static PdfSearchRect Union(IReadOnlyList<PdfTextCharBox> characters)
    {
        if (characters.Count == 0)
        {
            return default;
        }

        // The character boxes are already normalized; re-unioning them keeps the word box
        // equal to the union of the same boxes selection uses.
        var left = characters.Min(character => character.Bounds.X);
        var top = characters.Min(character => character.Bounds.Y);
        var right = characters.Max(character => character.Bounds.X + character.Bounds.Width);
        var bottom = characters.Max(character => character.Bounds.Y + character.Bounds.Height);
        return new PdfSearchRect(
            Math.Clamp(left, 0, 1),
            Math.Clamp(top, 0, 1),
            Math.Clamp(right - left, 0, 1),
            Math.Clamp(bottom - top, 0, 1));
    }

    private readonly record struct CharEntry(char Value, OcrBox? Box);
}
