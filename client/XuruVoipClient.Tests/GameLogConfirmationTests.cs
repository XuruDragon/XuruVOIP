using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using XuruVoipClient.Models;
using XuruVoipClient.Services;
using Xunit;

namespace XuruVoipClient.Tests;

/// <summary>Game.log session tracking (shard, join, leave) with lines of a real Star Citizen 4.10.3 Game.log.</summary>
public class GameLogSessionTrackerTests
{
    internal const string Shard = "pub_euw1b_13165946_420";

    internal const string JoinPuCig =
        "<2026-11-30T12:50:00.958Z> [+] [CIG] {Join PU} [0] id[dbc09ef9-a90d-4d97-a68f-3cc7393ed83c] status[1] port[64381]";

    internal const string JoinPu =
        "<2026-11-30T12:50:00.958Z> [Notice] <Join PU> address[34.156.96.28] port[64381] shard[pub_euw1b_13165946_420] locationId[562954248454145] [Team_GameServices][GIM][Matchmaking]";

    internal const string FrontendDisconnectReplicant =
        "<2026-11-30T12:50:00.992Z> [Notice] <Channel Disconnected> cause=30010 reason=\"Nub destroyed\" frame=4095 isRemote=0 viewState=eCVS_InGame map=\"megamap\" gamerules=\"SC_Frontend\" hostType=\"Replicant\" remoteAddr=<local>:12300 localAddr=<local>:16 connection={1, 0} session=dc1efbafe8f66050cec034a00b168336 node_id=00000000-0000-0000-0000-000000045a95 nickname=\"Pilot\" playerGEID=1 uptime_secs=128.146652 [Team_Network][Network][Gateway][Disconnection]";

    internal const string FrontendDisconnectClient =
        "<2026-11-30T12:50:00.992Z> [Notice] <Channel Disconnected> cause=30010 reason=\"Nub destroyed\" frame=4095 isRemote=0 viewState=eCVS_InGame map=\"megamap\" gamerules=\"SC_Frontend\" hostType=\"GameClient\" remoteAddr=<local>:16 localAddr=<local>:12300 connection={2, 0} session=dc1efbafe8f66050cec034a00b168336 node_id=00000000-0000-0000-0000-000000045a95 nickname=\"Pilot\" playerGEID=1 uptime_secs=128.145432 [Team_Network][Network][Gateway][Disconnection]";

    internal const string ChannelCreated =
        "<2026-11-30T12:50:00.998Z> [Notice] <Channel Created> map=\"megamap\" gamerules=\"SC_Frontend\" hostType=\"Replicant\" remoteAddr=34.156.96.28:64381 localAddr=0.0.0.0:65064 connection={3, 0} session=dc1efbafe8f66050cec034a00b168336 [Team_Network][Network][Gateway]";

    internal const string UpdateShard =
        "<2026-11-30T12:50:03.269Z> [Notice] <Update Shard Id> New Shard Id: pub_euw1b_13165946_420. Old Shard Id [Team_OnlineTech][Telemetry][Services]";

    internal const string PuDisconnect =
        "<2026-11-30T12:57:19.489Z> [Notice] <Channel Disconnected> cause=30016 reason=\"Remote Disconnect - Player requested disconnect\" frame=25824 isRemote=1 viewState=eCVS_InGame map=\"megamap\" gamerules=\"SC_Default\" hostType=\"Replicant\" remoteAddr=34.156.96.28:64381 localAddr=0.0.0.0:65064 connection={3, 0} session=dc1efbafe8f66050cec034a00b168336 [Team_Network][Network][Gateway][Disconnection]";

    internal const string SystemQuit =
        "<2026-11-30T12:57:19.498Z> [Notice] <SystemQuit> CSystem::Quit invoked with - cause=30016, reason=Quit via console command, exitCode=0, thread id=2240, main thread id=2240 [Team_Unknown][System]";

    [Fact]
    public void JoinPu_ShouldSetShardAndEnterTheWorld()
    {
        var tracker = new GameLogSessionTracker();

        Assert.Equal(GameLogSessionEvent.None, tracker.ProcessLine(JoinPuCig));
        Assert.Equal(GameLogSessionEvent.JoinedWorld, tracker.ProcessLine(JoinPu));

        Assert.Equal(Shard, tracker.Shard);
        Assert.True(tracker.InWorld);
        Assert.False(tracker.SessionEnded);
    }

