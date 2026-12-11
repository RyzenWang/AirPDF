namespace AirPdf.Core.Services.Ocr;

/// <summary>
/// One axis-aligned quadrilateral reported by the OCR engine, in the pixel space of the
/// raster that was scanned. The four corners are ordered around the box.
/// </summary>
public readonly record struct OcrBox(
    float X1,
    float Y1,
    float X2,
    float Y2,
    float X3,
    float Y3,
    float X4,
    float Y4)
{
    public float Left => MathF.Min(MathF.Min(X1, X2), MathF.Min(X3, X4));

    public float Top => MathF.Min(MathF.Min(Y1, Y2), MathF.Min(Y3, Y4));

    public float Right => MathF.Max(MathF.Max(X1, X2), MathF.Max(X3, X4));

    public float Bottom => MathF.Max(MathF.Max(Y1, Y2), MathF.Max(Y3, Y4));

    public float Width => Right - Left;

    public float Height => Bottom - Top;
}

/// <summary>One estimated character box inside an OCR line.</summary>
public readonly record struct OcrCharacter(string Text, OcrBox Box, float Score);

/// <summary>
/// One text line reported by the OCR engine: the recognised text, its quad in raster
/// pixels, the detection and recognition scores, and the optional per-character boxes.
/// </summary>
public sealed record OcrLine(
    string Text,
    OcrBox Box,
    float DetectionScore,
    float RecognitionScore,
    IReadOnlyList<OcrCharacter> Characters);

/// <summary>The raw result of one OCR pass over a raster.</summary>
public sealed record OcrPage(IReadOnlyList<OcrLine> Lines);


/// <summary>Trade-off between the fast tiny model and the more accurate small model.</summary>
public enum OcrQuality
{
    /// <summary>PP-OCRv6 tiny: fastest, smallest model; the default.</summary>
    Fast,

    /// <summary>PP-OCRv6 small: roughly twice the time and memory, higher accuracy on hard scans.</summary>
    Accurate
}


/// <summary>File names of the downloadable PP-OCRv6 small model inside its cache directory.</summary>
public static class OcrSmallModelFiles
{
    public const string Detection = "small_det.onnx";
    public const string Recognition = "small_rec.onnx";
    public const string Dictionary = "rec_keys.txt";

    public static readonly string[] All = [Detection, Recognition, Dictionary];
}
