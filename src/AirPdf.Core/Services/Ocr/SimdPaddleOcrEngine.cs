using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Small;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny;

namespace AirPdf.Core.Services.Ocr;

/// <summary>
/// PP-OCRv6 (Chinese/English, tiny or small) through Sdcb.SimdPaddleOCR. The model is
/// embedded in the referenced model package, so no download or temporary file is involved,
/// and the engine runs entirely on the CPU so AirPDF keeps its "no native libraries" AOT shape.
/// </summary>
/// <remarks>
/// The first <see cref="Recognize"/> call loads and warms the models (tens of milliseconds
/// in a NativeAOT build); later calls reuse them. The engine serialises inference so one
/// shared instance is safe for every window and document in the process.
/// </remarks>
public sealed class SimdPaddleOcrEngine : IOcrEngine
{
    private readonly OcrQuality _quality;
    private readonly object _gate = new();
    private PaddleOcrAll? _ocr;
    private bool _disposed;

    public SimdPaddleOcrEngine(OcrQuality quality = OcrQuality.Fast) => _quality = quality;

    public bool IsAvailable
    {
        get
        {
            lock (_gate)
            {
                return !_disposed;
            }
        }
    }

    public OcrPage Recognize(ReadOnlySpan<byte> pixels, int width, int height, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (stride < width * 4)
        {
            throw new ArgumentOutOfRangeException(nameof(stride), "The BGRA stride is smaller than one row.");
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var ocr = _ocr ??= Load();
            var result = ocr.Run(
                pixels,
                width,
                height,
                stride,
                ImagePixelFormat.Bgra32,
                new PaddleOcrRunOptions { ReturnCtcAlignment = true });

            return Convert(result);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _ocr?.Dispose();
            _ocr = null;
        }
    }

    private PaddleOcrAll Load() =>
        PaddleOcrAll.Load(
            _quality == OcrQuality.Accurate ? ChineseV6SmallModels.Default : ChineseV6TinyModels.Default,
            new PaddleOcrOptions
            {
                Detector = new() { Backend = OcrBackend.Cpu },
                Classifier = new() { Backend = OcrBackend.Cpu },
                Recognizer = new() { Backend = OcrBackend.Cpu }
            });

    private static OcrPage Convert(PaddleOcrResult result)
    {
        var lines = new List<OcrLine>(result.Lines.Length);
        foreach (var line in result.Lines)
        {
            var characters = line.CtcSpans is { Length: > 0 }
                ? line.EstimateCharacterBoxes().Select(character => new OcrCharacter(
                    character.Text,
                    new OcrBox(
                        character.X1,
                        character.Y1,
                        character.X2,
                        character.Y2,
                        character.X3,
                        character.Y3,
                        character.X4,
                        character.Y4),
                    character.Score)).ToArray()
                : [];

            lines.Add(new OcrLine(
                line.Text,
                new OcrBox(
                    line.Box.X1,
                    line.Box.Y1,
                    line.Box.X2,
                    line.Box.Y2,
                    line.Box.X3,
                    line.Box.Y3,
                    line.Box.X4,
                    line.Box.Y4),
                line.Box.Score,
                line.RecognitionScore,
                characters));
        }

        return new OcrPage(lines);
    }
}
