using System;
using XuruVoipClient.Models;

namespace XuruVoipClient.Services;

/// <summary>Reason reported when quantum travel ends.</summary>
public enum QuantumTravelEndReason
{
    /// <summary>Game.log reported "Quantum Drive Arrived".</summary>
    ArrivalLogged,

    /// <summary>The OCR speed stayed below the end threshold on consecutive samples.</summary>
    SlowedDown,

    /// <summary>No confirmation was received within <see cref="QuantumTravelDetector.SafetyTimeout"/>.</summary>
    Timeout,

    /// <summary>The player left the game world (Game.log session ended or game exited).</summary>
    LeftWorld
}

/// <summary>
/// Detects quantum travel from OCR positions. Star Citizen 4.10 no longer logs the start of a quantum jump in
/// Game.log, only its arrival: the start is detected from the speed in the parent frame (planet or star system
/// coordinates of the debug overlay) and the end is confirmed by the Game.log arrival line, by the speed dropping
/// back, by a safety timeout or by leaving the game world.
/// Only consecutive samples with the same non-empty parent zone and a positive capture time delta are compared.
/// Thread-safe: positions may be fed from the UI thread while log events arrive on the watcher thread.
/// </summary>
public sealed class QuantumTravelDetector
{
    /// <summary>Speed above which a sample counts as quantum travel: 5,000 km/s. Normal flight stays at a few km/s.</summary>
    public const double StartSpeedMetersPerSecond = 5_000_000.0;

    /// <summary>Speed below which a sample counts as normal flight: 1,000 km/s.</summary>
    public const double EndSpeedMetersPerSecond = 1_000_000.0;

    /// <summary>Number of consecutive speed samples required to start or end quantum travel.</summary>
    public const int RequiredConsecutiveSamples = 2;

    /// <summary>Quantum travel is considered over when nothing confirmed its end within this delay.</summary>
    public static readonly TimeSpan SafetyTimeout = TimeSpan.FromMinutes(10);

    private readonly Func<DateTime> _clock;
    private readonly object _lock = new();

    private PlayerPosition? _previous;
    private int _fastSamples;
    private int _slowSamples;
    private bool _active;
    private DateTime _startedAtUtc;

    public QuantumTravelDetector() : this(() => DateTime.UtcNow) { }

    /// <param name="clock">UTC clock used for the safety timeout.</param>
    public QuantumTravelDetector(Func<DateTime> clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>True while quantum travel is detected.</summary>
    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _active;
            }
        }
    }

    /// <summary>
    /// Feeds one OCR position. Returns true when the quantum state changed (started or ended).
    /// A position without parent frame forgets the previous sample: no start can be detected from it.
    /// </summary>
    public bool OnPosition(PlayerPosition pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        lock (_lock)
        {
            bool changed = CheckTimeoutLocked();

            if (!pos.HasParent)
            {
                ForgetSamplesLocked();
                return changed;
            }

            var previous = _previous;
            if (previous == null || !string.Equals(previous.ParentZone, pos.ParentZone, StringComparison.Ordinal))
            {
                // No comparable sample: the speed cannot be measured across a parent frame change
                ForgetSamplesLocked();
                _previous = Copy(pos);
                return changed;
            }

            double dt = pos.TsCapture - previous.TsCapture;
            if (!(dt > 0) || !double.IsFinite(dt))
            {
                // Duplicate or out-of-order capture: ignored, the previous sample stays the reference
                return changed;
            }

            double dx = pos.ParentX - previous.ParentX;
            double dy = pos.ParentY - previous.ParentY;
            double dz = pos.ParentZ - previous.ParentZ;
            double speed = Math.Sqrt(dx * dx + dy * dy + dz * dz) / dt;
            _previous = Copy(pos);
            if (!double.IsFinite(speed)) return changed;

            if (!_active)
            {
                _fastSamples = speed > StartSpeedMetersPerSecond ? _fastSamples + 1 : 0;
                if (_fastSamples >= RequiredConsecutiveSamples)
                {
                    _active = true;
                    _startedAtUtc = _clock();
                    _fastSamples = 0;
                    _slowSamples = 0;
                    LogService.Info($"Quantum travel started (OCR speed {speed / 1000.0:F0} km/s in {pos.ParentZone})");
                    return true;
                }
            }
            else
            {
                _slowSamples = speed < EndSpeedMetersPerSecond ? _slowSamples + 1 : 0;
                if (_slowSamples >= RequiredConsecutiveSamples)
                {
                    return EndLocked(QuantumTravelEndReason.SlowedDown) || changed;
                }
            }
            return changed;
        }
    }

    /// <summary>Game.log reported the quantum drive arrival. Returns true when quantum travel was active.</summary>
    public bool OnArrivalLogged()
    {
        lock (_lock)
        {
            return EndLocked(QuantumTravelEndReason.ArrivalLogged);
        }
    }

    /// <summary>The player left the game world. Returns true when quantum travel was active.</summary>
    public bool OnLeftWorld()
    {
        lock (_lock)
        {
            bool changed = EndLocked(QuantumTravelEndReason.LeftWorld);
            ForgetSamplesLocked();
            return changed;
        }
    }

    /// <summary>Ends quantum travel after <see cref="SafetyTimeout"/>. Returns true when the state changed.</summary>
    public bool CheckTimeout()
    {
        lock (_lock)
        {
            return CheckTimeoutLocked();
        }
    }

    /// <summary>Forgets everything (game exited).</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _active = false;
            ForgetSamplesLocked();
        }
    }

    private bool CheckTimeoutLocked()
    {
        if (_active && _clock() - _startedAtUtc >= SafetyTimeout)
        {
            return EndLocked(QuantumTravelEndReason.Timeout);
        }
        return false;
    }

    private bool EndLocked(QuantumTravelEndReason reason)
    {
        _fastSamples = 0;
        _slowSamples = 0;
        if (!_active) return false;
        _active = false;
        // Speeds measured against a sample taken during the jump would restart the detection
        _previous = null;
        LogService.Info($"Quantum travel ended ({reason})");
        return true;
    }

    private void ForgetSamplesLocked()
    {
        _previous = null;
        _fastSamples = 0;
        _slowSamples = 0;
    }

    private static PlayerPosition Copy(PlayerPosition pos) => new()
    {
        ParentZone = pos.ParentZone,
        ParentX = pos.ParentX,
        ParentY = pos.ParentY,
        ParentZ = pos.ParentZ,
        TsCapture = pos.TsCapture
    };
}
