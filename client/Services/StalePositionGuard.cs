namespace XuruVoipClient.Services;

/// <summary>
/// Delayed invalidation of the local position after a Game.log session event (left the world, joined a new
/// server). The guard is armed at the event; a valid position captured after the event disarms it; when no such
/// position arrives within <see cref="Delay"/>, <see cref="ShouldClear"/> reports once that the position must be
/// cleared. Times are passed in by the caller so the logic is testable; all times are UTC.
/// </summary>
public sealed class StalePositionGuard
{
    /// <summary>Grace period for a new position after a session event.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(10);

    private DateTime? _armedAt;

    /// <summary>True while waiting for a position captured after the last session event.</summary>
    public bool IsArmed => _armedAt.HasValue;

    /// <summary>Starts (or restarts) the grace period at <paramref name="eventTimeUtc"/>.</summary>
    public void Arm(DateTime eventTimeUtc) => _armedAt = eventTimeUtc;

    /// <summary>Stops waiting (feature disabled).</summary>
    public void Disarm() => _armedAt = null;

    /// <summary>
    /// Reports a valid position. It disarms the guard only when it was captured at or after the session event:
    /// a capture started before the event may show the previous location.
    /// </summary>
    public void OnPosition(DateTime capturedAtUtc)
    {
        if (_armedAt.HasValue && capturedAtUtc >= _armedAt.Value)
        {
            _armedAt = null;
        }
    }

    /// <summary>
    /// True once when the grace period has elapsed without a new position; the guard is then disarmed.
    /// </summary>
    public bool ShouldClear(DateTime nowUtc)
    {
        if (!_armedAt.HasValue || nowUtc - _armedAt.Value < Delay) return false;
        _armedAt = null;
        return true;
    }
}
