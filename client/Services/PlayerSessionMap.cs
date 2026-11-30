using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;

namespace XuruVoipClient.Services;

/// <summary>
/// Thread-safe map of session IDs (sid) to canonical player names, fed by the position channel
/// (<c>welcome</c>, <c>join</c>, <c>leave</c>) and read by the UDP receive loop to resolve relayed audio senders.
/// </summary>
public class PlayerSessionMap
{
    private readonly ConcurrentDictionary<ushort, string> _names = new();

    public int Count => _names.Count;

    public bool TryGetName(ushort sid, out string name)
    {
        if (sid != 0 && _names.TryGetValue(sid, out var found))
        {
            name = found;
            return true;
        }
        name = "";
        return false;
    }

    public void Set(ushort sid, string name)
    {
        if (sid == 0 || string.IsNullOrEmpty(name)) return;

        // A name can only own one sid: drop stale entries left by a previous session of the same player
        foreach (var kv in _names)
        {
            if (kv.Key != sid && string.Equals(kv.Value, name, StringComparison.OrdinalIgnoreCase))
            {
                _names.TryRemove(new KeyValuePair<ushort, string>(kv.Key, kv.Value));
            }
        }
        _names[sid] = name;
    }

    public void Remove(ushort sid) => _names.TryRemove(sid, out _);

    public void RemoveByName(string name)
    {
        foreach (var kv in _names)
        {
            if (string.Equals(kv.Value, name, StringComparison.OrdinalIgnoreCase))
            {
                _names.TryRemove(new KeyValuePair<ushort, string>(kv.Key, kv.Value));
            }
        }
    }

    public void Clear() => _names.Clear();

    /// <summary>Reads a sid property as an unsigned 16-bit value. Returns 0 when absent or out of range.</summary>
    internal static ushort ReadSid(JsonElement element, string property)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(property, out var sidEl) &&
            sidEl.ValueKind == JsonValueKind.Number &&
            sidEl.TryGetInt32(out int sid) &&
            sid > 0 && sid <= ushort.MaxValue)
        {
            return (ushort)sid;
        }
        return 0;
    }

    /// <summary>
    /// Rebuilds the map from a <c>welcome</c> frame. The local player is not added, so relayed audio
    /// carrying the local sid is treated as unknown and dropped.
    /// </summary>
    /// <returns>The local sid (<c>my_sid</c>, 0 when absent) and canonical name (<c>my_name</c>, null when absent).</returns>
    public (ushort MySid, string? MyName) ApplyWelcome(JsonElement root)
    {
        Clear();
        ushort mySid = ReadSid(root, "my_sid");
        string? myName = null;
        if (root.TryGetProperty("my_name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
        {
            myName = nameEl.GetString();
        }

        if (root.TryGetProperty("players", out var playersEl) && playersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var player in playersEl.EnumerateArray())
            {
                if (player.ValueKind != JsonValueKind.Object) continue;
                if (!player.TryGetProperty("name", out var pNameEl) || pNameEl.ValueKind != JsonValueKind.String) continue;
                string name = pNameEl.GetString() ?? "";
                ushort sid = ReadSid(player, "sid");
                if (sid == 0 || sid == mySid) continue;
                if (myName != null && string.Equals(name, myName, StringComparison.OrdinalIgnoreCase)) continue;
                Set(sid, name);
            }
        }

        return (mySid, myName);
    }

    /// <summary>Applies a <c>join</c> or <c>leave</c> broadcast. Other message types are ignored.</summary>
    public void ApplyServerMessage(JsonElement root, ushort mySid)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var typeEl)) return;
        string? type = typeEl.ValueKind == JsonValueKind.String ? typeEl.GetString() : null;
        string? name = root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
            ? nameEl.GetString()
            : null;
        ushort sid = ReadSid(root, "sid");

        if (type == "join")
        {
            if (sid != 0 && sid != mySid && !string.IsNullOrEmpty(name))
            {
                Set(sid, name);
            }
        }
        else if (type == "leave")
        {
            if (sid != 0) Remove(sid);
            if (!string.IsNullOrEmpty(name)) RemoveByName(name);
        }
    }
}
