using System.Collections.Concurrent;
using System.Text.Json;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Controllers;

/// <summary>
/// State of the other players known from the position server: position, helmet, radio channel, repeater flag
/// and language. Updated from server messages on the UI thread and read concurrently by the audio receive path,
/// the overlay, the companion app and the radio relay computation.
/// </summary>
public sealed class RemotePlayersStore
{
    private readonly ConcurrentDictionary<string, PlayerPosition> _positions = new();
    private readonly ConcurrentDictionary<string, bool> _helmets = new();
    private readonly ConcurrentDictionary<string, string> _channels = new();
    private readonly ConcurrentDictionary<string, bool> _repeaters = new();
    private readonly ConcurrentDictionary<string, string> _languages = new();

    private readonly Func<string, bool> _isLocalPlayer;

    /// <param name="isLocalPlayer">Tells whether a server player name is the local player (skipped in the welcome list).</param>
    public RemotePlayersStore(Func<string, bool> isLocalPlayer)
    {
        _isLocalPlayer = isLocalPlayer;
    }

    /// <summary>Raised after a "leave" message removed a player.</summary>
    public event Action<string>? PlayerLeft;

    public IReadOnlyDictionary<string, PlayerPosition> Positions => _positions;
    public IReadOnlyDictionary<string, bool> Helmets => _helmets;
    public IReadOnlyDictionary<string, string> Channels => _channels;
    public IReadOnlyDictionary<string, bool> Repeaters => _repeaters;
    public IReadOnlyDictionary<string, string> Languages => _languages;

    public void SetPosition(string name, PlayerPosition pos) => _positions[name] = pos;
    public void SetRepeater(string name, bool active) => _repeaters[name] = active;
    public void SetChannel(string name, string channel) => _channels[name] = channel;

    /// <summary>
    /// Applies a server message to the store. Returns true when <paramref name="type"/> is one of the player state
    /// messages handled here (welcome, join, player_repeater, helmet, pos, position_clear, leave, player_channel).
    /// Exceptions from malformed messages propagate to the caller, which logs them.
    /// </summary>
    public bool Apply(string type, JsonElement root)
    {
        switch (type)
        {
            case "welcome":
                ApplyWelcome(root);
                return true;
            case "join":
                ApplyJoin(root);
                return true;
            case "player_repeater":
                if (root.TryGetProperty("name", out var repNameEl) &&
                    root.TryGetProperty("active", out var actEl))
                {
                    string remoteName = repNameEl.GetString() ?? "";
                    _repeaters[remoteName] = actEl.GetBoolean();
                }
                return true;
            case "helmet":
                if (root.TryGetProperty("name", out var helmNameEl) &&
                    root.TryGetProperty("helmet_on", out var helmEl))
                {
                    string remoteName = helmNameEl.GetString() ?? "";
                    bool remoteHelmet = helmEl.GetBoolean();
                    _helmets[remoteName] = remoteHelmet;
                }
                return true;
            case "pos":
                if (root.TryGetProperty("name", out var posNameEl) &&
                    root.TryGetProperty("pos", out var posEl))
                {
                    string remoteName = posNameEl.GetString() ?? "";
                    if (posEl.ValueKind == JsonValueKind.Object)
                    {
                        _positions[remoteName] = ProximityFrame.ParseServerPosition(posEl);
                    }
                }
                return true;
            case "position_clear":
                if (root.TryGetProperty("name", out var clearNameEl))
                {
                    _positions.TryRemove(clearNameEl.GetString() ?? "", out _);
                }
                return true;
            case "leave":
                if (root.TryGetProperty("name", out var leaveNameEl))
                {
                    string remoteName = leaveNameEl.GetString() ?? "";
                    _helmets.TryRemove(remoteName, out _);
                    _positions.TryRemove(remoteName, out _);
                    _channels.TryRemove(remoteName, out _);
                    _repeaters.TryRemove(remoteName, out _);
                    _languages.TryRemove(remoteName, out _);
                    PlayerLeft?.Invoke(remoteName);
                }
                return true;
            case "player_channel":
                if (root.TryGetProperty("name", out var chanNameEl) &&
                    root.TryGetProperty("channel", out var chanEl))
                {
                    _channels[chanNameEl.GetString() ?? ""] = chanEl.GetString() ?? "";
                }
                return true;
            default:
                return false;
        }
    }

    private void ApplyWelcome(JsonElement root)
    {
        if (root.TryGetProperty("players", out var playersEl) && playersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var player in playersEl.EnumerateArray())
            {
                string name = player.GetProperty("name").GetString() ?? "";
                if (_isLocalPlayer(name)) continue;

                if (player.TryGetProperty("pos", out var posEl) && posEl.ValueKind == JsonValueKind.Object)
                {
                    _positions[name] = ProximityFrame.ParseServerPosition(posEl);
                }

                if (player.TryGetProperty("helmet_on", out var helmEl))
                {
                    _helmets[name] = helmEl.GetBoolean();
                }

                if (player.TryGetProperty("active_channel", out var chanEl))
                {
                    _channels[name] = chanEl.GetString() ?? "";
                }

                if (player.TryGetProperty("is_radio_repeater", out var repEl))
                {
                    _repeaters[name] = repEl.GetBoolean();
                }

                if (player.TryGetProperty("language", out var langEl))
                {
                    _languages[name] = langEl.GetString() ?? "en";
                }
            }
        }
    }

    private void ApplyJoin(JsonElement root)
    {
        if (root.TryGetProperty("name", out var nameEl))
        {
            string remoteName = nameEl.GetString() ?? "";
            if (root.TryGetProperty("active_channel", out var chanEl))
            {
                _channels[remoteName] = chanEl.GetString() ?? "";
            }
            if (root.TryGetProperty("is_radio_repeater", out var repEl))
            {
                _repeaters[remoteName] = repEl.GetBoolean();
            }
            if (root.TryGetProperty("language", out var langEl))
            {
                _languages[remoteName] = langEl.GetString() ?? "en";
            }
        }
    }
}
