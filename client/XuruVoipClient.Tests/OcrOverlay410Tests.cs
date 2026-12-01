using XuruVoipClient.Models;
using XuruVoipClient.Services;
using Xunit;

namespace XuruVoipClient.Tests;

/// <summary>
/// Parsing of the Star Citizen 4.10 r_DisplayInfo overlay, including OCR output observed on a real capture.
/// </summary>
public class OcrOverlay410Tests
{
    // Overlay text of Star Citizen 4.10.3 (four zone lines, innermost first)
    private const string Overlay410 =
        "Zone: oc_a18_sp_int Pos: 4.74m -18.77m 0.98m\n" +
        "Zone: OOC_Stanton_3_ArcCorp Pos: -748.2729km -103.6444km -263.8196km\n" +
        "Zone: SolarSystem_926721998392 Pos: 18587500.4983km -22152654.2664km -263.8196km\n" +
        "Zone: Root Pos: 18587500.4983km -22152654.2664km -263.8196km";

    // Tesseract output on a 4.10.3 screenshot after preprocessing (spaces, glued values, "KM")
    private const string OcrOutput410 =
        "Zone: oc al18 sp int Pos: 4.74m -18.77m 0.98m\n\n" +
        "Zone: OOC Stanton 3 ArcCorp Pos: -748.2729km--103.6444km -263.8196km\n\n" +
        "Zone: SolarSystem 926721998392 Pos: 18587500.4983km -22152654.2664km -263.8196km\n" +
        "Zone: Root Pos: 18587500. 4983KM - 29452654. 2664km -263.8196km";

    [Fact]
    public void ParseOverlayLines_ShouldReadAllFourZonesOf410Overlay()
    {
        var lines = OcrService.ParseOverlayLines(Overlay410);

        Assert.Equal(4, lines.Count);
        Assert.Equal("oc_a18_sp_int", lines[0].Zone);
        Assert.Equal(4.74, lines[0].X, 3);
        Assert.Equal(-18.77, lines[0].Y, 3);
        Assert.Equal(0.98, lines[0].Z, 3);
        Assert.Equal("ooc_stanton_3_arccorp", lines[1].Zone);
        Assert.Equal(-748272.9, lines[1].X, 1);
        Assert.Equal(-103644.4, lines[1].Y, 1);
        Assert.Equal(-263819.6, lines[1].Z, 1);
        Assert.Equal("root", lines[3].Zone);
    }

    [Fact]
    public void ParseOverlayLines_ShouldTolerateObservedOcrErrors()
    {
        var lines = OcrService.ParseOverlayLines(OcrOutput410);

        Assert.Equal(4, lines.Count);
        Assert.Equal("ooc_stanton_3_arccorp", lines[1].Zone);
        Assert.Equal(-748272.9, lines[1].X, 1);
        Assert.Equal(-103644.4, lines[1].Y, 1);
        Assert.Equal(18587500498.3, lines[3].X, 1);
        Assert.Equal(-29452654266.4, lines[3].Y, 1);
    }

    [Theory]
    [InlineData("oc_a18_sp_int", "oc_a18_sp_int")]
    [InlineData("oc a18 sp int", "oc_a18_sp_int")]
    [InlineData("  OOC Stanton_3  ArcCorp ", "ooc_stanton_3_arccorp")]
    [InlineData("Root-", "root")]
    public void NormalizeZone_ShouldGiveTheSameNameForUnderscoresAndSpaces(string raw, string expected)
    {
        Assert.Equal(expected, OcrService.NormalizeZone(raw));
    }

    [Fact]
    public void ParseOverlayLines_ShouldNotCutZoneNamesContainingPos()
    {
        var lines = OcrService.ParseOverlayLines("Zone: Outpost_Hangar_02 Pos: 1.0m 2.0m 3.0m");

        Assert.Single(lines);
        Assert.Equal("outpost_hangar_02", lines[0].Zone);
    }

    [Fact]
    public void ParseOverlayLines_ShouldSkipLinesWithFewerThanThreeCoordinates()
    {
        Assert.Empty(OcrService.ParseOverlayLines("Zone: area18 Pos: 1.0m 2.0m"));
        Assert.Empty(OcrService.ParseOverlayLines("FPS 59.8 - 16.7ms"));
    }

    [Fact]
    public void TryParse_ShouldPickTheLocalZoneOf410Overlay()
    {
        var service = new OcrService();
        var method = typeof(OcrService).GetMethod("TryParse",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        var pos = (PlayerPosition?)method.Invoke(service, new object[] { Overlay410 });

        Assert.NotNull(pos);
        Assert.Equal("oc_a18_sp_int", pos!.Zone);
    }
}

public class PositionSourceMigrationTests
{
    [Fact]
    public void MigratePositionSource_ShouldSwitchExistingGameLogUsersToOcrOnce()
    {
        var config = new XuruVoipClient.Models.AppConfig { UseGrtpr = true, PositionSourceMigrated410 = false };

        Assert.True(ConfigService.MigratePositionSource(config));
        Assert.False(config.UseGrtpr);
        Assert.True(config.PositionSourceMigrated410);

        // A user who selects the Game.log reader again afterwards keeps it
        config.UseGrtpr = true;
        Assert.False(ConfigService.MigratePositionSource(config));
        Assert.True(config.UseGrtpr);
    }

    [Fact]
    public void AppConfig_ShouldDefaultToOcr()
    {
        Assert.False(new XuruVoipClient.Models.AppConfig().UseGrtpr);
    }
}

public class OcrRegionTests
{
    [Fact]
    public void ResolveRegion_ShouldAnchorTheDefaultRegionToTheRightEdge()
    {
        var region = OcrService.ResolveRegion(OcrService.DefaultRegion, 2560);

        Assert.Equal(1660, region.X);
        Assert.Equal(0, region.Y);
        Assert.Equal(900, region.Width);
        Assert.Equal(200, region.Height);
    }

    [Fact]
    public void ResolveRegion_ShouldKeepAPickedRegion()
    {
        var picked = new System.Windows.Rect(1700, 0, 860, 120);

        Assert.Equal(picked, OcrService.ResolveRegion(picked, 2560));
    }
}