    [Fact]
    public void FrontendNubDestroyed_ShouldNotLeaveTheWorld()
    {
        var tracker = new GameLogSessionTracker();
        tracker.ProcessLine(JoinPu);

        Assert.Equal(GameLogSessionEvent.None, tracker.ProcessLine(FrontendDisconnectReplicant));
        Assert.Equal(GameLogSessionEvent.None, tracker.ProcessLine(FrontendDisconnectClient));
        Assert.Equal(GameLogSessionEvent.None, tracker.ProcessLine(ChannelCreated));

        Assert.True(tracker.InWorld);
        Assert.Equal(Shard, tracker.Shard);
    }

    [Fact]
    public void UpdateShardId_WithTheSameShard_ShouldReportNothing()
    {
        var tracker = new GameLogSessionTracker();
        tracker.ProcessLine(JoinPu);

        Assert.Equal(GameLogSessionEvent.None, tracker.ProcessLine(UpdateShard));
        Assert.Equal(Shard, tracker.Shard);
    }

    [Fact]
    public void UpdateShardId_ShouldReadTheShardWithoutTheTrailingDot()
    {
        var tracker = new GameLogSessionTracker();

        Assert.Equal(GameLogSessionEvent.ShardChanged, tracker.ProcessLine(UpdateShard));
        Assert.Equal(Shard, tracker.Shard);
        Assert.True(tracker.InWorld);

        Assert.Equal(GameLogSessionEvent.ShardChanged,
            tracker.ProcessLine(UpdateShard.Replace("_420.", "_421.")));
        Assert.Equal("pub_euw1b_13165946_421", tracker.Shard);
    }

    [Fact]
    public void PuChannelDisconnect_ShouldLeaveTheWorldAndForgetTheShard()
    {
        var tracker = new GameLogSessionTracker();
        tracker.ProcessLine(JoinPu);

        Assert.Equal(GameLogSessionEvent.LeftWorld, tracker.ProcessLine(PuDisconnect));
        Assert.False(tracker.InWorld);
        Assert.True(tracker.SessionEnded);
        Assert.Equal("", tracker.Shard);

        // The quit that follows reports nothing more
        Assert.Equal(GameLogSessionEvent.None, tracker.ProcessLine(SystemQuit));
    }

    [Fact]
    public void SystemQuit_ShouldLeaveTheWorld()
    {
        var tracker = new GameLogSessionTracker();
        tracker.ProcessLine(JoinPu);

        Assert.Equal(GameLogSessionEvent.LeftWorld, tracker.ProcessLine(SystemQuit));
        Assert.False(tracker.InWorld);
    }

    [Fact]
    public void LeaveLines_OutsideTheWorld_ShouldReportNothing()
    {
        var tracker = new GameLogSessionTracker();

        Assert.Equal(GameLogSessionEvent.None, tracker.ProcessLine(PuDisconnect));
        Assert.Equal(GameLogSessionEvent.None, tracker.ProcessLine(SystemQuit));
        Assert.False(tracker.SessionEnded);
    }

    [Theory]
    [InlineData(FrontendDisconnectReplicant, false)]
    [InlineData(FrontendDisconnectClient, false)]
    [InlineData(PuDisconnect, true)]
    public void IsWorldChannel_ShouldOnlyAcceptThePuChannel(string line, bool expected)
    {
        Assert.Equal(expected, GameLogSessionTracker.IsWorldChannel(line));
    }

    [Fact]
    public void IsWorldChannel_ShouldAcceptARemoteChannelWithOtherGameRules()
    {
        Assert.True(GameLogSessionTracker.IsWorldChannel(
            "<Channel Disconnected> cause=1 gamerules=\"SC_Frontend\" remoteAddr=34.156.96.28:64381 localAddr=0.0.0.0:1"));
    }

    [Fact]
    public void Recover_ShouldKeepTheLatestSession()
    {
        var tracker = new GameLogSessionTracker();

        tracker.Recover(new[] { JoinPuCig, JoinPu, FrontendDisconnectReplicant, FrontendDisconnectClient, ChannelCreated, UpdateShard });
        Assert.Equal(Shard, tracker.Shard);
        Assert.True(tracker.InWorld);
        Assert.False(tracker.SessionEnded);

        tracker.Recover(new[] { JoinPu, UpdateShard, PuDisconnect, SystemQuit });
        Assert.Equal("", tracker.Shard);
        Assert.False(tracker.InWorld);
        Assert.True(tracker.SessionEnded);

        // A new join after an ended session starts a new one
        tracker.Recover(new[] { JoinPu, PuDisconnect, SystemQuit, JoinPu.Replace("_420", "_777") });
        Assert.Equal("pub_euw1b_13165946_777", tracker.Shard);
        Assert.True(tracker.InWorld);
        Assert.False(tracker.SessionEnded);
    }

