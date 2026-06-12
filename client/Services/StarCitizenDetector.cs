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
                if (!string.IsNullOrEmpty(installLocation))
                {
                    // InstallLocation is typically C:\Program Files\Roberts Space Industries\RSI Launcher
                    // We want C:\Program Files\Roberts Space Industries\StarCitizen\LIVE\Game.log
                    var parentDir = Directory.GetParent(installLocation)?.FullName;
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        var gameLogPath = Path.Combine(parentDir, "StarCitizen", "LIVE", "Game.log");
                        if (fileExists(gameLogPath))
                        {
                            return gameLogPath;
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
            string[] relativeCandidates = new[]
            {
                @"Program Files\Roberts Space Industries\StarCitizen\LIVE\Game.log",
                @"Roberts Space Industries\StarCitizen\LIVE\Game.log",
                @"StarCitizen\LIVE\Game.log",
                @"Program Files (x86)\Roberts Space Industries\StarCitizen\LIVE\Game.log"
            };

            foreach (var drive in drives)
            {
                try
                {
                    if (drive.IsReady)
                    {
                        foreach (var candidate in relativeCandidates)
                        {
                            var fullPath = Path.Combine(drive.Name, candidate);
                            if (fileExists(fullPath))
                            {
                                return fullPath;
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore inaccessible or unready drives during iteration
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
