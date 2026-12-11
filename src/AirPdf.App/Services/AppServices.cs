using AirPdf.Core.Services;
using AirPdf.Core.Services.Ocr;

namespace AirPdf.App.Services;

/// <summary>
/// State that is shared by every window in the process: one settings file, one language,
/// one theme, one update channel. Windows own their document and view models, not these.
/// </summary>
public sealed class AppServices : IDisposable
{
    public AppServices(string? settingsDirectory = null)
    {
        SettingsService = new SettingsService(settingsDirectory);
        Settings = SettingsService.Load();
        Localization = new LocalizationService();
        Localization.Apply(Settings.Language);
        Theme = new ThemeService(SettingsService, Settings);
        Updates = new UpdateService();
        Ocr = new OcrTextService(
            string.Equals(Settings.OcrQuality, "accurate", StringComparison.OrdinalIgnoreCase)
                ? OcrQuality.Accurate
                : OcrQuality.Fast);
    }

    public SettingsService SettingsService { get; }

    public AppSettings Settings { get; }

    public LocalizationService Localization { get; }

    public ThemeService Theme { get; }

    public UpdateService Updates { get; }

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
        Theme.Dispose();
        Localization.Dispose();
    }
}
