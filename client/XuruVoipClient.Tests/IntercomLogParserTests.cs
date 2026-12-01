using System;
using System.Reflection;
using Xunit;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class IntercomLogParserTests
{
    private readonly MethodInfo _processLogLineMethod;

    public IntercomLogParserTests()
    {
        _processLogLineMethod = typeof(GameDetectionService).GetMethod(
            "ProcessLogLine",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("ProcessLogLine method not found");
    }

    [Fact]
    public void ProcessLogLine_ShieldHit_ShouldSetShieldHitState()
    {
        // GIVEN
        var service = new GameDetectionService();
        IntercomDegradationState? stateChangedTo = null;
        service.IntercomStateChanged += state => stateChangedTo = state;

        // WHEN
        string logLine = "[Vehicle] Shield hit by laser fire";
        _processLogLineMethod.Invoke(service, new object[] { logLine });

        // THEN
        Assert.Equal(IntercomDegradationState.ShieldHit, service.GetCurrentIntercomState());
        Assert.Equal(IntercomDegradationState.ShieldHit, stateChangedTo);
    }

    [Fact]
    public void ProcessLogLine_PowerOffline_ShouldSetCriticalPowerState()
    {
        // GIVEN
        var service = new GameDetectionService();
        IntercomDegradationState? stateChangedTo = null;
        service.IntercomStateChanged += state => stateChangedTo = state;

        // WHEN
        string logLine = "Main power offline due to overload";
        _processLogLineMethod.Invoke(service, new object[] { logLine });

        // THEN
        Assert.Equal(IntercomDegradationState.CriticalPower, service.GetCurrentIntercomState());
        Assert.Equal(IntercomDegradationState.CriticalPower, stateChangedTo);
    }

    [Fact]
    public void ProcessLogLine_PowerOnline_ShouldRestoreNormalState()
    {
        // GIVEN
        var service = new GameDetectionService();
        
        // 1. Trigger power offline
        _processLogLineMethod.Invoke(service, new object[] { "Main power offline" });
        Assert.Equal(IntercomDegradationState.CriticalPower, service.GetCurrentIntercomState());

        // 2. Register for change event
        IntercomDegradationState? stateChangedTo = null;
        service.IntercomStateChanged += state => stateChangedTo = state;

        // WHEN
        _processLogLineMethod.Invoke(service, new object[] { "Main power online" });

        // THEN
        Assert.Equal(IntercomDegradationState.Normal, service.GetCurrentIntercomState());
        Assert.Equal(IntercomDegradationState.Normal, stateChangedTo);
    }

    // Hand-copied from a Star Citizen 4.10.3 Game.log: the only quantum travel line written by the game
    private const string QuantumArrivedLine =
        "<2026-12-01T13:48:40.944Z> [Notice] <Quantum Drive Arrived - Arrived at Final Destination> [ItemNavigation][CL][30844] | NOT AUTH | MISC_Starfarer_965421289674[965421289674]|CSCItemNavigation::OnQuantumDriveArrived|Quantum Drive has arrived at final destination [Team_CGP4][QuantumTravel]";

    private const string QuantumTargetSelectedLine =
        "<2026-12-01T13:47:12.106Z> [Notice] <Player Selected Quantum Target - Local> [ItemNavigation][CL][30844] | NOT AUTH | MISC_Starfarer_965421289674[965421289674]|CSCItemNavigation::OnPlayerSelectedQuantumTarget|Player has selected point ObjectContainer_RestStop as their destination, routing local";

    private const string LocalRouteGuardLine =
        "<2026-12-01T13:41:30.384Z> [Notice] <Local Route Guard - Server Rerouted> [ItemNavigation][CL][30844] | NOT INIT | ANVL_Asgard_960066481402[960066481402]|CSCItemNavigation::PostInitialize::<lambda_1>::operator ()|FinalStop=3 [Team_CGP4][QuantumTravel]";

    private double _ts = 1000.0;
    private double _x;

    /// <summary>OCR sample in the Hurston frame, moving along X at <paramref name="speed"/> m/s for one second.</summary>
    private PlayerPosition Sample(double speed)
    {
        _x += speed;
        _ts += 1.0;
        return new PlayerPosition { Zone = "Starfarer_1", ParentZone = "OOC_Stanton_1_Hurston", ParentX = _x, ParentY = 1_000, ParentZ = 0, TsCapture = _ts };
    }

    private void StartQuantumFromOcr(GameDetectionService service)
    {
        service.ReportPosition(Sample(100));
        service.ReportPosition(Sample(40_000_000));
        service.ReportPosition(Sample(40_000_000));
    }

    [Fact]
    public void ReportPosition_QuantumSpeed_ThenArrivalLine_ShouldTransitionCorrectly()
    {
        // GIVEN
        var service = new GameDetectionService();
        IntercomDegradationState? stateChangedTo = null;
        service.IntercomStateChanged += state => stateChangedTo = state;

        // WHEN: two OCR samples above 5,000 km/s
        StartQuantumFromOcr(service);

        // THEN
        Assert.True(service.IsQuantumTravelActive);
        Assert.Equal(IntercomDegradationState.QuantumTravel, service.GetCurrentIntercomState());
        Assert.Equal(IntercomDegradationState.QuantumTravel, stateChangedTo);

        // WHEN: Game.log reports the arrival
        stateChangedTo = null;
        _processLogLineMethod.Invoke(service, new object[] { QuantumArrivedLine });

        // THEN
        Assert.False(service.IsQuantumTravelActive);
        Assert.Equal(IntercomDegradationState.Normal, service.GetCurrentIntercomState());
        Assert.Equal(IntercomDegradationState.Normal, stateChangedTo);
    }

    [Theory]
    [InlineData("QuantumTravel start")]
    [InlineData("Quantum travel started")]
    [InlineData(QuantumTargetSelectedLine)]
    [InlineData(LocalRouteGuardLine)]
    [InlineData(QuantumArrivedLine)]
    public void ProcessLogLine_QuantumLines_ShouldNeverStartQuantumTravel(string line)
    {
        var service = new GameDetectionService();
        IntercomDegradationState? stateChangedTo = null;
        service.IntercomStateChanged += state => stateChangedTo = state;

        _processLogLineMethod.Invoke(service, new object[] { line });

        Assert.Null(stateChangedTo);
        Assert.Equal(IntercomDegradationState.Normal, service.GetCurrentIntercomState());
    }

    [Theory]
    [InlineData("QuantumTravel end")]
    [InlineData(QuantumTargetSelectedLine)]
    [InlineData(LocalRouteGuardLine)]
    public void ProcessLogLine_OtherQuantumLines_ShouldNotEndQuantumTravel(string line)
    {
        var service = new GameDetectionService();
        StartQuantumFromOcr(service);

        _processLogLineMethod.Invoke(service, new object[] { line });

        Assert.True(service.IsQuantumTravelActive);
    }

    [Fact]
    public void ProcessLogLine_LeftWorld_ShouldEndQuantumTravel()
    {
        var service = new GameDetectionService();
        _processLogLineMethod.Invoke(service, new object[] { "<2026-12-01T13:40:58.186Z> [Notice] <Join PU> address[34.14.102.120] port[64315] shard[pub_euw1b_13165946_400] locationId[562954248454145] [Team_GameServices][GIM][Matchmaking]" });
        StartQuantumFromOcr(service);
        IntercomDegradationState? stateChangedTo = null;
        service.IntercomStateChanged += state => stateChangedTo = state;

        _processLogLineMethod.Invoke(service, new object[] { "<2026-12-01T13:53:18.860Z> [Notice] <SystemQuit> CSystem::Quit invoked with - cause=30016, reason=Quit via console command, exitCode=0, thread id=32028, main thread id=32028 [Team_Unknown][System]" });

        Assert.False(service.IsQuantumTravelActive);
        Assert.Equal(IntercomDegradationState.Normal, stateChangedTo);
    }

    [Fact]
    public void SafetyTimeout_ShouldEndQuantumTravelOnTheNextUpdate()
    {
        var now = new DateTime(2026, 12, 1, 13, 0, 0, DateTimeKind.Utc);
        var service = new GameDetectionService(() => now);
        StartQuantumFromOcr(service);
        Assert.True(service.IsQuantumTravelActive);

        now = now.Add(QuantumTravelDetector.SafetyTimeout);
        // Any later update (log line or position) applies the timeout; a position without parent frame is used here
        service.ReportPosition(new PlayerPosition { Zone = "Starfarer_1", TsCapture = _ts + 1 });

        Assert.False(service.IsQuantumTravelActive);
        Assert.Equal(IntercomDegradationState.Normal, service.GetCurrentIntercomState());
    }

    [Fact]
    public void ProcessLogLine_MultipleEvents_ShouldPrioritizeCorrectly()
    {
        // GIVEN
        var service = new GameDetectionService();

        // 1. Quantum Travel starts (Lowest degradation priority)
        StartQuantumFromOcr(service);
        Assert.Equal(IntercomDegradationState.QuantumTravel, service.GetCurrentIntercomState());

        // 2. Critical Power Offline occurs (Medium priority, overrides Quantum)
        _processLogLineMethod.Invoke(service, new object[] { "Main power offline" });
        Assert.Equal(IntercomDegradationState.CriticalPower, service.GetCurrentIntercomState());

        // 3. Shield Hit occurs (Highest priority, overrides Power)
        _processLogLineMethod.Invoke(service, new object[] { "[Vehicle] Shield hit" });
        Assert.Equal(IntercomDegradationState.ShieldHit, service.GetCurrentIntercomState());
    }
}
