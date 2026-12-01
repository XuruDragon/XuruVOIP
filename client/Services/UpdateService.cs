using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace XuruVoipClient.Services;

public class UpdateService
{
    private static readonly HttpClient HttpClient = new();

    static UpdateService()
    {
        // GitHub API requires a User-Agent header to prevent 403 Forbidden responses
        HttpClient.DefaultRequestHeaders.UserAgent.ParseAdd("XuruVoipClient");
    }

    /// <summary>
    /// Checks if a newer release version exists on GitHub compared to the current version.
    /// </summary>
    /// <param name="currentVersionStr">Current client version string (e.g. "1.0.0" or "1.0.0-RC1")</param>
    /// <returns>A tuple indicating if an update is available and the tag name of the latest version</returns>
    public static async Task<(bool UpdateAvailable, string LatestVersion)> CheckForUpdatesAsync(string currentVersionStr)
    {
        try
        {
            var response = await HttpClient.GetStringAsync("https://api.github.com/repos/XuruDragon/XuruVOIP/releases/latest");
            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("tag_name", out var tagProp))
            {
                string latestTag = tagProp.GetString() ?? "";
                bool updateAvailable = IsUpdateAvailable(latestTag, currentVersionStr);
                return (updateAvailable, latestTag);
            }
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to check for updates from GitHub Releases API", ex);
        }

        return (false, string.Empty);
    }

    internal static bool IsUpdateAvailable(string latestTag, string currentVersionStr)
    {
        // Semantic version precedence: a prerelease (1.0.0-RC1) is lower than its final release (1.0.0)
        if (AppVersion.TryParse(latestTag, out var latestVer) && AppVersion.TryParse(currentVersionStr, out var currentVer))
        {
            return latestVer!.CompareTo(currentVer) > 0;
        }
        return false;
    }

    /// <summary>
    /// True when the given version comes from a local development build (0.0.0-dev or unparseable),
    /// in which case the update check is skipped.
    /// </summary>
    internal static bool IsDevBuild(string currentVersionStr)
    {
        return !AppVersion.TryParse(currentVersionStr, out var version) || version!.IsDevBuild;
    }

    /// <summary>
    /// Checks if the application is running from the default Program Files directories,
    /// indicating it was installed via the MSI installer.
    /// </summary>
    public static bool IsInstalledVersion()
    {
        try
        {
            string exePath = AppDomain.CurrentDomain.BaseDirectory;
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            return exePath.StartsWith(programFiles, StringComparison.OrdinalIgnoreCase) ||
                   exePath.StartsWith(programFilesX86, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to check if app is installed version", ex);
            return false;
        }
    }

    /// <summary>
    /// Checks if the target version is live on the WinGet catalog.
    /// </summary>
    public static async Task<bool> IsVersionAvailableOnWinGetAsync(string versionStr)
    {
        try
        {
            string cleanVersion = versionStr.TrimStart('v').Trim();
            
            // Try with the clean version string first
            if (await RunWinGetShowCheckAsync(cleanVersion))
                return true;

            // If it parses as a Version, try formatting it to 4 parts (e.g. 0.2.0 -> 0.2.0.0)
            if (Version.TryParse(cleanVersion, out var parsedVersion))
            {
                string fourDigitVersion = $"{parsedVersion.Major}.{parsedVersion.Minor}.{parsedVersion.Build}.{Math.Max(0, parsedVersion.Revision)}";
                if (fourDigitVersion != cleanVersion && await RunWinGetShowCheckAsync(fourDigitVersion))
                    return true;
            }
        }
        catch (Exception ex)
        {
            LogService.Error("Error checking winget version availability", ex);
        }
        return false;
    }

    /// <summary>Maximum time allowed for one "winget show" call before the process tree is killed.</summary>
    internal static readonly TimeSpan WinGetTimeout = TimeSpan.FromSeconds(30);

    private static Task<bool> RunWinGetShowCheckAsync(string version)
    {
        return RunProcessForExitCodeAsync(
            "winget",
            $"show XuruDragon.XuruVOIPClient --version {version}",
            WinGetTimeout);
    }

    /// <summary>
    /// Runs a process with redirected output, drains stdout and stderr asynchronously so the child can never
    /// block on a full pipe, and kills the whole process tree when <paramref name="timeout"/> elapses.
    /// Returns true only when the process exits with code 0 within the timeout.
    /// </summary>
    internal static async Task<bool> RunProcessForExitCodeAsync(string fileName, string arguments, TimeSpan timeout)
    {
        System.Diagnostics.Process? process = null;
        try
        {
            process = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };

            if (!process.Start())
            {
                return false;
            }

            using var cts = new System.Threading.CancellationTokenSource(timeout);
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(cts.Token);
            Task<string> stderr = process.StandardError.ReadToEndAsync(cts.Token);

            try
            {
                await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                LogService.Error($"'{fileName}' did not exit within {timeout.TotalSeconds:F0} s; killing the process tree.");
                try { process.Kill(entireProcessTree: true); } catch { }
                return false;
            }

            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // Typically the executable is not installed or not on PATH.
            LogService.Info($"Could not start '{fileName}': {ex.Message}");
            return false;
        }
        catch (Exception ex)
        {
            LogService.Error($"Failed to run '{fileName}'", ex);
            return false;
        }
        finally
        {
            process?.Dispose();
        }
    }
}
