using XuruVoipClient.Models;

namespace XuruVoipClient.Services;

/// <summary>
/// Live state read by <see cref="AudioCaptureService"/> while it processes microphone frames: configuration and
/// local player state (helmet, hail call, G-force, exertion). Implemented by the main view model and attached by
/// the composition root, since the view model is created after the capture service it owns.
/// </summary>
public interface IAudioCaptureContext
{
    /// <summary>Current configuration, or null when none is available (built-in defaults apply).</summary>
    AppConfig? CaptureConfig { get; }

    /// <summary>True while a hail (private call) is connected: transmission becomes hands-free on the hail channel.</summary>
    bool IsHailConnected { get; }

    bool IsHelmetOn { get; }

    /// <summary>G-force level, 0 to 1.</summary>
    double GForce { get; }

    /// <summary>Exertion level, 0 to 1.</summary>
    double Exertion { get; }
}
