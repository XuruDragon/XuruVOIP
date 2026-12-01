using Xunit;
using XuruVoipClient.Controllers;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public sealed class PositionTrackingControllerTests : IDisposable
{
    private readonly ConfigService _config = new();
    private readonly OcrService _ocr = new();
    private readonly GameDetectionService _gameDetector = new();
    private readonly RecordingPositionSender _sender = new();
    private readonly ManualUiTimer _ocrTimer = new();
    private readonly ManualUiTimer _staleTimer = new();
    private bool _connected = true;
    private DateTime _now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly PositionTrackingController _controller;

    public PositionTrackingControllerTests()
    {
        _config.Config.UseGrtpr = true;
        _config.Config.UseGameLogConfirmation = true;
        _controller = new PositionTrackingController(
            _config, _ocr, _gameDetector, _sender, new InlineUiDispatcher(),
            _ocrTimer, _staleTimer, () => _connected, () => _now);
    }

    public void Dispose()
    {
        _gameDetector.Dispose();
        _ocr.Dispose();
    }

    private static PlayerPosition Pos(double x, double y, double z, string zone = "Area18") =>
        new() { X = x, Y = y, Z = z, Zone = zone };

    [Fact]
    public async Task FirstPosition_ShouldBeSentAndDisplayedAsFirst()
    {
        var displayed = new List<(string Zone, bool First)>();
        int zoneSent = 0;
        _controller.PositionDisplayed += (p, first) => displayed.Add((p.Zone, first));
        _controller.ZoneSent += () => zoneSent++;

        await _controller.ProcessNewPositionAsync(Pos(10, 20, 30));

        Assert.True(_controller.HasPosition);
        Assert.Single(_sender.Sent);
        Assert.Equal(10, _controller.LastSentPos.X);
        Assert.Equal(new[] { ("Area18", true) }, displayed);
        Assert.Equal(1, zoneSent);
    }

    [Fact]
    public async Task SmallMovement_ShouldNotBeSent_ButLargerMovementShould()
    {
        await _controller.ProcessNewPositionAsync(Pos(10, 20, 30));

        await _controller.ProcessNewPositionAsync(Pos(10.5, 20.9, 29.1));
        Assert.Single(_sender.Sent);
        Assert.Equal(10, _controller.LastSentPos.X);

        await _controller.ProcessNewPositionAsync(Pos(11.5, 20, 30));
        Assert.Equal(2, _sender.Sent.Count);
        Assert.Equal(11.5, _controller.LastSentPos.X);
    }

    [Fact]
    public async Task ZoneChange_ShouldBeSentEvenWithoutMovement()
    {
        int zoneSent = 0;
        _controller.ZoneSent += () => zoneSent++;
        await _controller.ProcessNewPositionAsync(Pos(10, 20, 30, "Area18"));

        await _controller.ProcessNewPositionAsync(Pos(10, 20, 30, "Lorville"));

        Assert.Equal(2, _sender.Sent.Count);
        Assert.Equal(2, zoneSent);
    }

    [Fact]
    public void HasChangedSignificantly_ShouldDetectParentFrameAndShardChanges()
    {
        var last = new PlayerPosition { X = 1, Y = 1, Z = 1, Zone = "Z", ParentZone = "P", ParentX = 5, Shard = "A" };

        Assert.False(PositionTrackingController.HasChangedSignificantly(
            new PlayerPosition { X = 1.5, Y = 1, Z = 1, Zone = "Z", ParentZone = "P", ParentX = 5.5, Shard = "A" }, last));
        Assert.True(PositionTrackingController.HasChangedSignificantly(
            new PlayerPosition { X = 1, Y = 1, Z = 1, Zone = "Z", ParentZone = "P", ParentX = 7, Shard = "A" }, last));
        Assert.True(PositionTrackingController.HasChangedSignificantly(
            new PlayerPosition { X = 1, Y = 1, Z = 1, Zone = "Z", ParentZone = "Q", ParentX = 5, Shard = "A" }, last));
        Assert.True(PositionTrackingController.HasChangedSignificantly(
            new PlayerPosition { X = 1, Y = 1, Z = 1, Zone = "Z", ParentZone = "P", ParentX = 5, Shard = "B" }, last));
    }

    [Fact]
    public async Task Disconnected_ShouldTrackButNotSend()
    {
        _connected = false;

        await _controller.ProcessNewPositionAsync(Pos(10, 20, 30));

        Assert.True(_controller.HasPosition);
        Assert.Empty(_sender.Sent);
        Assert.True(_controller.LastSentPos.IsEmpty);
    }

    [Fact]
    public async Task VehicleZone_ShouldSetContainerAndRaiseContainerChanged()
    {
        var changes = new List<(string Old, string New)>();
        _controller.ContainerChanged += (o, n) => changes.Add((o, n));

        await _controller.ProcessNewPositionAsync(Pos(1, 2, 3, "ANVL Carrack 1234"));

        var sent = Assert.Single(_sender.Sent);
        Assert.Equal("ANVL Carrack", sent.ContainerName);
        Assert.Equal("ANVL_Carrack_1234", sent.ContainerID);
        Assert.Equal(new[] { ("", "ANVL_Carrack_1234") }, changes);
    }

    [Fact]
    public async Task Heading_ShouldFollowMovementDirection()
    {
        (double X, double Y) heading = (0, 0);
        _controller.ListenerMoved += (_, hx, hy) => heading = (hx, hy);

        await _controller.ProcessNewPositionAsync(Pos(10, 10, 0));
        Assert.Equal((0.0, 1.0), heading);

        await _controller.ProcessNewPositionAsync(Pos(20, 10, 0));
        Assert.Equal(1.0, heading.X, 6);
        Assert.Equal(0.0, heading.Y, 6);
    }

    [Fact]
    public async Task Shard_ShouldBeSentOnlyWithLogConfirmation()
    {
        _controller.OnGameLogSessionChanged(new GameLogSessionSnapshot(GameLogSessionEvent.None, "pub_euw1b_1", true, false));
        await _controller.ProcessNewPositionAsync(Pos(1, 2, 3));
        Assert.Equal("pub_euw1b_1", _sender.Sent[^1].Shard);

        _config.Config.UseGameLogConfirmation = false;
        Assert.Equal("", _controller.EffectiveShard);
    }

    [Fact]
    public async Task LeftWorld_WithoutNewPosition_ShouldClearThePositionAfterTheDelay()
    {
        int cleared = 0;
        var gps = new List<string>();
        _controller.PositionCleared += () => cleared++;
        _controller.GpsEvent += gps.Add;
        await _controller.ProcessNewPositionAsync(Pos(1, 2, 3));

        _controller.OnGameLogSessionChanged(new GameLogSessionSnapshot(GameLogSessionEvent.LeftWorld, "", false, true));
        _now += StalePositionGuard.Delay - TimeSpan.FromSeconds(1);
        _controller.CheckStalePosition();
        Assert.True(_controller.HasPosition);

        _now += TimeSpan.FromSeconds(1);
        _controller.CheckStalePosition();

        Assert.False(_controller.HasPosition);
        Assert.True(_controller.LastSentPos.IsEmpty);
        Assert.Equal(1, cleared);
        Assert.Equal(1, _sender.ClearCount);
        Assert.Contains("Left the game world", gps);
    }

    [Fact]
    public async Task NewPositionAfterSessionEvent_ShouldCancelTheClear()
    {
        await _controller.ProcessNewPositionAsync(Pos(1, 2, 3));
        _controller.OnGameLogSessionChanged(new GameLogSessionSnapshot(GameLogSessionEvent.JoinedWorld, "s2", true, false));

        _now += TimeSpan.FromSeconds(2);
        await _controller.ProcessNewPositionAsync(Pos(50, 2, 3));
        _now += StalePositionGuard.Delay;
        _controller.CheckStalePosition();

        Assert.True(_controller.HasPosition);
        Assert.Equal(0, _sender.ClearCount);
    }

    [Fact]
    public async Task StaleGuard_ShouldBeIgnoredWhenLogConfirmationIsDisabled()
    {
        await _controller.ProcessNewPositionAsync(Pos(1, 2, 3));
        _controller.OnGameLogSessionChanged(new GameLogSessionSnapshot(GameLogSessionEvent.LeftWorld, "", false, true));

        _config.Config.UseGameLogConfirmation = false;
        _now += StalePositionGuard.Delay;
        _controller.CheckStalePosition();
        _config.Config.UseGameLogConfirmation = true;
        _controller.CheckStalePosition();

        Assert.True(_controller.HasPosition);
        Assert.Equal(0, _sender.ClearCount);
    }

    [Fact]
    public void Start_ShouldStartTheStaleTimer_AndGrtprSourceShouldStopOcr()
    {
        _controller.Start();
        Assert.True(_staleTimer.IsEnabled);

        _ocrTimer.Start();
        _controller.ApplyTrackingSource();
        Assert.False(_ocrTimer.IsEnabled);
    }
}
