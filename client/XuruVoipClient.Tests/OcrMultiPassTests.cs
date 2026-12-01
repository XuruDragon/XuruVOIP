using XuruVoipClient.Services;
using Xunit;

namespace XuruVoipClient.Tests;

/// <summary>
/// OCR outputs observed on Star Citizen 4.10.3 screenshots, used to check value validation and pass scoring.
/// </summary>
public class OcrMultiPassTests
{
    // Hangar, threshold 150: garbled units and a misread digit in the planet line
    private const string HangarBadPass =
        "Zone: Hangar LargeTop Areal8 963781205494 Pos: 0.60nm 5.04m -69.76mn\n\n" +
        "Zone: OOC Stanton 3 ArcCorp Pos: -7458.1512km -102.6847km -264.09C08km\n" +
        "Zone: SolarSystem 9268212865610 Pos: 18587337.2449km -22152597.377likm -264.0908km\n" +
        "Zone: Root Pos: 18587337.2449km -22152597.377likm -264.0908km";

    // Hangar, threshold 130: clean
    private const string HangarGoodPass =
        "Zone: Hangar LargeTop Areal8 963781105494 Pos: 0.60m 5.04m -69.76m\n" +
        "Zone: OOC Stanton 3 ArcCorp Pos: -748.1512km -102.6847km -264.0908km\n" +
        "Zone: SolarSystem 926821865610 Pos: 18587337.2449km -22152597.3771km -264.0908km\n" +
        "Zone: Root Pos: 18587337.2449km -22152597.3771km -264.0908km";

    // Ship in a hangar, threshold 130: five zone lines
    private const string ShipGoodPass =
        "Zone: MISC Starfarer 965421289674 Pos: -2.74m 0.90m -6.14m\n" +
        "Zone: Hangar LargeFront RestStop 965105541991 Pos: 3.28m -103.29m 10.60m\n" +
        "Zone: OOC Stanton 3 ArcCorp Pos: -771.0092km -318.7677km -359.2538km\n" +
        "Zone: SolarSystem 926821865610 Pos: 18587744.1494km -22152747.4396km -359.2538km\n" +
        "Zone: Root Pos: 18587744.1494km -22152747.4396km -359.2538km";

    [Fact]
    public void ParseOverlayLines_ShouldResolveGarbledUnitsFromTheNumberOfDecimals()
    {
        var lines = OcrService.ParseOverlayLines("Zone: MISC Starfarer 1 Pos: 0.60nm -6.14n -359.2538kn");

        Assert.Single(lines);
        Assert.Equal(0.60, lines[0].X, 3);
        Assert.Equal(-6.14, lines[0].Y, 3);
        Assert.Equal(-359253.8, lines[0].Z, 1);
    }

    [Fact]
    public void ParseOverlayLines_ShouldRejectValuesGluedToOtherCharacters()
    {
        // "-264.09C08km" must not be read as 8 km
        Assert.Empty(OcrService.ParseOverlayLines("Zone: OOC Stanton 3 ArcCorp Pos: -748.1512km -102.6847km -264.09C08km"));
    }

    [Fact]
    public void Evaluate_ShouldNotTrustAPassWhoseSystemAndRootLinesDisagree()
    {
        var bad = OcrService.Evaluate(HangarBadPass);
        var good = OcrService.Evaluate(HangarGoodPass);

        Assert.False(bad.Confident);
        Assert.True(good.Confident);
        Assert.True(good.Score > bad.Score);
        Assert.Equal("hangar_largetop_areal8_963781105494", good.Position!.Zone);
        Assert.Equal("ooc_stanton_3_arccorp", good.Position.ParentZone);
        Assert.Equal(-748151.2, good.Position.ParentX, 1);
    }

    [Fact]
    public void Evaluate_ShouldSelectTheShipZoneWithThePlanetAsParent()
    {
        var reading = OcrService.Evaluate(ShipGoodPass);

        Assert.True(reading.Confident);
        Assert.Equal("misc_starfarer_965421289674", reading.Position!.Zone);
        Assert.Equal(-2.74, reading.Position.X, 3);
        Assert.Equal("ooc_stanton_3_arccorp", reading.Position.ParentZone);
    }

    [Fact]
    public void ThresholdOrder_ShouldTryThePreferredThresholdFirstWithoutDuplicates()
    {
        var order = new System.Collections.Generic.List<int>(OcrService.ThresholdOrder(130));

        Assert.Equal(130, order[0]);
        Assert.Equal(order.Count, new System.Collections.Generic.HashSet<int>(order).Count);
        Assert.Equal(OcrService.CandidateThresholds.Length, order.Count);
    }
}
