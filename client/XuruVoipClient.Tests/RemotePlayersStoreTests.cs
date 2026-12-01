using System.Text.Json;
using Xunit;
using XuruVoipClient.Controllers;

namespace XuruVoipClient.Tests;

public class RemotePlayersStoreTests
{
    private static RemotePlayersStore CreateStore(string localName = "Me") =>
        new(name => string.Equals(name, localName, StringComparison.OrdinalIgnoreCase));

    private static bool Apply(RemotePlayersStore store, string json)
    {
        using var doc = JsonDocument.Parse(json);
        string type = doc.RootElement.GetProperty("type").GetString() ?? "";
        return store.Apply(type, doc.RootElement);
    }

    [Fact]
    public void Welcome_ShouldLoadRemotePlayers_AndSkipLocalPlayer()
    {
        var store = CreateStore();

        bool handled = Apply(store, """
            {"type":"welcome","players":[
              {"name":"me","pos":{"x":1,"y":2,"z":3,"zone":"Stanton"},"helmet_on":true},
              {"name":"Bob","pos":{"x":10,"y":20,"z":30,"zone":"Hangar","shard":"EU1"},"helmet_on":true,
               "active_channel":"Alpha","is_radio_repeater":true,"language":"fr"}
            ]}
            """);

        Assert.True(handled);
        Assert.False(store.Positions.ContainsKey("me"));
        Assert.Single(store.Positions);
        var bob = store.Positions["Bob"];
        Assert.Equal(10, bob.X);
        Assert.Equal("Hangar", bob.Zone);
        Assert.Equal("EU1", bob.Shard);
        Assert.True(store.Helmets["Bob"]);
        Assert.Equal("Alpha", store.Channels["Bob"]);
        Assert.True(store.Repeaters["Bob"]);
        Assert.Equal("fr", store.Languages["Bob"]);
    }

    [Fact]
    public void Join_ShouldRecordChannelRepeaterAndLanguage()
    {
        var store = CreateStore();

        Apply(store, """{"type":"join","name":"Alice","active_channel":"General","is_radio_repeater":false,"language":"de"}""");

        Assert.Equal("General", store.Channels["Alice"]);
        Assert.False(store.Repeaters["Alice"]);
        Assert.Equal("de", store.Languages["Alice"]);
        Assert.False(store.Positions.ContainsKey("Alice"));
    }

    [Fact]
    public void PosHelmetRepeaterAndChannelMessages_ShouldUpdateThePlayer()
    {
        var store = CreateStore();

        Apply(store, """{"type":"pos","name":"Bob","pos":{"x":5,"y":6,"z":7,"zone":"Area18","parent_zone":"ArcCorp","parent_x":100}}""");
        Apply(store, """{"type":"helmet","name":"Bob","helmet_on":true}""");
        Apply(store, """{"type":"player_repeater","name":"Bob","active":true}""");
        Apply(store, """{"type":"player_channel","name":"Bob","channel":"Bravo"}""");

        var pos = store.Positions["Bob"];
        Assert.Equal(5, pos.X);
        Assert.Equal("ArcCorp", pos.ParentZone);
        Assert.Equal(100, pos.ParentX);
        Assert.True(store.Helmets["Bob"]);
        Assert.True(store.Repeaters["Bob"]);
        Assert.Equal("Bravo", store.Channels["Bob"]);
    }

    [Fact]
    public void Pos_WithNonObjectPayload_ShouldBeIgnored()
    {
        var store = CreateStore();

        Apply(store, """{"type":"pos","name":"Bob","pos":null}""");

        Assert.Empty(store.Positions);
    }

    [Fact]
    public void PositionClear_ShouldOnlyRemoveThePosition()
    {
        var store = CreateStore();
        Apply(store, """{"type":"join","name":"Bob","active_channel":"Alpha"}""");
        Apply(store, """{"type":"pos","name":"Bob","pos":{"x":1,"y":1,"z":1,"zone":"Z"}}""");

        Apply(store, """{"type":"position_clear","name":"Bob"}""");

        Assert.False(store.Positions.ContainsKey("Bob"));
        Assert.Equal("Alpha", store.Channels["Bob"]);
    }

    [Fact]
    public void Leave_ShouldForgetThePlayer_AndRaisePlayerLeft()
    {
        var store = CreateStore();
        string? left = null;
        store.PlayerLeft += name => left = name;
        Apply(store, """{"type":"welcome","players":[{"name":"Bob","pos":{"x":1,"y":1,"z":1,"zone":"Z"},"helmet_on":false,"active_channel":"A","is_radio_repeater":true,"language":"es"}]}""");

        Apply(store, """{"type":"leave","name":"Bob"}""");

        Assert.Equal("Bob", left);
        Assert.Empty(store.Positions);
        Assert.Empty(store.Helmets);
        Assert.Empty(store.Channels);
        Assert.Empty(store.Repeaters);
        Assert.Empty(store.Languages);
    }

    [Fact]
    public void UnrelatedMessage_ShouldNotBeHandled()
    {
        var store = CreateStore();

        Assert.False(Apply(store, """{"type":"hail_incoming","peer":"Bob"}"""));
        Assert.False(Apply(store, """{"type":"channels_list","channels":["General"]}"""));
    }
}
