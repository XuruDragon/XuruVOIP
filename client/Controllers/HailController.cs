using System.Text.Json;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Controllers;

/// <summary>Hail (private call) signaling on the position server (implemented by PositionWebSocketService).</summary>
public interface IHailSignaling
{
    bool IsConnected { get; }
    Task SendHailRequestAsync(string target);
    Task SendHailAcceptAsync();
    Task SendHailDeclineAsync();
}

/// <summary>Audible feedback for hail calls: spoken announcements and chimes.</summary>
public interface IHailFeedback
{
    void Speak(string text);
    void PlayOutgoing();
    void PlayIncoming();
    void PlayConnected();
    void PlayDisconnected();
}

/// <summary><see cref="IHailFeedback"/> backed by the TTS and playback services.</summary>
public sealed class HailFeedback : IHailFeedback
{
    private readonly TtsService _tts;
    private readonly AudioPlaybackService _playback;

    public HailFeedback(TtsService tts, AudioPlaybackService playback)
    {
        _tts = tts;
        _playback = playback;
    }

    public void Speak(string text) => _tts.Speak(text);
    public void PlayOutgoing() => _playback.PlayOutgoingHailFeedback();
    public void PlayIncoming() => _playback.PlayIncomingHailFeedback();
    public void PlayConnected() => _playback.PlayHailConnectedFeedback();
    public void PlayDisconnected() => _playback.PlayHailDisconnectedFeedback();
}

/// <summary>
/// Hail (private call) state machine: outgoing call to the nearest player, incoming call, accept, decline, and
/// the server hail messages. State changes and status messages are raised as events on the UI thread.
/// </summary>
public sealed class HailController
{
    /// <summary>Maximum distance of a hail target, in meters (same limit as the server).</summary>
    public const double MaxHailRange = 5000.0;

    private readonly IHailSignaling _signaling;
    private readonly IHailFeedback _feedback;
    private readonly RemotePlayersStore _remotePlayers;
    private readonly Func<PlayerPosition> _localPosition;

    private HailState _state = HailState.Idle;
    private string _peerName = "";
    private CancellationTokenSource? _hailChimeCts;

    /// <param name="signaling">Position server hail messages.</param>
    /// <param name="feedback">Spoken announcements and chimes.</param>
    /// <param name="remotePlayers">Remote player positions (target search).</param>
    /// <param name="localPosition">Last position sent by the local player.</param>
    public HailController(IHailSignaling signaling, IHailFeedback feedback, RemotePlayersStore remotePlayers, Func<PlayerPosition> localPosition)
    {
        _signaling = signaling;
        _feedback = feedback;
        _remotePlayers = remotePlayers;
        _localPosition = localPosition;
    }

    /// <summary>Raised after <see cref="State"/> changed.</summary>
    public event Action? StateChanged;

    /// <summary>Raised after <see cref="PeerName"/> changed.</summary>
    public event Action? PeerNameChanged;

    /// <summary>Raised with a status line for the user.</summary>
    public event Action<string>? StatusMessage;

    public HailState State
    {
        get => _state;
        set
        {
            if (_state == value) return;
            _state = value;
            StateChanged?.Invoke();
        }
    }

    public string PeerName
    {
        get => _peerName;
        set
        {
            if (_peerName == value) return;
            _peerName = value;
            PeerNameChanged?.Invoke();
        }
    }

    private void Status(string message) => StatusMessage?.Invoke(message);

