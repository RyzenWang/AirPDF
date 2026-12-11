using AirPdf.Core.Services;
using AirPdf.Core.Services.Ocr;

namespace AirPdf.App.Services;

/// <summary>
/// State that is shared by every window in the process: one settings file, one language,
/// one theme, one update channel. Windows own their document and view models, not these.
/// </summary>
public sealed class AppServices : IDisposable
{
    public AppServices(string? settingsDirectory = null, IOcrModelInstaller? ocrModels = null)
    {
        SettingsService = new SettingsService(settingsDirectory);
        Settings = SettingsService.Load();
        Localization = new LocalizationService();
        Localization.Apply(Settings.Language);
        Theme = new ThemeService(SettingsService, Settings);
        Updates = new UpdateService();
        OcrModels = ocrModels ?? new OcrModelDownloader(
            settingsDirectory is null
                ? DefaultModelDirectory()
                : Path.Combine(settingsDirectory, "ocr-models"));

        var quality = string.Equals(Settings.OcrQuality, "accurate", StringComparison.OrdinalIgnoreCase) &&
                      OcrModels.IsInstalled
            ? OcrQuality.Accurate
            : OcrQuality.Fast;
        if (quality == OcrQuality.Fast &&
            string.Equals(Settings.OcrQuality, "accurate", StringComparison.OrdinalIgnoreCase))
        {
            // The cached model was removed (or the app moved to a new cache version): fall
            // back to the embedded model instead of failing the first OCR pass.
            Settings.OcrQuality = "fast";
            SettingsService.Save(Settings);
        }

        Ocr = new OcrTextService(
            requestedQuality => requestedQuality == OcrQuality.Accurate
                ? new SimdPaddleOcrEngine(OcrModels.ModelDirectory)
                : new SimdPaddleOcrEngine(),
            quality);
    }

    private static string DefaultModelDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AirPdf",
            "models",
            OcrModelDownloader.Version);

    public SettingsService SettingsService { get; }

    public AppSettings Settings { get; }

    public LocalizationService Localization { get; }

    public ThemeService Theme { get; }

    public UpdateService Updates { get; }

    /// <summary>
    /// Optional high-accuracy model cache. The embedded tiny model needs no installer; the
    /// small model downloads on first use and can be checked/installed from the OCR menu.
    /// </summary>
    public IOcrModelInstaller OcrModels { get; }

    /// <summary>
    /// One OCR service for the whole process: the PP-OCRv6 models are expensive to load
    /// and benefit from being reused by every tab and window. The engine itself serialises
    /// inference.
    /// </summary>
    public OcrTextService Ocr { get; }

    /// <summary>
    /// Raised after a window adds, removes, or clears recent files, so the other windows can
    /// refresh their shelf. The list itself is shared, but each window builds its own
    /// view models from it.
    /// </summary>
    public event EventHandler? RecentFilesChanged;

    public void NotifyRecentFilesChanged() => RecentFilesChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Raised when any window adds, renames, moves, or removes a bookmark.</summary>
    public event EventHandler? BookmarksChanged;

    public void NotifyBookmarksChanged() => BookmarksChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        Ocr.Dispose();
        (OcrModels as IDisposable)?.Dispose();
        Theme.Dispose();
        Localization.Dispose();
    }
}
