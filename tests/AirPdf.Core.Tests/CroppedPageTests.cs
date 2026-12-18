using System.Runtime.InteropServices;
using AirPdf.Core.Models;
using AirPdf.Core.Services;
using SkiaSharp;
using Xunit;

namespace AirPdf.Core.Tests;

/// <summary>
/// A crop box with a non-zero origin trims the visible page without changing the page-space
/// coordinates PDFium reports for text, links, and annotations. These tests cover both sides
/// of that mapping against actual rendered pixels.
/// </summary>
[Collection(PdfiumCollection.Name)]
public sealed class CroppedPageTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task PageGeometry_RetainsTheCropBoxOrigin(int rotation)
    {
        var path = WriteFixture(rotation);
        try
        {
            using var service = new PdfDocumentService();
            await service.OpenAsync(path);

            var box = await service.GetPageGeometryAsync(path, 1);

            Assert.Equal(RotatedPdfFixture.CropLeft, box.Left, 4);
            Assert.Equal(RotatedPdfFixture.CropBottom, box.Bottom, 4);
            Assert.Equal(RotatedPdfFixture.CropRight, box.Right, 4);
            Assert.Equal(RotatedPdfFixture.CropTop, box.Top, 4);
            Assert.Equal(rotation, box.Rotation);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task LinkBounds_RespectCropOriginAndCoverTheInk(int rotation)
    {
        var path = WriteFixture(rotation);
        try
        {
            using var service = new PdfDocumentService();
            await service.OpenAsync(path);
            var pageBox = await service.GetPageGeometryAsync(path, 1);

            var link = Assert.Single(await service.GetLinksAsync(path, 1));
            var recovered = PageGeometry.ToPageQuad(link.Bounds, pageBox);

            // Mapping the reported link bounds back through the same page box has to recover
            // the PDF's annotation rectangle. A mapping that ignores the crop origin moves it.
            Assert.Equal(RotatedPdfFixture.BlockLeft, recovered.Left, 2);
            Assert.Equal(RotatedPdfFixture.BlockBottom, recovered.Bottom, 2);
            Assert.Equal(RotatedPdfFixture.BlockRight, recovered.Right, 2);
            Assert.Equal(RotatedPdfFixture.BlockTop, recovered.Top, 2);

            using var bitmap = await service.RenderPageAsync(path, 1, 400);
            Assert.True(
                DarkFraction(bitmap, link.Bounds) > 0.5,
                $"quarter turns {rotation / 90}: crop-shifted link bounds missed the black block");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task TextBoxes_RespectCropOriginAndCoverTheInk(int rotation)
    {
        var path = WriteFixture(rotation);
        try
        {
            using var service = new PdfDocumentService();
            await service.OpenAsync(path);
            var pageBox = await service.GetPageGeometryAsync(path, 1);

            var word = Assert.Single((await service.GetTextPageAsync(1)).Words);
            var recovered = PageGeometry.ToPageQuad(word.Bounds, pageBox);

            // The Helvetica word is drawn at x=20 with a baseline of 100. Its union box has to
            // come back to that original area, rather than the crop-relative (10, 80) copy.
            Assert.InRange(recovered.Left, 19, 24);
            Assert.InRange(recovered.Right, 100, 140);
            Assert.InRange(recovered.Bottom, 95, 104);
            Assert.InRange(recovered.Top, 112, 122);

            using var bitmap = await service.RenderPageAsync(path, 1, 400);
            Assert.True(
                DarkFraction(bitmap, word.Bounds) > 0.05,
                $"quarter turns {rotation / 90}: crop-shifted word bounds missed the text");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task InkFromDisplayCoordinates_RendersWhereTheUserDrewIt(int rotation)
    {
        var path = WriteFixture(rotation);
        try
        {
            using var service = new PdfDocumentService();
            await service.OpenAsync(path);
            var pageBox = await service.GetPageGeometryAsync(path, 1);

            var target = new PdfSearchRect(0.35, 0.40, 0.30, 0.15);
            var quad = PageGeometry.ToPageQuad(target, pageBox);
            var stroke = new PdfInkStroke(
            [
                new PdfPoint(quad.Left, quad.Top),
                new PdfPoint(quad.Right, quad.Top),
                new PdfPoint(quad.Right, quad.Bottom)
            ]);

            await service.AddInkAsync(path, 1, [stroke], 255, 221, 71, 8);

            var markup = Assert.Single(await service.GetMarkupAsync(path, 1));
            var written = markup.Ink?.Strokes.Single().Points[0];
            Assert.NotNull(written);
            Assert.Equal(quad.Left, written!.Value.X, 3);
            Assert.Equal(quad.Top, written.Value.Y, 3);

            using var bitmap = await service.RenderPageAsync(path, 1, 400);
            var total = 0;
            var inside = 0;
            for (var y = 0; y < bitmap.Height; y++)
            {
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.Red < 180 || pixel.Green < 150 || pixel.Blue > 140)
                    {
                        continue;
                    }

                    total++;
                    var nx = (x + 0.5) / bitmap.Width;
                    var ny = (y + 0.5) / bitmap.Height;
                    if (nx >= target.X - 0.03 &&
                        nx <= target.X + target.Width + 0.03 &&
                        ny >= target.Y - 0.03 &&
                        ny <= target.Y + target.Height + 0.03)
                    {
                        inside++;
                    }
                }
            }

            Assert.True(total > 50, "the ink annotation was not rendered");
            Assert.True(
                inside / (double)total > 0.90,
                $"quarter turns {rotation / 90}: only {inside}/{total} ink pixels landed in the drawn area");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteFixture(int rotation)
    {
        var path = Path.Combine(Path.GetTempPath(), $"airpdf-crop-{rotation}-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, RotatedPdfFixture.Create(rotation, cropped: true));
        return path;
    }

    private static double DarkFraction(SKBitmap bitmap, PdfSearchRect bounds)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var rowBytes = bitmap.RowBytes;
        var row = new byte[rowBytes];

        var left = Math.Clamp((int)Math.Floor(bounds.X * width), 0, width - 1);
        var right = Math.Clamp((int)Math.Ceiling((bounds.X + bounds.Width) * width), left + 1, width);
        var top = Math.Clamp((int)Math.Floor(bounds.Y * height), 0, height - 1);
        var bottom = Math.Clamp((int)Math.Ceiling((bounds.Y + bounds.Height) * height), top + 1, height);

        long dark = 0;
        long total = 0;

        for (var y = top; y < bottom; y++)
        {
            Marshal.Copy(bitmap.GetPixels() + (y * rowBytes), row, 0, rowBytes);

            for (var x = left; x < right; x++)
            {
                var b = row[x * 4];
                var g = row[(x * 4) + 1];
                var r = row[(x * 4) + 2];
                if ((r + g + b) / 3 < 128)
                {
                    dark++;
                }

                total++;
            }
        }

        return total == 0 ? 0 : dark / (double)total;
    }
}