    /// <summary>
    /// Applies a hail server message. Returns true when <paramref name="type"/> is a hail message.
    /// </summary>
    public bool Apply(string type, JsonElement root)
    {
        if (type == "hail_ringing")
        {
            if (root.TryGetProperty("peer", out var peerEl))
            {
                string peer = peerEl.GetString() ?? "";
                State = HailState.Outgoing;
                PeerName = peer;
                Status($"Hailing {peer}...");
                _feedback.Speak($"Hailing {peer}");
                StartHailChimeLoop(HailState.Outgoing);
            }
            return true;
        }
        if (type == "hail_incoming")
        {
            if (root.TryGetProperty("peer", out var peerEl))
            {
                string peer = peerEl.GetString() ?? "";
                State = HailState.Incoming;
                PeerName = peer;
                Status($"Incoming hail from {peer}");
                _feedback.Speak($"Incoming call from {peer}");
                StartHailChimeLoop(HailState.Incoming);
            }
            return true;
        }
        if (type == "hail_connected")
        {
            if (root.TryGetProperty("peer", out var peerEl))
            {
                string peer = peerEl.GetString() ?? "";
                State = HailState.Connected;
                PeerName = peer;
                Status($"Hail connected to {peer}");
                _feedback.Speak($"Call connected to {peer}");
                StopHailChimeLoop();
                _feedback.PlayConnected();
            }
            return true;
        }
        if (type == "hail_disconnected")
        {
            var prev = State;
            State = HailState.Idle;
            PeerName = "";
            Status("Hail disconnected.");
            _feedback.Speak("Call disconnected");
            StopHailChimeLoop();
            if (prev != HailState.Idle)
            {
                _feedback.PlayDisconnected();
            }
            return true;
        }
        if (type == "hail_error")
        {
            if (root.TryGetProperty("reason", out var reasonEl))
            {
                string reason = reasonEl.GetString() ?? "";
                string friendlyReason = reason switch
                {
                    "target_offline" => "Target player is offline.",
                    "out_of_range" => "Target is out of hailing range (5,000m).",
                    "busy" => "Target line is busy.",
                    _ => $"Call failed: {reason}"
                };
                Status(friendlyReason);
                _feedback.Speak(friendlyReason);
            }
            var prev = State;
            State = HailState.Idle;
            PeerName = "";
            StopHailChimeLoop();
            if (prev != HailState.Idle)
            {
                _feedback.PlayDisconnected();
            }
            return true;
        }
        return false;
    }

    private void StartHailChimeLoop(HailState state)
    {
        _hailChimeCts?.Cancel();
        _hailChimeCts = new CancellationTokenSource();
        var ct = _hailChimeCts.Token;

        Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    if (state == HailState.Outgoing && State == HailState.Outgoing)
                    {
                        _feedback.PlayOutgoing();
                        await Task.Delay(2000, ct);
                    }
                    else if (state == HailState.Incoming && State == HailState.Incoming)
                    {
                        _feedback.PlayIncoming();
                        await Task.Delay(1500, ct);
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                LogService.Error("Error in HailChimeLoop", ex);
            }
        }, ct);
    }

    private void StopHailChimeLoop()
    {
        _hailChimeCts?.Cancel();
        _hailChimeCts = null;
    }

    /// <summary>
    /// Returns the closest remote player within <paramref name="maxRange"/> meters of <paramref name="localPos"/>,
    /// using the same frame rules as the server proximity, or null when none is in range.
    /// </summary>
    public static string? FindNearestTarget(
        IEnumerable<KeyValuePair<string, PlayerPosition>> remotePositions, PlayerPosition localPos, double maxRange = MaxHailRange)
    {
        string? closestPlayerName = null;
        double minDistance = double.MaxValue;

        foreach (var kvp in remotePositions)
        {
            if (!ProximityFrame.TryGetOffset(kvp.Value, localPos, out double dx, out double dy, out double dz)) continue;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);

            if (dist <= maxRange && dist < minDistance)
            {
                minDistance = dist;
                closestPlayerName = kvp.Key;
            }
        }

        return closestPlayerName;
    }

    public async Task InitiateAsync()
    {
        if (!_signaling.IsConnected)
        {
            Status("Cannot initiate call: Disconnected from position server.");
            return;
        }

        if (State != HailState.Idle)
        {
            Status("Cannot initiate call: Already in a calling state.");
            return;
        }

        var localPos = _localPosition();
        if (localPos == null || localPos.IsEmpty)
        {
            Status("Cannot initiate call: Your location is unknown.");
            return;
        }

        string? closestPlayerName = FindNearestTarget(_remotePlayers.Positions, localPos);

        if (closestPlayerName == null)
        {
            Status("No cockpit targets found within 5,000m.");
            return;
        }

        Status($"Initiating private calling link to {closestPlayerName}...");
        await _signaling.SendHailRequestAsync(closestPlayerName);
    }

    public async Task AcceptAsync()
    {
        if (State != HailState.Incoming) return;
        Status("Accepting incoming call...");
        await _signaling.SendHailAcceptAsync();
    }

    public async Task DeclineAsync()
    {
        if (State == HailState.Idle) return;
        Status("Ending call...");
        await _signaling.SendHailDeclineAsync();
    }
}
