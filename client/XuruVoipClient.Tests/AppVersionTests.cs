using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class AppVersionTests
{
    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3.4", "1.2.3.4")]
    [InlineData("1.2.3.0", "1.2.3")]
    [InlineData("10.0", "10.0.0")]
    [InlineData("1.0.0-RC1", "1.0.0-RC1")]
    [InlineData("v1.0.0-beta.2+abc123", "1.0.0-beta.2")]
    [InlineData("1.0.0+build.5", "1.0.0")]
    public void TryParse_ValidVersions(string input, string expected)
    {
        Assert.True(AppVersion.TryParse(input, out var version));
        Assert.Equal(expected, version!.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("dev")]
    [InlineData("abc")]
    [InlineData("1..2")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-beta..1")]
    [InlineData("1.2.x")]
    [InlineData("-1.2.3")]
    [InlineData("1.2.3-be_ta")]
    public void TryParse_InvalidVersions(string? input)
    {
        Assert.False(AppVersion.TryParse(input, out _));
    }

    [Fact]
    public void CompareTo_FollowsSemVerPrecedence()
    {
        // Ordered list taken from the semantic versioning 2.0.0 specification, section 11
        string[] ordered =
        {
            "1.0.0-alpha",
            "1.0.0-alpha.1",
            "1.0.0-alpha.beta",
            "1.0.0-beta",
            "1.0.0-beta.2",
            "1.0.0-beta.11",
            "1.0.0-rc.1",
            "1.0.0",
            "1.0.1-RC1",
            "1.0.1",
            "1.1.0",
            "2.0.0",
        };

        for (int i = 0; i < ordered.Length; i++)
        {
            for (int j = 0; j < ordered.Length; j++)
            {
                Assert.True(AppVersion.TryParse(ordered[i], out var a));
                Assert.True(AppVersion.TryParse(ordered[j], out var b));
                int expected = i.CompareTo(j);
                Assert.True(expected == a!.CompareTo(b), $"Compare({ordered[i]}, {ordered[j]}) expected {expected}");
            }
        }
    }

    [Fact]
    public void Prerelease_IsNeverNewerThanFinalRelease()
    {
        Assert.True(AppVersion.TryParse("1.0.0-RC1", out var rc));
        Assert.True(AppVersion.TryParse("1.0.0", out var final));
        Assert.True(rc!.IsPrerelease);
        Assert.True(rc.CompareTo(final) < 0);
        Assert.True(final!.CompareTo(rc) > 0);
    }

    [Theory]
    [InlineData("0.0.0-dev", true)]
    [InlineData("0.0.0-DEV", true)]
    [InlineData("0.0.0", false)]
    [InlineData("1.0.0-dev", false)]
    public void IsDevBuild_OnlyForDefaultLocalVersion(string input, bool expected)
    {
        Assert.True(AppVersion.TryParse(input, out var version));
        Assert.Equal(expected, version!.IsDevBuild);
    }
}
