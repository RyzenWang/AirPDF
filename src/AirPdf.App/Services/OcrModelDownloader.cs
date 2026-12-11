using System.Security.Cryptography;

namespace AirPdf.App.Services;

/// <summary>One raw model file plus the mirrors that can supply it and its checksum.</summary>
public sealed record OcrModelFile(
    string FileName,
    long Length,
    string Sha256,
    IReadOnlyList<Uri> Mirrors);

/// <summary>Installs the optional high-accuracy OCR model into its cache directory.</summary>
public interface IOcrModelInstaller
{
    /// <summary>Directory the OCR engine reads the model files from.</summary>
    string ModelDirectory { get; }

    /// <summary>True when a complete, version-matching model is cached.</summary>
    bool IsInstalled { get; }

    /// <summary>
    /// Downloads and verifies the model unless it is already cached. Progress is 0..1 over
    /// all files. Cancellation leaves the cache without a completion marker.
    /// </summary>
    Task InstallAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Downloads the PP-OCRv6 small model on first use. The app stays small and the reader gets
/// the higher-accuracy model only when they ask for it. Files are pinned to a commit in the
/// upstream Sdcb.SimdPaddleOCR repository and verified against hard-coded SHA-256 hashes;
/// a mirror cannot substitute different bytes without failing the check.
/// </summary>
public sealed class OcrModelDownloader : IOcrModelInstaller, IDisposable
{
    /// <summary>Identifies the cache format and the pinned model revision.</summary>
    public const string Version = "ppocr-v6-small-6c879aad";

    private const string Commit = "6c879aad45de8fcf870a65c9531d3bc7da72fb77";
    private const string RawRoot = "https://raw.githubusercontent.com/sdcb/SimdPaddleOCR/" + Commit + "/models/";
    private const string JsDelivrRoot = "https://cdn.jsdelivr.net/gh/sdcb/SimdPaddleOCR@" + Commit + "/models/";
    private const string ProxyRoot = "https://gh-proxy.com/https://raw.githubusercontent.com/sdcb/SimdPaddleOCR/" + Commit + "/models/";

    /// <summary>
    /// jsDelivr is fast but rejects files over 20 MB, so the 21 MB recognition model uses a
    /// GitHub proxy first and raw GitHub as a fallback. Every mirror is checksum-verified.
    /// </summary>
    public static IReadOnlyList<OcrModelFile> DefaultFiles { get; } =
    [
        new(
            "small_det.onnx",
            9_880_512,
            "d73e0058b7a8086bbd57f3d10b8bcd4ff95363f67e06e2762b5e814fe9c9410e",
            [new Uri(JsDelivrRoot + "small_det.onnx"), new Uri(ProxyRoot + "small_det.onnx"), new Uri(RawRoot + "small_det.onnx")]),
        new(
            "small_rec.onnx",
            21_159_378,
            "5435fd747c9e0efe15a96d0b378d5bd157e9492ed8fd80edf08f30d02fa24634",
            [new Uri(ProxyRoot + "small_rec.onnx"), new Uri(RawRoot + "small_rec.onnx")]),
        new(
            "rec_keys.txt",
            74_947,
            "b5f2bfe2bdd9448429e3e82b51c789775d9b42f2403d082b00662eb77e401c5d",
            [new Uri(JsDelivrRoot + "rec_keys.txt"), new Uri(ProxyRoot + "rec_keys.txt"), new Uri(RawRoot + "rec_keys.txt")])
    ];

    private readonly HttpClient _http;
    private readonly IReadOnlyList<OcrModelFile> _files;
    private bool _disposed;

    public OcrModelDownloader(
        string modelDirectory,
        IReadOnlyList<OcrModelFile>? files = null,
        HttpMessageHandler? handler = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelDirectory);
        ModelDirectory = modelDirectory;
        _files = files ?? DefaultFiles;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromMinutes(10);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AirPDF/0.9.5");
    }

    public string ModelDirectory { get; }

