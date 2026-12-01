using System.Text.Json;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Controllers;

/// <summary>Radio channel selection on the position server (implemented by PositionWebSocketService).</summary>
public interface IRadioChannelSender
{
    Task SetChannelAsync(string channel);
}

/// <summary>
/// Radio channels: available list (server channels plus the local intercom channel), active channel, channel
/// switching, and the effective radio distance through repeaters. Must be used on the UI thread, except
/// <see cref="CalculateEffectiveRadioDistance"/> which is also called from the audio receive thread.
/// </summary>
public sealed class RadioController
{
    /// <summary>Maximum distance of a single radio hop, in meters.</summary>
    public const double MaxHopDistance = 8000.0;

    /// <summary>Distance added per relay hop beyond the first, in meters.</summary>
    public const double RelayHopPenalty = 650.0;

    /// <summary>Distance reported when sender and receiver are in different zones.</summary>
    public const double DifferentZoneDistance = 99999.0;

    private readonly ConfigService _config;
    private readonly RemotePlayersStore _remotePlayers;
    private readonly IRadioChannelSender _sender;
    private readonly Func<PlayerPosition> _localPosition;
    private readonly Func<string> _localPlayerName;

    private readonly List<string> _availableChannels = [];
    private string _activeChannel = "";

    /// <param name="config">Live configuration (repeater switch).</param>
    /// <param name="remotePlayers">Remote player positions and repeater flags.</param>
    /// <param name="sender">Position server channel selection.</param>
    /// <param name="localPosition">Last position sent by the local player.</param>
    /// <param name="localPlayerName">Local player name as known by the server.</param>
    public RadioController(
        ConfigService config,
        RemotePlayersStore remotePlayers,
        IRadioChannelSender sender,
        Func<PlayerPosition> localPosition,
        Func<string> localPlayerName)
    {
        _config = config;
        _remotePlayers = remotePlayers;
        _sender = sender;
        _localPosition = localPosition;
        _localPlayerName = localPlayerName;
    }

    /// <summary>Raised with the display name of the active channel when it changed.</summary>
    public event Action<string>? ActiveChannelNameChanged;

    /// <summary>Raised after the list of available channels changed.</summary>
    public event Action? ChannelsChanged;

    public IReadOnlyList<string> AvailableChannels => _availableChannels;

    /// <summary>Active channel id (empty before the welcome message).</summary>
    public string ActiveChannel => _activeChannel;

    private void SetActiveChannelName(string name) => ActiveChannelNameChanged?.Invoke(name);

    /// <summary>Loads the channel list and active channel received in the welcome message.</summary>
    public void ApplyWelcome(IEnumerable<string> channels, string activeChan)
    {
        _availableChannels.Clear();
        _availableChannels.AddRange(channels);
        _activeChannel = activeChan;
        SetActiveChannelName(string.IsNullOrEmpty(activeChan) ? "General" : activeChan);
        ChannelsChanged?.Invoke();
    }

    /// <summary>
    /// Applies the channel part of a server message (local player channel change, channel list update).
    /// Returns true when the message type is handled here.
    /// </summary>
    public bool Apply(string type, JsonElement root, Func<string, bool> isLocalPlayer)
    {
        if (type == "player_channel")
        {
            if (root.TryGetProperty("name", out var nameEl) &&
                root.TryGetProperty("channel", out var chanEl))
            {
                string name = nameEl.GetString() ?? "";
                string channel = chanEl.GetString() ?? "";
                if (isLocalPlayer(name))
                {
                    _activeChannel = channel;
                    string activeChannelName = string.IsNullOrEmpty(channel) ? "General" : channel;
                    SetActiveChannelName(activeChannelName);
                    LogService.Info($"Active channel updated by server: {activeChannelName}");
                }
            }
            return true;
        }
        if (type == "channels_list")
        {
            if (root.TryGetProperty("channels", out var chanEl) && chanEl.ValueKind == JsonValueKind.Array)
            {
                _availableChannels.Clear();
                foreach (var item in chanEl.EnumerateArray())
                {
                    var s = item.GetString();
                    if (s != null) _availableChannels.Add(s);
                }
                if (!_availableChannels.Contains(_activeChannel))
                {
                    _activeChannel = _availableChannels.Contains("General") ? "General" : (_availableChannels.Count > 0 ? _availableChannels[0] : "");
                    SetActiveChannelName(string.IsNullOrEmpty(_activeChannel) ? "General" : _activeChannel);
                }
                LogService.Info($"Available channels list updated by server. Count: {_availableChannels.Count}");
                ChannelsChanged?.Invoke();
            }
            return true;
        }
        return false;
    }

    /// <summary>Switches to the next available channel. Returns false when no channel is available.</summary>
    public async Task<bool> CycleAsync()
    {
        if (_availableChannels.Count == 0) return false;
        int idx = _availableChannels.IndexOf(_activeChannel);
        int nextIdx = (idx + 1) % _availableChannels.Count;
        _activeChannel = _availableChannels[nextIdx];
        SetActiveChannelName(_activeChannel);

        await _sender.SetChannelAsync(_activeChannel);
        return true;
    }

