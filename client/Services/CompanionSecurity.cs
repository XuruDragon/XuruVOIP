using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace XuruVoipClient.Services;

/// <summary>
/// Pure validation helpers for the Companion HTTP API (see doc/protocol.md, section 4).
/// </summary>
public static class CompanionSecurity
{
    public const string ClientHeader = "X-XuruVoip-Client";
    public const string TokenHeader = "X-XuruVoip-Token";

    public const double MinVolume = 0.0;
    public const double MaxVolume = 100.0;
    public const double MinNoiseGateThresholdDb = -60.0;
    public const double MaxNoiseGateThresholdDb = 0.0;
    public const double MinExertion = 0.0;
    public const double MaxExertion = 1.0;

    /// <summary>Generates a random 256-bit token encoded as base64url without padding.</summary>
    public static string GenerateToken()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    /// <summary>Compares two tokens in constant time (for equal lengths).</summary>
    public static bool TokensEqual(string? provided, string? expected)
    {
        if (string.IsNullOrEmpty(provided) || string.IsNullOrEmpty(expected))
        {
            return false;
        }
        byte[] a = Encoding.UTF8.GetBytes(provided);
        byte[] b = Encoding.UTF8.GetBytes(expected);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>
    /// Returns true when the Host header is "localhost" or an IP literal (IPv4 dotted quad or bracketed IPv6),
    /// optionally followed by ":port".
    /// </summary>
    public static bool IsValidHost(string? host)
    {
        if (string.IsNullOrEmpty(host) || host.Length > 255)
        {
            return false;
        }

        string name;
        string? port = null;

        if (host[0] == '[')
        {
            int close = host.IndexOf(']');
            if (close < 0)
            {
                return false;
            }
            string inner = host.Substring(1, close - 1);
            string rest = host.Substring(close + 1);
            if (rest.Length > 0)
            {
                if (rest[0] != ':')
                {
                    return false;
                }
                port = rest.Substring(1);
            }
            if (inner.Length == 0 || inner.Contains('%')
                || !IPAddress.TryParse(inner, out var v6)
                || v6.AddressFamily != AddressFamily.InterNetworkV6)
            {
                return false;
            }
            return port == null || IsValidPort(port);
        }

        int colon = host.IndexOf(':');
        if (colon >= 0)
        {
            if (host.IndexOf(':', colon + 1) >= 0)
            {
                return false;
            }
            name = host.Substring(0, colon);
            port = host.Substring(colon + 1);
        }
        else
        {
            name = host;
        }

        if (port != null && !IsValidPort(port))
        {
            return false;
        }

        return name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IsIPv4Literal(name);
    }

    /// <summary>Returns true when the Origin header is absent or equals "http://" + Host.</summary>
    public static bool IsValidOrigin(string? origin, string? host)
    {
        if (origin == null)
        {
            return true;
        }
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }
        return string.Equals(origin, "http://" + host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns true when an /api/* request is authorized: a non-empty client header is always required,
    /// and callers that are not on the same machine must also present the installation token.
    /// </summary>
    public static bool IsAuthorized(string? clientHeader, string? tokenHeader, string? expectedToken, bool isLoopbackCaller)
    {
        if (string.IsNullOrWhiteSpace(clientHeader))
        {
            return false;
        }
        if (isLoopbackCaller)
        {
            return true;
        }
        return TokensEqual(tokenHeader, expectedToken);
    }

    /// <summary>Returns true for the IPv4 or IPv6 loopback address, including IPv4-mapped IPv6 loopback.</summary>
    public static bool IsLoopbackAddress(IPAddress? address)
    {
        if (address == null)
        {
            return false;
        }
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        return IPAddress.IsLoopback(address);
    }

    /// <summary>Returns true when the remote end point of a connection is on the same machine.</summary>
    public static bool IsLoopbackEndPoint(EndPoint? endPoint)
    {
        return endPoint is IPEndPoint ip && IsLoopbackAddress(ip.Address);
    }

    /// <summary>
    /// Returns true when the Content-Type media type is application/json. A charset parameter is allowed
    /// and must be UTF-8 when present.
    /// </summary>
    public static bool IsJsonContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }
        string[] parts = contentType.Split(';');
        if (!parts[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        for (int i = 1; i < parts.Length; i++)
        {
            string param = parts[i].Trim();
            if (param.Length == 0)
            {
                continue;
            }
            int eq = param.IndexOf('=');
            if (eq <= 0)
            {
                return false;
            }
            string name = param.Substring(0, eq).Trim();
            string value = param.Substring(eq + 1).Trim().Trim('"');
            if (name.Equals("charset", StringComparison.OrdinalIgnoreCase)
                && !value.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
                && !value.Equals("utf8", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Clamps a value to [min, max]. Returns false for NaN or infinity.</summary>
    public static bool TryClamp(double value, double min, double max, out double clamped)
    {
        if (!double.IsFinite(value))
        {
            clamped = 0;
            return false;
        }
        clamped = Math.Clamp(value, min, max);
        return true;
    }

    public static bool TryClampVolume(double value, out double clamped) =>
        TryClamp(value, MinVolume, MaxVolume, out clamped);

    public static bool TryClampNoiseGateThreshold(double value, out double clamped) =>
        TryClamp(value, MinNoiseGateThresholdDb, MaxNoiseGateThresholdDb, out clamped);

    public static bool TryClampExertion(double value, out double clamped) =>
        TryClamp(value, MinExertion, MaxExertion, out clamped);

    /// <summary>Maps an invalid configured port to the default port.</summary>
    public static int NormalizePort(int port) => port <= 0 || port > 65535 ? 8891 : port;

    private static bool IsValidPort(string port)
    {
        if (port.Length == 0 || port.Length > 5)
        {
            return false;
        }
        foreach (char c in port)
        {
            if (c < '0' || c > '9')
            {
                return false;
            }
        }
        int value = int.Parse(port, CultureInfo.InvariantCulture);
        return value >= 1 && value <= 65535;
    }

    private static bool IsIPv4Literal(string name)
    {
        string[] parts = name.Split('.');
        if (parts.Length != 4)
        {
            return false;
        }
        foreach (string part in parts)
        {
            if (part.Length == 0 || part.Length > 3)
            {
                return false;
            }
            foreach (char c in part)
            {
                if (c < '0' || c > '9')
                {
                    return false;
                }
            }
            if (int.Parse(part, CultureInfo.InvariantCulture) > 255)
            {
                return false;
            }
        }
        return true;
    }
}
