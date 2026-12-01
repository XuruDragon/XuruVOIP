using System;
using System.Collections.Generic;
using System.Globalization;

namespace XuruVoipClient.Services;

/// <summary>
/// Semantic version (https://semver.org, 2.0.0) with up to four numeric components so that
/// Windows style versions such as 1.2.3.0 compare equal to 1.2.3. Build metadata ("+...") is ignored.
/// A prerelease (for example 1.0.0-RC1) always has a lower precedence than its final release.
/// </summary>
public sealed class AppVersion : IComparable<AppVersion>
{
    /// <summary>Prerelease label used by local builds that were not produced by the release pipeline.</summary>
    public const string DevLabel = "dev";

    private readonly ulong[] _numbers;
    private readonly string[] _prerelease;

    private AppVersion(ulong[] numbers, string[] prerelease)
    {
        _numbers = numbers;
        _prerelease = prerelease;
    }

    public ulong Major => _numbers[0];
    public ulong Minor => _numbers[1];
    public ulong Patch => _numbers[2];
    public ulong Revision => _numbers[3];
    public IReadOnlyList<string> Prerelease => _prerelease;
    public bool IsPrerelease => _prerelease.Length > 0;

    /// <summary>True for a local development build (version 0.0.0-dev, the csproj default).</summary>
    public bool IsDevBuild =>
        Major == 0 && Minor == 0 && Patch == 0 && Revision == 0 &&
        _prerelease.Length == 1 && string.Equals(_prerelease[0], DevLabel, StringComparison.OrdinalIgnoreCase);

    /// <summary>Parses "v1.2.3", "1.2.3-RC1", "1.2.3-beta.2+sha" or "1.2.3.4". Returns false for anything else.</summary>
    public static bool TryParse(string? text, out AppVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        string s = text.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
            s = s.Substring(1);

        int plus = s.IndexOf('+');
        if (plus >= 0)
            s = s.Substring(0, plus);

        string core = s;
        var prerelease = Array.Empty<string>();
        int dash = s.IndexOf('-');
        if (dash >= 0)
        {
            core = s.Substring(0, dash);
            string pre = s.Substring(dash + 1);
            if (pre.Length == 0)
                return false;
            prerelease = pre.Split('.');
            foreach (string id in prerelease)
            {
                if (id.Length == 0 || !IsIdentifier(id))
                    return false;
            }
        }

        string[] parts = core.Split('.');
        if (core.Length == 0 || parts.Length > 4)
            return false;

        var numbers = new ulong[4];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!IsDigits(parts[i]) ||
                !ulong.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                return false;
        }

        version = new AppVersion(numbers, prerelease);
        return true;
    }

    public int CompareTo(AppVersion? other)
    {
        if (other is null)
            return 1;

        for (int i = 0; i < 4; i++)
        {
            int c = _numbers[i].CompareTo(other._numbers[i]);
            if (c != 0)
                return c;
        }

        if (_prerelease.Length == 0 && other._prerelease.Length == 0)
            return 0;
        if (_prerelease.Length == 0)
            return 1;
        if (other._prerelease.Length == 0)
            return -1;

        int n = Math.Min(_prerelease.Length, other._prerelease.Length);
        for (int i = 0; i < n; i++)
        {
            int c = CompareIdentifier(_prerelease[i], other._prerelease[i]);
            if (c != 0)
                return c;
        }
        return _prerelease.Length.CompareTo(other._prerelease.Length);
    }

    /// <summary>Returns the version without build metadata, for example "1.2.3" or "1.2.3-RC1".</summary>
    public override string ToString()
    {
        string core = Revision > 0 ? $"{Major}.{Minor}.{Patch}.{Revision}" : $"{Major}.{Minor}.{Patch}";
        return _prerelease.Length > 0 ? $"{core}-{string.Join('.', _prerelease)}" : core;
    }

    private static int CompareIdentifier(string a, string b)
    {
        bool aNum = IsDigits(a);
        bool bNum = IsDigits(b);
        if (aNum && bNum)
        {
            // Numeric identifiers compare numerically; trim leading zeros and compare by length to avoid overflow.
            string at = a.TrimStart('0');
            string bt = b.TrimStart('0');
            if (at.Length != bt.Length)
                return at.Length.CompareTo(bt.Length);
            return string.CompareOrdinal(at, bt) switch { < 0 => -1, > 0 => 1, _ => 0 };
        }
        if (aNum)
            return -1;
        if (bNum)
            return 1;
        return string.CompareOrdinal(a, b) switch { < 0 => -1, > 0 => 1, _ => 0 };
    }

    private static bool IsDigits(string s)
    {
        if (s.Length == 0)
            return false;
        foreach (char c in s)
        {
            if (c < '0' || c > '9')
                return false;
        }
        return true;
    }

    private static bool IsIdentifier(string s)
    {
        foreach (char c in s)
        {
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-';
            if (!ok)
                return false;
        }
        return true;
    }
}