    public bool IsInstalled
    {
        get
        {
            try
            {
                var marker = Path.Combine(ModelDirectory, ".installed");
                if (!File.Exists(marker) ||
                    !string.Equals(File.ReadAllText(marker).Trim(), Version, StringComparison.Ordinal))
                {
                    return false;
                }

                return _files.All(file =>
                {
                    var path = Path.Combine(ModelDirectory, file.FileName);
                    return File.Exists(path) && new FileInfo(path).Length == file.Length;
                });
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    public async Task InstallAsync(
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsInstalled)
        {
            progress?.Report(1);
            return;
        }

        Directory.CreateDirectory(ModelDirectory);
        var staging = Path.Combine(Path.GetTempPath(), "AirPdf-ocr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var totalBytes = _files.Sum(file => file.Length);
            long completedBytes = 0;
            foreach (var file in _files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = Path.Combine(staging, file.FileName);
                await DownloadVerifiedAsync(
                        file,
                        target,
                        bytes => progress?.Report(totalBytes == 0
                            ? 0
                            : Math.Clamp((completedBytes + bytes) / (double)totalBytes, 0, 1)),
                        cancellationToken)
                    .ConfigureAwait(false);
                completedBytes += file.Length;
                progress?.Report(Math.Clamp(completedBytes / (double)totalBytes, 0, 1));
            }

            var marker = Path.Combine(ModelDirectory, ".installed");
            if (File.Exists(marker))
            {
                File.Delete(marker);
            }

            foreach (var file in _files)
            {
                File.Move(
                    Path.Combine(staging, file.FileName),
                    Path.Combine(ModelDirectory, file.FileName),
                    overwrite: true);
            }

            await File.WriteAllTextAsync(marker, Version, cancellationToken).ConfigureAwait(false);
            progress?.Report(1);
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private async Task DownloadVerifiedAsync(
        OcrModelFile file,
        string targetPath,
        Action<long> reportBytes,
        CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        foreach (var mirror in file.Mirrors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await DownloadFileAsync(mirror, file, targetPath, reportBytes, cancellationToken)
                    .ConfigureAwait(false);

                using var stream = File.OpenRead(targetPath);
                using var sha256 = SHA256.Create();
                var hash = await sha256.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
                var actual = Convert.ToHexStringLower(hash);
                if (!string.Equals(actual, file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"Checksum mismatch for {file.FileName}: expected {file.Sha256}, got {actual}.");
                }

                reportBytes(file.Length);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (
                error is HttpRequestException or IOException or InvalidDataException ||
                error is OperationCanceledException)
            {
                // A timed-out request is not a user cancellation: try the next mirror.
                lastError = error;
                TryDelete(targetPath);
            }
        }

        throw new OcrModelDownloadException(file.FileName, lastError);
    }

    private async Task DownloadFileAsync(
        Uri mirror,
        OcrModelFile file,
        string targetPath,
        Action<long> reportBytes,
        CancellationToken cancellationToken)
    {
        using var response = await _http
            .GetAsync(mirror, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is { } contentLength &&
            contentLength != file.Length)
        {
            throw new InvalidDataException(
                $"Unexpected length for {file.FileName}: expected {file.Length}, got {contentLength}.");
        }

        await using var input = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        await using var output = File.Create(targetPath);

        var buffer = new byte[81920];
        long received = 0;
        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;
            if (received > file.Length)
            {
                throw new InvalidDataException(
                    $"Unexpected data after {file.Length} bytes for {file.FileName}.");
            }

            reportBytes(received);
        }

        if (received != file.Length)
        {
            throw new IOException(
                $"Truncated download for {file.FileName}: expected {file.Length}, got {received}.");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _http.Dispose();
    }
}

/// <summary>The high-accuracy model could not be downloaded from any mirror.</summary>
public sealed class OcrModelDownloadException : Exception
{
    public OcrModelDownloadException(string fileName, Exception? innerException)
        : base($"Could not download the OCR model file {fileName}.", innerException)
    {
        FileName = fileName;
    }

    public string FileName { get; }
}
