using System;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace XuruVoipClient.Services;

public enum PinCheckResult
{
    /// <summary>No pin existed for the endpoint: the fingerprint has been stored.</summary>
    FirstUse,
    /// <summary>The fingerprint matches the stored pin.</summary>
    Match,
    /// <summary>The fingerprint differs from the stored pin: the connection must be rejected.</summary>
    Mismatch
}

/// <summary>Details of a rejected certificate, used to ask the user whether to trust the new one.</summary>
public sealed record CertificateMismatch(string HostPort, string ExpectedFingerprint, string ActualFingerprint);

/// <summary>
/// Trust on first use (TOFU) certificate pinning for the position channel (doc/protocol.md section 3).
/// Pins are keyed by "host:port" and hold the SHA-256 fingerprint of the certificate DER encoding.
/// </summary>
public static class CertificatePinning
{
    /// <summary>Builds the pin key for an endpoint, e.g. "example.org:8888".</summary>
    public static string GetKey(string host, int port) => $"{host.ToLowerInvariant()}:{port}";

    /// <summary>SHA-256 of the DER bytes as uppercase hex pairs separated by ':'.</summary>
    public static string ComputeFingerprint(byte[] der)
    {
        byte[] hash = SHA256.HashData(der);
        return string.Join(":", Array.ConvertAll(hash, b => b.ToString("X2")));
    }

    /// <summary>
    /// Checks <paramref name="fingerprint"/> against the pin stored for <paramref name="key"/>.
    /// On first use the fingerprint is added to <paramref name="pins"/>.
    /// </summary>
    public static PinCheckResult Check(IDictionary<string, string> pins, string key, string fingerprint, out string? expected)
    {
        if (pins.TryGetValue(key, out var stored) && !string.IsNullOrWhiteSpace(stored))
        {
            expected = stored;
            return string.Equals(stored.Trim(), fingerprint, StringComparison.OrdinalIgnoreCase)
                ? PinCheckResult.Match
                : PinCheckResult.Mismatch;
        }

        expected = null;
        pins[key] = fingerprint;
        return PinCheckResult.FirstUse;
    }

    /// <summary>Replaces the pin for <paramref name="key"/> after the user explicitly trusted a new certificate.</summary>
    public static void Trust(IDictionary<string, string> pins, string key, string fingerprint) => pins[key] = fingerprint;
}
