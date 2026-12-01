using System;
using Xunit;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class QuantumTravelDetectorTests
{
    private const string Planet = "OOC_Stanton_1_Hurston";

    /// <summary>Quantum speed used by the tests: 50,000 km/s (well above the 5,000 km/s start threshold).</summary>
    private const double QuantumSpeed = 50_000_000.0;

    /// <summary>Normal flight speed used by the tests: 1 km/s.</summary>
    private const double FlightSpeed = 1_000.0;

    private DateTime _now = new(2026, 12, 1, 13, 0, 0, DateTimeKind.Utc);
    private double _x;
    private double _ts = 1000.0;

    private QuantumTravelDetector NewDetector() => new(() => _now);

    /// <summary>Next sample moving along X at <paramref name="speed"/> m/s during <paramref name="dt"/> seconds.</summary>
    private PlayerPosition Next(double speed, double dt = 1.0, string zone = Planet)
    {
        _x += speed * dt;
        _ts += dt;
        _now = _now.AddSeconds(dt);
        return new PlayerPosition { Zone = "Starfarer_1", ParentZone = zone, ParentX = _x, ParentY = 2_000_000, ParentZ = -300, TsCapture = _ts };
    }

    /// <summary>Feeds a reference sample then two fast samples.</summary>
    private void StartQuantum(QuantumTravelDetector detector)
    {
        detector.OnPosition(Next(FlightSpeed));
        detector.OnPosition(Next(QuantumSpeed));
        Assert.True(detector.OnPosition(Next(QuantumSpeed)));
        Assert.True(detector.IsActive);
    }

    [Fact]
    public void OneFastSample_ShouldNotStart()
    {
        var detector = NewDetector();
        detector.OnPosition(Next(FlightSpeed));

        Assert.False(detector.OnPosition(Next(QuantumSpeed)));
        Assert.False(detector.IsActive);
    }

    [Fact]
    public void TwoConsecutiveFastSamples_ShouldStart()
    {
        var detector = NewDetector();
        StartQuantum(detector);
    }

    [Fact]
    public void FastSamplesSeparatedByASlowOne_ShouldNotStart()
    {
        var detector = NewDetector();
        detector.OnPosition(Next(FlightSpeed));
        detector.OnPosition(Next(QuantumSpeed));
        detector.OnPosition(Next(FlightSpeed));
        detector.OnPosition(Next(QuantumSpeed));

        Assert.False(detector.IsActive);
    }

    [Fact]
    public void SpeedJustBelowTheStartThreshold_ShouldNotStart()
    {
        var detector = NewDetector();
        detector.OnPosition(Next(FlightSpeed));
        detector.OnPosition(Next(QuantumTravelDetector.StartSpeedMetersPerSecond * 0.99));
        detector.OnPosition(Next(QuantumTravelDetector.StartSpeedMetersPerSecond * 0.99));

        Assert.False(detector.IsActive);
    }

    [Fact]
    public void ParentZoneChange_ShouldNotBeMeasuredAsSpeed()
    {
        var detector = NewDetector();
        detector.OnPosition(Next(FlightSpeed, zone: "OOC_Stanton_1_Hurston"));
        // Same coordinates jump far away but in another frame: no speed measured across the change
        detector.OnPosition(Next(QuantumSpeed, zone: "OOC_Stanton_2b_Daymar"));
        detector.OnPosition(Next(QuantumSpeed, zone: "OOC_Stanton_1_Hurston"));
        detector.OnPosition(Next(QuantumSpeed, zone: "OOC_Stanton_2b_Daymar"));

        Assert.False(detector.IsActive);
    }

    [Fact]
    public void ParentZoneChange_ShouldResetTheFastSampleCount()
    {
        var detector = NewDetector();
        detector.OnPosition(Next(FlightSpeed));
        detector.OnPosition(Next(QuantumSpeed));
        detector.OnPosition(Next(FlightSpeed, zone: "Stanton"));
        detector.OnPosition(Next(QuantumSpeed, zone: "Stanton"));

        Assert.False(detector.IsActive);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    public void NonPositiveTimeDelta_ShouldBeIgnored(double dt)
    {
        var detector = NewDetector();
        detector.OnPosition(Next(FlightSpeed));
        // A duplicate or out-of-order capture would give an infinite or negative speed
        Assert.False(detector.OnPosition(Next(QuantumSpeed, dt)));
        Assert.False(detector.OnPosition(Next(QuantumSpeed, dt)));

        Assert.False(detector.IsActive);
    }

    [Fact]
    public void PositionWithoutParentFrame_ShouldNotStart()
    {
        var detector = NewDetector();
        for (int i = 0; i < 4; i++)
        {
            var pos = Next(QuantumSpeed);
            pos.ParentZone = "";
            detector.OnPosition(pos);
        }

        Assert.False(detector.IsActive);
    }

    [Fact]
    public void PositionWithoutParentFrame_ShouldBreakTheConsecutiveSamples()
    {
        var detector = NewDetector();
        detector.OnPosition(Next(FlightSpeed));
        detector.OnPosition(Next(QuantumSpeed));
        var noParent = Next(QuantumSpeed);
        noParent.ParentZone = "";
        detector.OnPosition(noParent);
        detector.OnPosition(Next(QuantumSpeed));

        Assert.False(detector.IsActive);
    }

    [Fact]
    public void ArrivalLogged_ShouldEndQuantumTravel()
    {
        var detector = NewDetector();
        StartQuantum(detector);

        Assert.True(detector.OnArrivalLogged());
        Assert.False(detector.IsActive);
        Assert.False(detector.OnArrivalLogged());
    }

    [Fact]
    public void ArrivalLogged_WithoutQuantumTravel_ShouldReportNothing()
    {
        var detector = NewDetector();

        Assert.False(detector.OnArrivalLogged());
        Assert.False(detector.IsActive);
    }

    [Fact]
    public void TwoSlowSamples_ShouldEndQuantumTravel()
    {
        var detector = NewDetector();
        StartQuantum(detector);

        Assert.False(detector.OnPosition(Next(FlightSpeed)));
        Assert.True(detector.IsActive);
        Assert.True(detector.OnPosition(Next(FlightSpeed)));
        Assert.False(detector.IsActive);
    }

    [Fact]
    public void IntermediateSpeed_ShouldKeepQuantumTravel()
    {
        var detector = NewDetector();
        StartQuantum(detector);

        // Between the end and start thresholds: neither ends nor restarts anything
        detector.OnPosition(Next(QuantumTravelDetector.EndSpeedMetersPerSecond * 2));
        detector.OnPosition(Next(QuantumTravelDetector.EndSpeedMetersPerSecond * 2));
        detector.OnPosition(Next(QuantumTravelDetector.EndSpeedMetersPerSecond * 2));

        Assert.True(detector.IsActive);
    }

    [Fact]
    public void SafetyTimeout_ShouldEndQuantumTravel()
    {
        var detector = NewDetector();
        StartQuantum(detector);

        _now = _now.Add(QuantumTravelDetector.SafetyTimeout).AddSeconds(-1);
        Assert.False(detector.CheckTimeout());
        Assert.True(detector.IsActive);

        _now = _now.AddSeconds(1);
        Assert.True(detector.CheckTimeout());
        Assert.False(detector.IsActive);
    }

    [Fact]
    public void SafetyTimeout_ShouldAlsoApplyWhenAPositionArrives()
    {
        var detector = NewDetector();
        StartQuantum(detector);

        _now = _now.Add(QuantumTravelDetector.SafetyTimeout);
        Assert.True(detector.OnPosition(Next(QuantumSpeed)));
        Assert.False(detector.IsActive);
    }

    [Fact]
    public void LeftWorld_ShouldEndQuantumTravel()
    {
        var detector = NewDetector();
        StartQuantum(detector);

        Assert.True(detector.OnLeftWorld());
        Assert.False(detector.IsActive);
    }

    [Fact]
    public void AfterTheEnd_ANewJumpNeedsTwoFreshFastSamples()
    {
        var detector = NewDetector();
        StartQuantum(detector);
        detector.OnArrivalLogged();

        // The first sample after the arrival has no reference: no speed is measured against the jump
        detector.OnPosition(Next(QuantumSpeed));
        detector.OnPosition(Next(QuantumSpeed));
        Assert.False(detector.IsActive);
        detector.OnPosition(Next(QuantumSpeed));
        Assert.True(detector.IsActive);
    }
}
