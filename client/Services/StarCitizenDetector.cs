using System;
using System.IO;
using Microsoft.Win32;

namespace XuruVoipClient.Services;

public static class StarCitizenDetector
{
    public static string? DetectGameLogPath()
    {
        return DetectGameLogPathInternal(
            File.Exists,
            () =>
            {
                try
                {
                    return DriveInfo.GetDrives();
                }
                catch
                {
                    return Array.Empty<DriveInfo>();
                }
            },
            (subKey) =>
            {
                try
                {
                    using var key = Registry.LocalMachine.OpenSubKey(subKey);
                    return key?.GetValue("InstallLocation") as string;
                }
                catch
                {
                    return null;
                }
            }
        );
    }

    /// <summary>
    /// Runs <see cref="DetectGameLogPath"/> on a background thread so registry and drive probing
    /// (which can block on slow or disconnected drives) never stalls the UI thread.
    /// </summary>
    public static Task<string?> DetectGameLogPathAsync() => Task.Run(DetectGameLogPath);

    /// <summary>Game channels to probe, in order of preference.</summary>
    internal static readonly string[] Channels = { "LIVE", "PTU", "EPTU" };

    public static string? DetectGameLogPathInternal(
        Func<string, bool> fileExists,
        Func<DriveInfo[]> getDrives,
        Func<string, string?> getRegistryValue)
    {
        // 1. Try registry detection
        try
        {
            string[] registryPaths = new[]
            {
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\RSI Launcher",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RSI Launcher"
            };

            foreach (var relPath in registryPaths)
            {
                string? installLocation = getRegistryValue(relPath);
                if (!string.IsNullOrWhiteSpace(installLocation))
                {
                    // InstallLocation is typically C:\Program Files\Roberts Space Industries\RSI Launcher (possibly with
                    // a trailing separator, which would make GetParent return the launcher folder itself).
                    // We want C:\Program Files\Roberts Space Industries\StarCitizen\<CHANNEL>\Game.log
                    string trimmed = installLocation.Trim().Trim('"')
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (trimmed.Length == 0) continue;
                    var parentDir = Directory.GetParent(trimmed)?.FullName;
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        foreach (var channel in Channels)
                        {
                            var gameLogPath = Path.Combine(parentDir, "StarCitizen", channel, "Game.log");
                            if (fileExists(gameLogPath))
                            {
                                return gameLogPath;
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Error("Error scanning registry for Star Citizen", ex);
        }

        // 2. Try common installation paths on all ready drives
        try
        {
            var drives = getDrives();
            string[] relativeBases = new[]
            {
                @"Program Files\Roberts Space Industries\StarCitizen",
                @"Roberts Space Industries\StarCitizen",
                @"StarCitizen",
                @"Program Files (x86)\Roberts Space Industries\StarCitizen"
            };

            var readyDrives = new System.Collections.Generic.List<DriveInfo>();
            foreach (var drive in drives)
            {
                try
                {
                    if (drive.IsReady) readyDrives.Add(drive);
                }
                catch
                {
                    // Ignore inaccessible or unready drives
                }
            }

            // LIVE is preferred on every drive before falling back to PTU, then EPTU.
            foreach (var channel in Channels)
            {
                foreach (var drive in readyDrives)
                {
                    try
                    {
                        foreach (var relativeBase in relativeBases)
                        {
                            var fullPath = Path.Combine(drive.Name, relativeBase, channel, "Game.log");
                            if (fileExists(fullPath))
                            {
                                return fullPath;
                            }
                        }
                    }
                    catch
                    {
                        // Ignore inaccessible drives during iteration
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Error("Error scanning drives for Star Citizen", ex);
        }

        return null;
    }
}