    [Fact]
    public void Snapshot_ShouldCarryTheState()
    {
        var tracker = new GameLogSessionTracker();
        tracker.ProcessLine(JoinPu);

        var snapshot = tracker.Snapshot(GameLogSessionEvent.JoinedWorld);

        Assert.Equal(new GameLogSessionSnapshot(GameLogSessionEvent.JoinedWorld, Shard, true, false), snapshot);
    }

    internal const string ExpectIncomingConnection =
        "<2026-12-01T13:39:18.586Z> [Notice] <Expect Incoming Connection> session=dc1efbafe8f66050cec034a00b168336 node_id=00000000-0000-0000-0000-000000045a95 nickname=\"XuruDragon\" playerGEID=204772142901 [Team_Network][Network][Gateway]";

    internal const string LegacyLoginResponse =
        "<2026-12-01T13:39:16.342Z> [Notice] <Legacy login response> [CIG-net] User Login Success - Handle[XuruDragon] - Time[251107033] [Team_GameServices][Login]";

    [Theory]
    [InlineData(ExpectIncomingConnection)]
    [InlineData(LegacyLoginResponse)]
    public void NicknameLines_ShouldSetTheLocalNicknameWithoutReportingAnEvent(string line)
    {
        var tracker = new GameLogSessionTracker();

        Assert.Equal(GameLogSessionEvent.None, tracker.ProcessLine(line));
        Assert.Equal("XuruDragon", tracker.LocalNickname);
        Assert.False(tracker.InWorld);
    }

    [Fact]
    public void LocalNickname_ShouldSurviveLeavingTheWorldButNotAReset()
    {
        var tracker = new GameLogSessionTracker();
        tracker.Recover(new[] { LegacyLoginResponse, JoinPu, PuDisconnect });
        Assert.Equal("XuruDragon", tracker.LocalNickname);

        tracker.Reset();
        Assert.Equal("", tracker.LocalNickname);
    }

    [Fact]
    public void DisconnectLines_ShouldNotChangeTheLocalNickname()
    {
        var tracker = new GameLogSessionTracker();
        tracker.ProcessLine(ExpectIncomingConnection);

        tracker.ProcessLine(FrontendDisconnectReplicant);

        Assert.Equal("XuruDragon", tracker.LocalNickname);
    }
}

public class GameLogBacklogTests
{
    private static MemoryStream Log(params string[] lines) =>
        new(Encoding.UTF8.GetBytes(string.Join("\r\n", lines) + "\r\n"));

