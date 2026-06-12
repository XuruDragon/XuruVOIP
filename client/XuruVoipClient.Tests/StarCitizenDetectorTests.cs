using Xunit;
using System.IO;
using System.Linq;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class StarCitizenDetectorTests
{
    [Fact]
    public void DetectGameLogPath_ShouldFindPathFromRegistry()
    {
        // GIVEN
        string mockLocation = @"C:\Program Files\Roberts Space Industries\RSI Launcher";
        string expectedPath = @"C:\Program Files\Roberts Space Industries\StarCitizen\LIVE\Game.log";

        // WHEN
        var result = StarCitizenDetector.DetectGameLogPathInternal(
            fileExists: (p) => p == expectedPath,
            getDrives: () => System.Array.Empty<DriveInfo>(),
            getRegistryValue: (key) => key.Contains("RSI Launcher") ? mockLocation : null
        );

        // THEN
        Assert.Equal(expectedPath, result);
    }

    [Fact]
    public void DetectGameLogPath_ShouldFindPathFromDrivesIfRegistryMissing()
    {
        // GIVEN
        var readyDrive = DriveInfo.GetDrives().FirstOrDefault(d => d.IsReady);
        if (readyDrive == null) return; // Skip if no ready drive

        string expectedPath = Path.Combine(readyDrive.Name, @"Roberts Space Industries\StarCitizen\LIVE\Game.log");

        // WHEN
        var result = StarCitizenDetector.DetectGameLogPathInternal(
            fileExists: (p) => p == expectedPath,
            getDrives: () => new[] { readyDrive },
            getRegistryValue: (key) => null
        );

        // THEN
        Assert.Equal(expectedPath, result);
    }

    [Fact]
    public void DetectGameLogPath_ShouldReturnNullWhenNoMatches()
    {
        // WHEN
        var result = StarCitizenDetector.DetectGameLogPathInternal(
            fileExists: (p) => false,
            getDrives: () => System.Array.Empty<DriveInfo>(),
            getRegistryValue: (key) => null
        );

        // THEN
        Assert.Null(result);
    }
}
