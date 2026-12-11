using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny;
using Sdcb.SimdPaddleOCR.Models.TextLineOrientation;

namespace AirPdf.Core.Services.Ocr;

/// <summary>
/// PP-OCRv6 (Chinese/English) through Sdcb.SimdPaddleOCR. The default tiny model is embedded
/// in the referenced model package. The high-accuracy small model is not embedded: when a
/// model directory is supplied, the detector, recogniser and dictionary are read from the
/// files the reader downloaded, and the line-orientation classifier still comes from the
/// embedded shared package. Inference runs entirely on the CPU either way.
/// </summary>
/// <remarks>
/// The first <see cref="Recognize"/> call loads and warms the models (tens of milliseconds
/// in a NativeAOT build); later calls reuse them. The engine serialises inference so one
/// shared instance is safe for every window and document in the process.
/// </remarks>
public sealed class SimdPaddleOcrEngine : IOcrEngine
{
    private readonly string? _modelDirectory;
    private readonly object _gate = new();
    private PaddleOcrAll? _ocr;
    private bool _disposed;

    /// <param name="downloadedSmallModelDirectory">
    /// Directory holding <see cref="OcrSmallModelFiles"/> for the high-accuracy model, or
    /// null/empty to use the embedded tiny model.
    /// </param>
    public SimdPaddleOcrEngine(string? downloadedSmallModelDirectory = null) =>
        _modelDirectory = string.IsNullOrWhiteSpace(downloadedSmallModelDirectory)
            ? null
            : downloadedSmallModelDirectory;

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

    private PaddleOcrAll Load()
    {
        var options = new PaddleOcrOptions
        {
            Detector = new() { Backend = OcrBackend.Cpu },
            Classifier = new() { Backend = OcrBackend.Cpu },
            Recognizer = new() { Backend = OcrBackend.Cpu }
        };

        if (_modelDirectory is null)
        {
            return PaddleOcrAll.Load(ChineseV6TinyModels.Default, options);
        }

        using var detection = File.OpenRead(Path.Combine(_modelDirectory, OcrSmallModelFiles.Detection));
        using var recognition = File.OpenRead(Path.Combine(_modelDirectory, OcrSmallModelFiles.Recognition));
        using var dictionary = File.OpenRead(Path.Combine(_modelDirectory, OcrSmallModelFiles.Dictionary));
        using var classifier = TextLineOrientationModel.Provider.OpenRead();
        return PaddleOcrAll.Load(detection, classifier, recognition, dictionary, options);
    }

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
