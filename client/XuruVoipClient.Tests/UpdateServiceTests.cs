using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class UpdateServiceTests
{
    [Theory]
    [InlineData("v1.1.0", "1.0.0")]
    [InlineData("1.5.0", "v1.4.9")]
    [InlineData("v2.0.0.0", "v1.9.9.9")]
    [InlineData("v10.0", "9.0")]
    public void IsUpdateAvailable_NewerVersionAvailable_ReturnsTrue(string latest, string current)
    {
        // WHEN
        bool result = UpdateService.IsUpdateAvailable(latest, current);

        // THEN
        Assert.True(result);
    }

    [Theory]
    [InlineData("v1.0.0", "1.0.0")]
    [InlineData("1.0.0", "v1.0.0")]
    [InlineData("v0.9.5", "1.0.0")]
    [InlineData("1.2.3", "v1.2.4")]
    [InlineData("v1.0.0.0", "v1.0.0.0")]
    public void IsUpdateAvailable_OlderOrSameVersion_ReturnsFalse(string latest, string current)
    {
        // WHEN
        bool result = UpdateService.IsUpdateAvailable(latest, current);

        // THEN
        Assert.False(result);
    }

    [Theory]
    [InlineData("", "1.0.0")]
    [InlineData("v1.0.0", "")]
    [InlineData("abc", "1.0.0")]
    [InlineData("1.0.0", "xyz")]
    [InlineData(null, "1.0.0")]
    [InlineData("1.0.0", null)]
    public void IsUpdateAvailable_InvalidVersionStrings_ReturnsFalse(string? latest, string? current)
    {
        // WHEN
        bool result = UpdateService.IsUpdateAvailable(latest!, current!);

        // THEN
        Assert.False(result);
    }

    [Theory]
    [InlineData("v1.0.0", "1.0.0-RC1")]
    [InlineData("v1.0.0-RC2", "1.0.0-RC1")]
    [InlineData("v1.0.0-beta.11", "1.0.0-beta.2")]
    [InlineData("v1.0.1-RC1", "1.0.0")]
    public void IsUpdateAvailable_PrereleasePrecedence_ReturnsTrue(string latest, string current)
    {
        Assert.True(UpdateService.IsUpdateAvailable(latest, current));
    }

    [Theory]
    [InlineData("v1.0.0-RC1", "1.0.0")]
    [InlineData("v1.0.0-RC1", "1.0.0-RC1")]
    [InlineData("v1.0.0-alpha", "1.0.0-alpha.1")]
    [InlineData("v1.0.0", "1.0.0+abc123")]
    [InlineData("v1.0.0", "1.0.0.0")]
    public void IsUpdateAvailable_PrereleaseNeverNewerThanFinal_ReturnsFalse(string latest, string current)
    {
        Assert.False(UpdateService.IsUpdateAvailable(latest, current));
    }

    [Theory]
    [InlineData("0.0.0-dev", true)]
    [InlineData("", true)]
    [InlineData("garbage", true)]
    [InlineData("1.2.3", false)]
    [InlineData("1.2.3-RC1", false)]
    [InlineData("0.0.0", false)]
    public void IsDevBuild_DetectsLocalBuilds(string current, bool expected)
    {
        Assert.Equal(expected, UpdateService.IsDevBuild(current));
    }

    [Fact]
    public void IsInstalledVersion_RunningFromTestFolder_ReturnsFalse()
    {
        // WHEN
        bool result = UpdateService.IsInstalledVersion();

        // THEN
        Assert.False(result);
    }

    [Fact]
    public async System.Threading.Tasks.Task IsVersionAvailableOnWinGetAsync_NonExistentVersion_ReturnsFalse()
    {
        // WHEN
        bool result = await UpdateService.IsVersionAvailableOnWinGetAsync("9.9.9");

        // THEN
        Assert.False(result);
    }
}
