using System.Net;
using System.Security.Cryptography;
using System.Text;
using AirPdf.App.Services;
using Xunit;

namespace AirPdf.App.Tests;

public sealed class OcrModelDownloaderTests
{
    [Fact]
    public async Task InstallAsync_VerifiesAndWritesTheModelCache()
    {
        var payload = Encoding.UTF8.GetBytes("small-model-payload");
        var file = new OcrModelFile(
            "small_det.onnx",
            payload.Length,
            Convert.ToHexStringLower(SHA256.HashData(payload)),
            [new Uri("https://bad.invalid/small_det.onnx"), new Uri("https://good.invalid/small_det.onnx")]);
        using var handler = new StubHttpHandler(
            request => request.RequestUri!.Host == "bad.invalid"
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload)
                });
        var directory = CreateModelDirectory();
        try
        {
            using var downloader = new OcrModelDownloader(directory, [file], handler);
            var progress = new RecordingProgress();

            await downloader.InstallAsync(progress);

            Assert.True(downloader.IsInstalled);
            Assert.Equal(payload, await File.ReadAllBytesAsync(Path.Combine(directory, file.FileName)));
            Assert.Contains(progress.Values, value => value >= 1);
        }
        finally
        {
            TryDelete(directory);
        }
    }

    [Fact]
    public async Task InstallAsync_ChecksumMismatch_LeavesTheCacheUninstalled()
    {
        var payload = Encoding.UTF8.GetBytes("wrong-model-payload");
        var file = new OcrModelFile(
            "small_det.onnx",
            payload.Length,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("expected-payload"))),
            [new Uri("https://good.invalid/small_det.onnx")]);
        using var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });
        var directory = CreateModelDirectory();
        try
        {
            using var downloader = new OcrModelDownloader(directory, [file], handler);

            await Assert.ThrowsAsync<OcrModelDownloadException>(() => downloader.InstallAsync());

            Assert.False(downloader.IsInstalled);
            Assert.False(File.Exists(Path.Combine(directory, file.FileName)));
        }
        finally
        {
            TryDelete(directory);
        }
    }

    private static string CreateModelDirectory() =>
        Path.Combine(Path.GetTempPath(), "airpdf-ocr-model-test-" + Guid.NewGuid().ToString("N"));

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    private sealed class RecordingProgress : IProgress<double>
    {
        public List<double> Values { get; } = [];

        public void Report(double value) => Values.Add(value);
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responseFactory(request));
    }
}
