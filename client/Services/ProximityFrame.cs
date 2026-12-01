using System.Text.Json;
using XuruVoipClient.Models;

namespace XuruVoipClient.Services;

/// <summary>
/// Client-side copy of the server proximity rule (server/voip/core/proximity.go, RelativeFrame), so the radar,
/// the companion map and call target selection show the same players the server lets you hear.
/// </summary>
public static class ProximityFrame
{
    /// <summary>False only when both shards are known and differ.</summary>
    public static bool SameShard(PlayerPosition a, PlayerPosition b) =>
        string.IsNullOrEmpty(a.Shard) || string.IsNullOrEmpty(b.Shard) ||
        string.Equals(a.Shard, b.Shard, StringComparison.Ordinal);

    /// <summary>
    /// Offset of <paramref name="remote"/> from <paramref name="local"/>, expressed in the local player's frame.
    /// Same container or local zone: local coordinates. Otherwise a shared parent frame (planet or system):
    /// parent coordinates (the direction is approximate when the frames are rotated, the distance is exact).
    /// Returns false when the players are on different shards or share no frame.
    /// </summary>
    public static bool TryGetOffset(PlayerPosition remote, PlayerPosition local, out double dx, out double dy, out double dz)
    {
        dx = dy = dz = 0;
        if (!SameShard(remote, local)) return false;

        bool sameContainer = !string.IsNullOrEmpty(remote.ContainerID) &&
                             string.Equals(remote.ContainerID, local.ContainerID, StringComparison.Ordinal);
        if (sameContainer || string.Equals(remote.Zone, local.Zone, StringComparison.OrdinalIgnoreCase))
        {
            dx = remote.X - local.X;
            dy = remote.Y - local.Y;
            dz = remote.Z - local.Z;
            return true;
        }

        if (remote.HasParent && local.HasParent &&
            string.Equals(remote.ParentZone, local.ParentZone, StringComparison.OrdinalIgnoreCase))
        {
            dx = remote.ParentX - local.ParentX;
            dy = remote.ParentY - local.ParentY;
            dz = remote.ParentZ - local.ParentZ;
            return true;
        }

        return false;
    }

    /// <summary>Reads a "pos" object sent by the server, including the optional parent frame and shard.</summary>
    public static PlayerPosition ParseServerPosition(JsonElement pos)
    {
        static string Str(JsonElement el, string name) =>
            el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        static double Num(JsonElement el, string name) =>
            el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

        return new PlayerPosition
        {
            X = Num(pos, "x"),
            Y = Num(pos, "y"),
            Z = Num(pos, "z"),
            Zone = Str(pos, "zone"),
            ContainerID = Str(pos, "container_id"),
            ContainerName = Str(pos, "container_name"),
            ParentZone = Str(pos, "parent_zone"),
            ParentX = Num(pos, "parent_x"),
            ParentY = Num(pos, "parent_y"),
            ParentZ = Num(pos, "parent_z"),
            Shard = Str(pos, "shard"),
        };
    }
}
