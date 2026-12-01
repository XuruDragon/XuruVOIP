using System.Text.Json;
using XuruVoipClient.Models;
using XuruVoipClient.Services;
using Xunit;

namespace XuruVoipClient.Tests;

/// <summary>Client copy of the server proximity rule, used by the radar, the companion map and call targets.</summary>
public class ProximityFrameTests
{
    private static PlayerPosition Pos(string zone, double x, string parent = "", double px = 0, string shard = "") =>
        new() { Zone = zone, X = x, ParentZone = parent, ParentX = px, Shard = shard };

    [Fact]
    public void TryGetOffset_ShouldUseLocalCoordinatesInTheSameZone()
    {
        Assert.True(ProximityFrame.TryGetOffset(Pos("hangar", 5), Pos("HANGAR", 2), out double dx, out _, out _));
        Assert.Equal(3, dx);
    }

    [Fact]
    public void TryGetOffset_ShouldUseTheParentFrameAcrossZones()
    {
        // Player in a ship parked in a hangar, listener on the hangar floor
        var ship = Pos("misc_starfarer_1", -2.74, "ooc_stanton_3_arccorp", -771009.2);
        var hangar = Pos("hangar_largefront_1", 3.28, "ooc_stanton_3_arccorp", -771015.0);

        Assert.True(ProximityFrame.TryGetOffset(ship, hangar, out double dx, out _, out _));
        Assert.Equal(5.8, dx, 1);
    }

    [Fact]
    public void TryGetOffset_ShouldRejectDifferentZonesWithoutASharedParent()
    {
        Assert.False(ProximityFrame.TryGetOffset(Pos("a", 0), Pos("b", 0), out _, out _, out _));
        Assert.False(ProximityFrame.TryGetOffset(Pos("a", 0, "ooc_1"), Pos("b", 0, "ooc_2"), out _, out _, out _));
    }

    [Fact]
    public void TryGetOffset_ShouldRejectDifferentKnownShardsOnly()
    {
        Assert.False(ProximityFrame.TryGetOffset(Pos("a", 0, shard: "s1"), Pos("a", 0, shard: "s2"), out _, out _, out _));
        Assert.True(ProximityFrame.TryGetOffset(Pos("a", 0, shard: "s1"), Pos("a", 0), out _, out _, out _));
        Assert.True(ProximityFrame.TryGetOffset(Pos("a", 0, shard: "s1"), Pos("a", 0, shard: "s1"), out _, out _, out _));
    }

    [Fact]
    public void ParseServerPosition_ShouldReadParentFrameAndShard()
    {
        using var doc = JsonDocument.Parse(
            "{\"x\":1,\"y\":2,\"z\":3,\"zone\":\"hangar\",\"parent_zone\":\"ooc_stanton_3_arccorp\"," +
            "\"parent_x\":-748151.2,\"parent_y\":-102684.7,\"parent_z\":-264090.8,\"shard\":\"pub_euw1b_13165946_400\"}");

        var p = ProximityFrame.ParseServerPosition(doc.RootElement);

        Assert.Equal("hangar", p.Zone);
        Assert.Equal("ooc_stanton_3_arccorp", p.ParentZone);
        Assert.Equal(-748151.2, p.ParentX, 1);
        Assert.Equal("pub_euw1b_13165946_400", p.Shard);
    }

    [Fact]
    public void ParseServerPosition_ShouldTolerateMissingOptionalFields()
    {
        using var doc = JsonDocument.Parse("{\"x\":1,\"y\":2,\"z\":3,\"zone\":\"hangar\"}");

        var p = ProximityFrame.ParseServerPosition(doc.RootElement);

        Assert.False(p.HasParent);
        Assert.Equal("", p.Shard);
    }
}
