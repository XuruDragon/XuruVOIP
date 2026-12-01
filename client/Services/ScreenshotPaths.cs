using System.IO;

namespace XuruVoipClient.Services;

/// <summary>
/// Resolves the folder where game screenshots are saved. The default is the user's Pictures
/// folder (<c>Pictures\XuruVOIP</c>); when Pictures is unavailable or cannot be written, it falls
/// back to <c>%LOCALAPPDATA%\XuruVoip\Screenshots</c>. The install directory is never used because
/// it is read-only for per-machine (Program Files) installs.
/// </summary>
public static class ScreenshotPaths
{
    /// <summary>Sub-folder created inside the user's Pictures folder.</summary>
    public const string PicturesSubfolder = "XuruVOIP";

    /// <summary>Returns the preferred screenshot folder without touching the file system.</summary>
    public static string ResolveDirectory(Func<Environment.SpecialFolder, string> getFolderPath)
    {
        string pictures = SafeGetFolder(getFolderPath, Environment.SpecialFolder.MyPictures);
        if (!string.IsNullOrWhiteSpace(pictures))
        {
            return Path.Combine(pictures, PicturesSubfolder);
        }
        return ResolveFallbackDirectory(getFolderPath);
    }

    /// <summary>Returns the fallback folder: <c>%LOCALAPPDATA%\XuruVoip\Screenshots</c> (temp folder if even that is unavailable).</summary>
    public static string ResolveFallbackDirectory(Func<Environment.SpecialFolder, string> getFolderPath)
    {
        string localAppData = SafeGetFolder(getFolderPath, Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.GetTempPath();
        }
        return Path.Combine(localAppData, "XuruVoip", "Screenshots");
    }

    /// <summary>
    /// Resolves the screenshot folder and creates it. When the preferred folder cannot be created,
    /// the fallback folder is created and returned instead.
    /// </summary>
    public static string EnsureDirectory(
        Func<Environment.SpecialFolder, string> getFolderPath,
        Action<string> createDirectory)
    {
        string preferred = ResolveDirectory(getFolderPath);
        try
        {
            createDirectory(preferred);
            return preferred;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            string fallback = ResolveFallbackDirectory(getFolderPath);
            if (string.Equals(fallback, preferred, StringComparison.OrdinalIgnoreCase)) throw;
            LogService.Info($"Screenshot folder '{preferred}' is not writable ({ex.Message}), using '{fallback}'.");
            createDirectory(fallback);
            return fallback;
        }
    }

    /// <summary>Creates and returns the screenshot folder for the current user.</summary>
    public static string EnsureDirectory() =>
        EnsureDirectory(Environment.GetFolderPath, path => Directory.CreateDirectory(path));

    /// <summary>Builds the screenshot file name for <paramref name="timestamp"/> (<c>sc_screenshot_yyyyMMdd_HHmmss.png</c>).</summary>
    public static string BuildFileName(DateTime timestamp) => $"sc_screenshot_{timestamp:yyyyMMdd_HHmmss}.png";

    private static string SafeGetFolder(Func<Environment.SpecialFolder, string> getFolderPath, Environment.SpecialFolder folder)
    {
        try
        {
            return getFolderPath(folder) ?? "";
        }
        catch (PlatformNotSupportedException)
        {
            return "";
        }
    }
}
