using System;
using System.Reflection;

namespace XuruVoipClient.Services;

/// <summary>
/// Wire protocol constants shared by the position (WebSocket) and audio (UDP) channels.
/// See doc/protocol.md for the authoritative specification.
/// </summary>
public static class Protocol
{
    /// <summary>Protocol version implemented by this client.</summary>
    public const int Version = 2;

    /// <summary>WebSocket close code used by the server after a version error.</summary>
    public const int VersionErrorCloseCode = 4001;

    private static readonly Lazy<string> ClientVersionLazy = new(ResolveClientVersion);

    /// <summary>Application version of the client, sent as <c>client_version</c> in <c>join</c>.</summary>
    public static string ClientVersion => ClientVersionLazy.Value;

    private static string ResolveClientVersion()
    {
        var asm = typeof(Protocol).Assembly;
        string? informational = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            // Strip build metadata such as "+<commit sha>" appended by the SDK
            int plus = informational.IndexOf('+');
            return plus > 0 ? informational.Substring(0, plus) : informational;
        }

        var version = asm.GetName().Version;
        return version != null ? $"{version.Major}.{version.Minor}.{version.Build}" : "0.0.0";
    }
}

/// <summary>
/// Maps server error reasons (WebSocket <c>error.reason</c> and UDP register reject reasons)
/// to localized resource keys, and classifies which errors must not trigger auto-reconnect.
/// </summary>
public static class ConnectionErrorMapper
{
    public const string ReasonUnsupportedVersion = "unsupported_version";
    public const string ReasonServerOutdated = "server_outdated";
    public const string ReasonInvalidName = "invalid_name";

    public const string KeyUnsupportedVersion = "ErrorUnsupportedVersion";
    public const string KeyServerOutdated = "ErrorServerOutdated";
    public const string KeyInvalidName = "ErrorInvalidName";
    public const string KeyNoTicket = "ErrorNoTicket";
    public const string KeyUnknown = "ErrorUnknown";

    /// <summary>Message set by the position service when the welcome frame carries no audio ticket.</summary>
    public const string NoTicketMessage = "Server did not provide an audio ticket.";

    /// <summary>Returns the resource key describing a failed position channel connection.</summary>
    public static string GetResourceKey(string? reason, string? message)
    {
        if (!string.IsNullOrEmpty(reason))
        {
            return reason switch
            {
                "invalid_server_password" => "ErrorInvalidToken",
                "invalid_token" => "ErrorInvalidToken",
                "server_full" => "ErrorServerFull",
                "invalid_password" => "ErrorInvalidPassword",
                "player_banned" => "ErrorPlayerBanned",
                "db_error" => "ErrorDbError",
                ReasonUnsupportedVersion => KeyUnsupportedVersion,
                ReasonServerOutdated => KeyServerOutdated,
                ReasonInvalidName => KeyInvalidName,
                _ => KeyUnknown
            };
        }

        return message == NoTicketMessage ? KeyNoTicket : KeyUnknown;
    }

    /// <summary>
    /// True when retrying the connection cannot succeed without user action
    /// (client or server update, or a name change).
    /// </summary>
    public static bool IsFatalReason(string? reason) =>
        reason == ReasonUnsupportedVersion || reason == ReasonServerOutdated || reason == ReasonInvalidName;

    /// <summary>
    /// Converts the accepted protocol range of a UDP register reject (reason 2) into the matching
    /// WebSocket error reason: client too old or server too old.
    /// </summary>
    public static string GetVersionReason(int clientProtocol, int minProtocol, int maxProtocol) =>
        clientProtocol > maxProtocol ? ReasonServerOutdated : ReasonUnsupportedVersion;
}