    /// <summary>Switches to <paramref name="channel"/>. Returns false when it is not an available channel.</summary>
    public async Task<bool> ChangeAsync(string channel)
    {
        if (!_availableChannels.Contains(channel)) return false;
        _activeChannel = channel;
        SetActiveChannelName(channel);

        await _sender.SetChannelAsync(channel);
        return true;
    }

    /// <summary>Updates the local intercom channel list when the container changes.</summary>
    public void UpdateIntercomChannels(string oldContainerID, string newContainerID)
    {
        if (oldContainerID == newContainerID) return;

        if (!string.IsNullOrEmpty(oldContainerID))
        {
            string oldIntercom = "Intercom_" + oldContainerID;
            if (_availableChannels.Contains(oldIntercom))
            {
                _availableChannels.Remove(oldIntercom);
                if (_activeChannel == oldIntercom)
                {
                    _activeChannel = "General";
                    SetActiveChannelName("General");
                }
                ChannelsChanged?.Invoke();
            }
        }
        if (!string.IsNullOrEmpty(newContainerID))
        {
            string newIntercom = "Intercom_" + newContainerID;
            if (!_availableChannels.Contains(newIntercom))
            {
                _availableChannels.Add(newIntercom);
                ChannelsChanged?.Invoke();
            }
        }
    }

    /// <summary>
    /// Effective radio distance from <paramref name="senderName"/> to the local player. With repeaters enabled,
    /// the route through repeaters of the same zone that minimizes the longest hop is used (hops up to
    /// <see cref="MaxHopDistance"/>), plus <see cref="RelayHopPenalty"/> per extra hop; without a valid route the
    /// direct distance is returned. Different zones return <see cref="DifferentZoneDistance"/>.
    /// </summary>
    public double CalculateEffectiveRadioDistance(string senderName, PlayerPosition senderPos)
    {
        var localPos = _localPosition();

        // 1. If radio repeaters are disabled globally or on client, or if sender/receiver in different zones, return direct distance or infinity
        if (!_config.Config.EnableRadioRepeaters || senderPos.Zone != localPos.Zone)
        {
            if (senderPos.Zone != localPos.Zone) return DifferentZoneDistance;
            double dx = senderPos.X - localPos.X;
            double dy = senderPos.Y - localPos.Y;
            double dz = senderPos.Z - localPos.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // 2. Identify all possible node positions in the same zone
        var nodes = new List<(string Name, PlayerPosition Pos)>();
        nodes.Add((senderName, senderPos));

        foreach (var kvp in _remotePlayers.Positions)
        {
            string name = kvp.Key;
            PlayerPosition pos = kvp.Value;
            if (name == senderName) continue;

            // Check if this player is a repeater in the same zone
            _remotePlayers.Repeaters.TryGetValue(name, out bool isRep);
            if (isRep && pos.Zone == senderPos.Zone)
            {
                nodes.Add((name, pos));
            }
        }

        // Add local player (destination)
        string localName = _localPlayerName();
        nodes.Add((localName, localPos));

        int n = nodes.Count;

        // Find a path from sender (index 0) to local player (index n-1)
        // that minimizes the maximum hop distance along the path.
        double[] maxHopDist = new double[n];
        int[] parent = new int[n];
        for (int i = 0; i < n; i++)
        {
            maxHopDist[i] = double.MaxValue;
            parent[i] = -1;
        }
        maxHopDist[0] = 0;

        bool[] visited = new bool[n];

        for (int step = 0; step < n; step++)
        {
            // Find unvisited node with minimum maxHopDist
            int u = -1;
            double minDist = double.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (!visited[i] && maxHopDist[i] < minDist)
                {
                    minDist = maxHopDist[i];
                    u = i;
                }
            }

            if (u == -1) break;
            visited[u] = true;

            if (u == n - 1) break;

            // Relax neighbors
            for (int v = 0; v < n; v++)
            {
                if (visited[v]) continue;

                double dx = nodes[u].Pos.X - nodes[v].Pos.X;
                double dy = nodes[u].Pos.Y - nodes[v].Pos.Y;
                double dz = nodes[u].Pos.Z - nodes[v].Pos.Z;
                double edgeDist = Math.Sqrt(dx * dx + dy * dy + dz * dz);

                // Hops must be under 8000m
                if (edgeDist <= MaxHopDistance)
                {
                    double currentMaxHop = Math.Max(maxHopDist[u], edgeDist);
                    if (currentMaxHop < maxHopDist[v])
                    {
                        maxHopDist[v] = currentMaxHop;
                        parent[v] = u;
                    }
                }
            }
        }

        double routedMaxHop = maxHopDist[n - 1];
        if (routedMaxHop > MaxHopDistance)
        {
            // No path under 8000m exists
            double directDx = senderPos.X - localPos.X;
            double directDy = senderPos.Y - localPos.Y;
            double directDz = senderPos.Z - localPos.Z;
            return Math.Sqrt(directDx * directDx + directDy * directDy + directDz * directDz);
        }

        // Trace path to count hops
        int hops = 0;
        int curr = n - 1;
        while (curr != 0 && parent[curr] != -1)
        {
            hops++;
            curr = parent[curr];
        }

        double penalty = hops > 1 ? RelayHopPenalty * (hops - 1) : 0.0;
        return routedMaxHop + penalty;
    }
}
