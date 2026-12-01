using System.Text.Json;
using Xunit;
using XuruVoipClient.Controllers;
using XuruVoipClient.Models;

namespace XuruVoipClient.Tests;

public class HailControllerTests
{
    private sealed class FakeSignaling : IHailSignaling
    {
        public bool IsConnected { get; set; } = true;
        public List<string> Requests { get; } = new();
        public int Accepts { get; private set; }
        public int Declines { get; private set; }

        public Task SendHailRequestAsync(string target)
        {
            Requests.Add(target);
            return Task.CompletedTask;
        }

        public Task SendHailAcceptAsync()
        {
            Accepts++;
            return Task.CompletedTask;
        }

        public Task SendHailDeclineAsync()
        {
            Declines++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeFeedback : IHailFeedback
    {
        public List<string> Spoken { get; } = new();
        public int Connected { get; private set; }
        public int Disconnected { get; private set; }
        public void Speak(string text) => Spoken.Add(text);
        public void PlayOutgoing() { }
        public void PlayIncoming() { }
        public void PlayConnected() => Connected++;
        public void PlayDisconnected() => Disconnected++;
    }

    private readonly FakeSignaling _signaling = new();
    private readonly FakeFeedback _feedback = new();
    private readonly RemotePlayersStore _store = new(_ => false);
    private readonly List<string> _status = new();
    private PlayerPosition _local = new() { X = 0, Y = 0, Z = 0, Zone = "Stanton" };
    private readonly HailController _controller;

    public HailControllerTests()
    {
        _controller = new HailController(_signaling, _feedback, _store, () => _local);
        _controller.StatusMessage += _status.Add;
    }

    private bool Apply(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return _controller.Apply(doc.RootElement.GetProperty("type").GetString()!, doc.RootElement);
    }

    [Fact]
    public async Task Initiate_ShouldCallTheNearestPlayerInRange()
    {
        _store.SetPosition("Far", new PlayerPosition { X = 4000, Zone = "Stanton" });
        _store.SetPosition("Near", new PlayerPosition { X = 100, Zone = "Stanton" });
        _store.SetPosition("OutOfRange", new PlayerPosition { X = 6000, Zone = "Stanton" });
        _store.SetPosition("OtherZone", new PlayerPosition { X = 1, Zone = "Pyro" });

        await _controller.InitiateAsync();

        Assert.Equal(new[] { "Near" }, _signaling.Requests);
        Assert.Equal("Initiating private calling link to Near...", _status[^1]);
    }

    [Fact]
    public async Task Initiate_ShouldReportWhenNoTargetIsInRange()
    {
        _store.SetPosition("Far", new PlayerPosition { X = 5001, Zone = "Stanton" });

        await _controller.InitiateAsync();

        Assert.Empty(_signaling.Requests);
        Assert.Equal("No cockpit targets found within 5,000m.", _status[^1]);
    }

    [Fact]
    public async Task Initiate_ShouldRequireConnectionIdleStateAndLocation()
    {
        _store.SetPosition("Near", new PlayerPosition { X = 10, Zone = "Stanton" });

        _signaling.IsConnected = false;
        await _controller.InitiateAsync();
        _signaling.IsConnected = true;

        _controller.State = HailState.Connected;
        await _controller.InitiateAsync();
        _controller.State = HailState.Idle;

        _local = new PlayerPosition();
        await _controller.InitiateAsync();

        Assert.Empty(_signaling.Requests);
        Assert.Equal(3, _status.Count);
    }

    [Fact]
    public void ServerMessages_ShouldDriveTheCallState()
    {
        int stateChanges = 0;
        _controller.StateChanged += () => stateChanges++;

        Assert.True(Apply("""{"type":"hail_incoming","peer":"Bob"}"""));
        Assert.Equal(HailState.Incoming, _controller.State);
        Assert.Equal("Bob", _controller.PeerName);

        Assert.True(Apply("""{"type":"hail_connected","peer":"Bob"}"""));
        Assert.Equal(HailState.Connected, _controller.State);
        Assert.Equal(1, _feedback.Connected);

        Assert.True(Apply("""{"type":"hail_disconnected"}"""));
        Assert.Equal(HailState.Idle, _controller.State);
        Assert.Equal("", _controller.PeerName);
        Assert.Equal(1, _feedback.Disconnected);
        Assert.Equal(3, stateChanges);
        Assert.Contains("Call disconnected", _feedback.Spoken);
    }

    [Fact]
    public void HailError_ShouldReportAFriendlyReason()
    {
        Apply("""{"type":"hail_ringing","peer":"Bob"}""");

        Apply("""{"type":"hail_error","reason":"busy"}""");

        Assert.Equal(HailState.Idle, _controller.State);
        Assert.Equal("Target line is busy.", _status[^1]);
        Assert.Equal(1, _feedback.Disconnected);
    }

    [Fact]
    public async Task AcceptAndDecline_ShouldDependOnTheState()
    {
        await _controller.AcceptAsync();
        await _controller.DeclineAsync();
        Assert.Equal(0, _signaling.Accepts);
        Assert.Equal(0, _signaling.Declines);

        _controller.State = HailState.Incoming;
        await _controller.AcceptAsync();
        await _controller.DeclineAsync();
        Assert.Equal(1, _signaling.Accepts);
        Assert.Equal(1, _signaling.Declines);
    }

    [Fact]
    public void OtherMessages_ShouldNotBeHandled()
    {
        Assert.False(Apply("""{"type":"pos","name":"Bob"}"""));
    }
}
