using System.Runtime.InteropServices;

namespace AirPdf.App.Services;

/// <summary>
/// Reads the operating system's "show animations" preference once. When the user has asked
/// for reduced motion, the OCR overlay keeps its static progress states (button ring, page
/// checks, status bar) but skips the scanning beam and the completion highlight.
/// </summary>
internal static class MotionSettings
{
    /// <summary><c>SPI_GETCLIENTAREAANIMATION</c>: whether client-area animations are enabled.</summary>
    private const uint GetClientAreaAnimation = 0x1042;

    private static readonly Lazy<bool> Cached = new(Read, isThreadSafe: true);

    public static bool AnimationsEnabled => Cached.Value;

    private static bool Read()
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            // The API returns a BOOL; a failed call is treated as "animations on" so a
            // missing or restricted user32 cannot hide the feature.
            return !SystemParametersInfo(GetClientAreaAnimation, 0, out var enabled, 0) || enabled;
        }
        catch
        {
            return true;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(
        uint uiAction,
        uint uiParam,
        [MarshalAs(UnmanagedType.Bool)] out bool pvParam,
        uint fWinIni);
}
