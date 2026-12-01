using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace XuruVoipClient.Services;

/// <summary>Session change reported by <see cref="GameLogSessionTracker.ProcessLine"/>.</summary>
public enum GameLogSessionEvent
{
    /// <summary>The line did not change the session state.</summary>
    None,

    /// <summary>The player joined a persistent universe server ("Join PU"): the previous position is stale.</summary>
    JoinedWorld,

    /// <summary>The shard id changed without a new join ("Update Shard Id").</summary>
    ShardChanged,

    /// <summary>The player left the game world (PU channel disconnected or game quit).</summary>
    LeftWorld,

    /// <summary>The state was rebuilt from existing log content (no live event).</summary>
    Recovered
}

/// <summary>Immutable snapshot of the Game.log session state, passed with session change notifications.</summary>
public sealed record GameLogSessionSnapshot(GameLogSessionEvent Kind, string Shard, bool InWorld, bool SessionEnded);

/// <summary>
/// Extracts the game session state from Star Citizen Game.log lines: current shard and whether the player is in
/// the game world. Fed line by line; not thread-safe (the caller serializes access).
/// </summary>
public sealed class GameLogSessionTracker
{
    // <Join PU> address[34.156.96.28] port[64381] shard[pub_euw1b_13165946_420] locationId[...]
    private static readonly Regex JoinShardRegex = new(
        @"\bshard\[(?<shard>[^\]\s]*)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // <Update Shard Id> New Shard Id: pub_euw1b_13165946_420. Old Shard Id
    private static readonly Regex UpdateShardRegex = new(
        @"New\s+Shard\s+Id:\s*(?<shard>[A-Za-z0-9_\-]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex GameRulesRegex = new(
        @"\bgamerules=""(?<rules>[^""]*)""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex RemoteAddrRegex = new(
        @"\bremoteAddr=(?<addr>\S+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // <Expect Incoming Connection> session=... nickname="XuruDragon" playerGEID=...
    private static readonly Regex NicknameRegex = new(
        @"\bnickname=""(?<nick>[^""]+)""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // <Legacy login response> [CIG-net] User Login Success - Handle[XuruDragon] - Time[...]
    private static readonly Regex LoginHandleRegex = new(
        @"\bHandle\[(?<nick>[^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Current shard id, empty when unknown or after leaving the game world.</summary>
    public string Shard { get; private set; } = "";

    /// <summary>True between a "Join PU" (or shard update) and the end of that session.</summary>
    public bool InWorld { get; private set; }

    /// <summary>True when a session was seen and it ended (left the world) with no join since.</summary>
    public bool SessionEnded { get; private set; }

    /// <summary>
    /// Nickname (handle) of the local player, read from the login and connection lines; empty when unknown.
    /// Kept when leaving the world (same game process), forgotten by <see cref="Reset"/>.
    /// </summary>
    public string LocalNickname { get; private set; } = "";

    /// <summary>Snapshot of the current state tagged with <paramref name="kind"/>.</summary>
    public GameLogSessionSnapshot Snapshot(GameLogSessionEvent kind) => new(kind, Shard, InWorld, SessionEnded);

    /// <summary>Forgets the session (log closed or game exited).</summary>
    public void Reset()
    {
        Shard = "";
        InWorld = false;
        SessionEnded = false;
        LocalNickname = "";
    }

    /// <summary>
    /// Rebuilds the state from existing log content, without reporting individual events: only the latest
    /// session matters (its shard and whether it already ended).
    /// </summary>
    public void Recover(IEnumerable<string> lines)
    {
        Reset();
        foreach (var line in lines)
        {
            ProcessLine(line);
        }
    }

    /// <summary>Updates the state from one log line and returns what changed.</summary>
    public GameLogSessionEvent ProcessLine(string line)
    {
        if (string.IsNullOrEmpty(line) || line.IndexOf('<') < 0) return GameLogSessionEvent.None;

        if (line.Contains("<Join PU>", StringComparison.Ordinal))
        {
            var m = JoinShardRegex.Match(line);
            Shard = m.Success ? m.Groups["shard"].Value : "";
            InWorld = true;
            SessionEnded = false;
            return GameLogSessionEvent.JoinedWorld;
        }

        if (line.Contains("<Update Shard Id>", StringComparison.Ordinal))
        {
            var m = UpdateShardRegex.Match(line);
            if (!m.Success) return GameLogSessionEvent.None;
            string shard = m.Groups["shard"].Value;
            bool changed = !string.Equals(shard, Shard, StringComparison.Ordinal) || !InWorld;
            Shard = shard;
            InWorld = true;
            SessionEnded = false;
            return changed ? GameLogSessionEvent.ShardChanged : GameLogSessionEvent.None;
        }

        if (line.Contains("<Channel Disconnected>", StringComparison.Ordinal))
        {
            if (!InWorld || !IsWorldChannel(line)) return GameLogSessionEvent.None;
            return LeaveWorld();
        }

        if (line.Contains("<SystemQuit>", StringComparison.Ordinal))
        {
            if (!InWorld) return GameLogSessionEvent.None;
            return LeaveWorld();
        }

        // The local nickname does not change the session state: it is recorded without reporting an event
        if (line.Contains("<Legacy login response>", StringComparison.Ordinal))
        {
            var m = LoginHandleRegex.Match(line);
            if (m.Success) LocalNickname = m.Groups["nick"].Value.Trim();
        }
        else if (line.Contains("<Expect Incoming Connection>", StringComparison.Ordinal)
            || line.Contains("<Channel Created>", StringComparison.Ordinal))
        {
            var m = NicknameRegex.Match(line);
            if (m.Success) LocalNickname = m.Groups["nick"].Value.Trim();
        }

        return GameLogSessionEvent.None;
    }

    private GameLogSessionEvent LeaveWorld()
    {
        Shard = "";
        InWorld = false;
        SessionEnded = true;
        return GameLogSessionEvent.LeftWorld;
    }

    /// <summary>
    /// True when a disconnected channel is the game world (PU) channel. The frontend (menu) channels closed right
    /// before joining a PU use gamerules="SC_Frontend" and a local remote address, and are ignored.
    /// </summary>
    internal static bool IsWorldChannel(string line)
    {
        var rules = GameRulesRegex.Match(line);
        if (rules.Success && string.Equals(rules.Groups["rules"].Value, "SC_Default", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var addr = RemoteAddrRegex.Match(line);
        return addr.Success && !addr.Groups["addr"].Value.StartsWith("<local>", StringComparison.OrdinalIgnoreCase);
    }
}