    [Fact]
    public void ReadBacklogLines_ShouldReadTheWholeSmallLog()
    {
        using var stream = Log(GameLogSessionTrackerTests.JoinPu, GameLogSessionTrackerTests.UpdateShard);

        var lines = GameDetectionService.ReadBacklogLines(stream, GameDetectionService.SessionBacklogBytes).ToList();

        Assert.Equal(new[] { GameLogSessionTrackerTests.JoinPu, GameLogSessionTrackerTests.UpdateShard }, lines);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public void ReadBacklogLines_ShouldDropThePartialFirstLineOfABoundedScan()
    {
        string filler = new('x', 5000);
        using var stream = Log(filler, GameLogSessionTrackerTests.JoinPu);
        long max = Encoding.UTF8.GetByteCount(GameLogSessionTrackerTests.JoinPu) + 2 + 100;

        var lines = GameDetectionService.ReadBacklogLines(stream, max).ToList();

        Assert.Equal(new[] { GameLogSessionTrackerTests.JoinPu }, lines);
    }

    [Fact]
    public void Recover_FromABacklog_ShouldFindTheShardOfAClientStartedAfterJoining()
    {
        using var stream = Log(
            GameLogSessionTrackerTests.JoinPuCig,
            GameLogSessionTrackerTests.JoinPu,
            GameLogSessionTrackerTests.FrontendDisconnectReplicant,
            GameLogSessionTrackerTests.FrontendDisconnectClient,
            GameLogSessionTrackerTests.UpdateShard,
            "<2026-11-30T12:51:00.000Z> [Notice] <AttachmentReceived> Player[Pilot] Attachment[helmet_01] Status[persistent] Port[Armor_Helmet]");
        var tracker = new GameLogSessionTracker();

        tracker.Recover(GameDetectionService.ReadBacklogLines(stream, GameDetectionService.SessionBacklogBytes));

        Assert.Equal(GameLogSessionTrackerTests.Shard, tracker.Shard);
        Assert.True(tracker.InWorld);
    }
}

public class StalePositionGuardTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 12, 57, 19, DateTimeKind.Utc);

    [Fact]
    public void Delay_ShouldBeTenSeconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(10), StalePositionGuard.Delay);
    }

    [Fact]
    public void ShouldClear_WhenNoPositionFollowsTheEvent()
    {
        var guard = new StalePositionGuard();
        guard.Arm(T0);

        Assert.True(guard.IsArmed);
        Assert.False(guard.ShouldClear(T0.AddSeconds(9.9)));
        Assert.True(guard.ShouldClear(T0.AddSeconds(10)));
        // Reported once
        Assert.False(guard.ShouldClear(T0.AddSeconds(11)));
        Assert.False(guard.IsArmed);
    }

    [Fact]
    public void PositionCapturedAfterTheEvent_ShouldCancelTheClear()
    {
        var guard = new StalePositionGuard();
        guard.Arm(T0);

        guard.OnPosition(T0.AddSeconds(3));

        Assert.False(guard.IsArmed);
        Assert.False(guard.ShouldClear(T0.AddSeconds(20)));
    }

    [Fact]
    public void PositionCapturedBeforeTheEvent_ShouldNotCancelTheClear()
    {
        var guard = new StalePositionGuard();
        guard.Arm(T0);

        guard.OnPosition(T0.AddMilliseconds(-200));

        Assert.True(guard.ShouldClear(T0.AddSeconds(10)));
    }

    [Fact]
    public void ANewEvent_ShouldRestartTheDelay()
    {
        var guard = new StalePositionGuard();
        guard.Arm(T0);
        guard.Arm(T0.AddSeconds(8));

        Assert.False(guard.ShouldClear(T0.AddSeconds(12)));
        Assert.True(guard.ShouldClear(T0.AddSeconds(18)));
    }

    [Fact]
    public void Disarm_ShouldCancelTheClear()
    {
        var guard = new StalePositionGuard();
        guard.Arm(T0);
        guard.Disarm();

        Assert.False(guard.ShouldClear(T0.AddSeconds(30)));
    }

    [Fact]
    public void ShouldClear_WithoutEvent_ShouldBeFalse()
    {
        Assert.False(new StalePositionGuard().ShouldClear(T0));
    }
}

public class ZoneHierarchyTests
{
    private const string Overlay410 =
        "Zone: oc_a18_sp_int Pos: 4.74m -18.77m 0.98m\n" +
        "Zone: OOC_Stanton_3_ArcCorp Pos: -748.2729km -103.6444km -263.8196km\n" +
        "Zone: SolarSystem_926721998392 Pos: 18587500.4983km -22152654.2664km -263.8196km\n" +
        "Zone: Root Pos: 18587500.4983km -22152654.2664km -263.8196km";

    [Fact]
    public void SelectPosition_ShouldUseThePlanetFrameAsParentOf410Overlay()
    {
        var pos = OcrService.SelectPosition(OcrService.ParseOverlayLines(Overlay410));

        Assert.NotNull(pos);
        Assert.Equal("oc_a18_sp_int", pos!.Zone);
        Assert.Equal(4.74, pos.X, 3);
        Assert.True(pos.HasParent);
        Assert.Equal("ooc_stanton_3_arccorp", pos.ParentZone);
        Assert.Equal(-748272.9, pos.ParentX, 1);
        Assert.Equal(-103644.4, pos.ParentY, 1);
        Assert.Equal(-263819.6, pos.ParentZ, 1);
    }

    [Fact]
    public void SelectPosition_ShouldFallBackToTheSolarSystemFrame()
    {
        const string overlay =
            "Zone: Hangar_XLTop_Area18 Pos: 1.00m 2.00m 3.00m\n" +
            "Zone: SolarSystem_926721998392 Pos: 10.0km 20.0km 30.0km\n" +
            "Zone: Root Pos: 10.0km 20.0km 30.0km";

        var pos = OcrService.SelectPosition(OcrService.ParseOverlayLines(overlay));

        Assert.Equal("hangar_xltop_area18", pos!.Zone);
        Assert.Equal("solarsystem_926721998392", pos.ParentZone);
        Assert.Equal(10000, pos.ParentX, 3);
        Assert.Equal(20000, pos.ParentY, 3);
        Assert.Equal(30000, pos.ParentZ, 3);
    }

