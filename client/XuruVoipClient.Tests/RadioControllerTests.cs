using System.Text.Json;
using Xunit;
using XuruVoipClient.Controllers;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class RadioControllerTests
{
    private sealed class RecordingChannelSender : IRadioChannelSender
    {
        public List<string> Channels { get; } = new();

        public Task SetChannelAsync(string channel)
        {
            Channels.Add(channel);
            return Task.CompletedTask;
        }
    }

    private readonly RecordingChannelSender _sender = new();
    private readonly RemotePlayersStore _store = new(_ => false);
    private readonly List<string> _names = new();
    private int _channelsChanged;
    private readonly RadioController _controller;

    public RadioControllerTests()
    {
        _controller = new RadioController(new ConfigService(), _store, _sender,
            () => new PlayerPosition { Zone = "Stanton" }, () => "Me");
        _controller.ActiveChannelNameChanged += _names.Add;
        _controller.ChannelsChanged += () => _channelsChanged++;
    }

    private void Apply(string json)
    {
        using var doc = JsonDocument.Parse(json);
        _controller.Apply(doc.RootElement.GetProperty("type").GetString()!, doc.RootElement,
            name => string.Equals(name, "Me", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Welcome_ShouldLoadChannels_AndShowGeneralForAnEmptyChannel()
    {
        _controller.ApplyWelcome(new[] { "General", "Alpha" }, "");

        Assert.Equal(new[] { "General", "Alpha" }, _controller.AvailableChannels);
        Assert.Equal("", _controller.ActiveChannel);
        Assert.Equal(new[] { "General" }, _names);
        Assert.Equal(1, _channelsChanged);
    }

    [Fact]
    public async Task Cycle_ShouldWrapAround_AndNotifyTheServer()
    {
        _controller.ApplyWelcome(new[] { "General", "Alpha" }, "Alpha");

        Assert.True(await _controller.CycleAsync());

        Assert.Equal("General", _controller.ActiveChannel);
        Assert.Equal(new[] { "General" }, _sender.Channels);
    }

    [Fact]
    public async Task CycleAndChange_ShouldIgnoreUnavailableChannels()
    {
        Assert.False(await _controller.CycleAsync());

        _controller.ApplyWelcome(new[] { "General" }, "General");
        Assert.False(await _controller.ChangeAsync("Bravo"));
        Assert.True(await _controller.ChangeAsync("General"));
        Assert.Equal(new[] { "General" }, _sender.Channels);
    }

    [Fact]
    public void PlayerChannel_ShouldOnlyChangeTheActiveChannelForTheLocalPlayer()
    {
        _controller.ApplyWelcome(new[] { "General", "Alpha" }, "General");

        Apply("""{"type":"player_channel","name":"Bob","channel":"Alpha"}""");
        Assert.Equal("General", _controller.ActiveChannel);

        Apply("""{"type":"player_channel","name":"me","channel":"Alpha"}""");
        Assert.Equal("Alpha", _controller.ActiveChannel);
        Assert.Equal("Alpha", _names[^1]);
    }

    [Fact]
    public void ChannelsList_ShouldFallBackToGeneral_WhenTheActiveChannelDisappears()
    {
        _controller.ApplyWelcome(new[] { "General", "Alpha" }, "Alpha");

        Apply("""{"type":"channels_list","channels":["General","Bravo"]}""");

        Assert.Equal(new[] { "General", "Bravo" }, _controller.AvailableChannels);
        Assert.Equal("General", _controller.ActiveChannel);
    }

    [Fact]
    public async Task IntercomChannels_ShouldFollowTheContainer()
    {
        _controller.ApplyWelcome(new[] { "General" }, "General");

        _controller.UpdateIntercomChannels("", "Ship_1");
        Assert.Contains("Intercom_Ship_1", _controller.AvailableChannels);
        await _controller.ChangeAsync("Intercom_Ship_1");

        _controller.UpdateIntercomChannels("Ship_1", "");
        Assert.DoesNotContain("Intercom_Ship_1", _controller.AvailableChannels);
        Assert.Equal("General", _controller.ActiveChannel);
    }
}
