namespace AirPdf.Core.Services.Ocr;

/// <summary>
/// Recognises text in an interleaved BGRA32 raster. Implementations are process-wide,
/// serialise their own inference calls, and only initialise heavy model state on the first
/// <see cref="Recognize"/> call so opening a document never pays for OCR.
/// </summary>
public interface IOcrEngine : IDisposable
{
    /// <summary>
    /// False once disposed. A true value does not guarantee the model will load; failures
    /// surface from <see cref="Recognize"/> so the caller can report them.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Runs detection and recognition over <paramref name="pixels"/>. The span stays valid
    /// for the duration of the call only; implementations must not retain it.
    /// </summary>
    OcrPage Recognize(ReadOnlySpan<byte> pixels, int width, int height, int stride);
}