    [Fact]
    public void SelectPosition_ShouldUseTheSolarSystemAsParentOfAPlanetFrame()
    {
        const string overlay =
            "Zone: OOC_Stanton_3_ArcCorp Pos: -748.2729km -103.6444km -263.8196km\n" +
            "Zone: SolarSystem_926721998392 Pos: 18587500.4983km -22152654.2664km -263.8196km\n" +
            "Zone: Root Pos: 18587500.4983km -22152654.2664km -263.8196km";

        var pos = OcrService.SelectPosition(OcrService.ParseOverlayLines(overlay));

        Assert.Equal("ooc_stanton_3_arccorp", pos!.Zone);
        Assert.Equal("solarsystem_926721998392", pos.ParentZone);
        Assert.Equal(18587500498.3, pos.ParentX, 1);
    }

    [Fact]
    public void SelectPosition_WithASingleLine_ShouldHaveNoParent()
    {
        var pos = OcrService.SelectPosition(OcrService.ParseOverlayLines("Zone: Hangar_XLTop_Area18 Pos: 1.0m 2.0m 3.0m"));

        Assert.False(pos!.HasParent);
        Assert.Equal("", pos.ParentZone);
    }

    [Fact]
    public void SelectPosition_WithoutLines_ShouldReturnNull()
    {
        Assert.Null(OcrService.SelectPosition(OcrService.ParseOverlayLines("FPS 59.8")));
    }

    [Fact]
    public void FindParentLine_ShouldSkipInnerLines()
    {
        var lines = OcrService.ParseOverlayLines(Overlay410);

        Assert.Equal(1, OcrService.FindParentLine(lines, 0));
        Assert.Equal(2, OcrService.FindParentLine(lines, 1));
        Assert.Equal(-1, OcrService.FindParentLine(lines, 2));
    }
}

public class PositionMessageTests
{
    [Fact]
    public void SerializePosition_ShouldWriteParentAndShardWhenKnown()
    {
        var pos = new PlayerPosition
        {
            Zone = "oc_a18_sp_int", X = 4.74, Y = -18.77, Z = 0.98,
            ParentZone = "ooc_stanton_3_arccorp", ParentX = -748272.9, ParentY = -103644.4, ParentZ = -263819.6,
            Shard = GameLogSessionTrackerTests.Shard,
        };

        using var doc = JsonDocument.Parse(PositionWebSocketService.SerializePosition(pos));
        var p = doc.RootElement.GetProperty("pos");

        Assert.Equal("pos", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal("oc_a18_sp_int", p.GetProperty("zone").GetString());
        Assert.Equal("ooc_stanton_3_arccorp", p.GetProperty("parent_zone").GetString());
        Assert.Equal(-748272.9, p.GetProperty("parent_x").GetDouble(), 3);
        Assert.Equal(-103644.4, p.GetProperty("parent_y").GetDouble(), 3);
        Assert.Equal(-263819.6, p.GetProperty("parent_z").GetDouble(), 3);
        Assert.Equal(GameLogSessionTrackerTests.Shard, p.GetProperty("shard").GetString());
    }

    [Fact]
    public void SerializePosition_ShouldOmitUnknownParentAndShard()
    {
        var pos = new PlayerPosition { Zone = "hangar", X = 1, Y = 2, Z = 3 };

        using var doc = JsonDocument.Parse(PositionWebSocketService.SerializePosition(pos));
        var p = doc.RootElement.GetProperty("pos");

        Assert.False(p.TryGetProperty("parent_zone", out _));
        Assert.False(p.TryGetProperty("parent_x", out _));
        Assert.False(p.TryGetProperty("shard", out _));
        Assert.Equal("hangar", p.GetProperty("zone").GetString());
    }
}

public class GameLogConfirmationConfigTests
{
    [Fact]
    public void AppConfig_ShouldEnableGameLogConfirmationByDefault()
    {
        Assert.True(new AppConfig().UseGameLogConfirmation);
    }

    [Fact]
    public void AppConfig_WithoutTheSetting_ShouldDeserializeWithConfirmationEnabled()
    {
        var config = JsonSerializer.Deserialize<AppConfig>("{\"Username\":\"Pilot\"}");

        Assert.True(config!.UseGameLogConfirmation);
    }
}
