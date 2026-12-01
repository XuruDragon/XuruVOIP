using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class ConfigServiceRobustnessTests : IDisposable
{
    private readonly string _dir = Path.Combine(TestEnvironment.AppDataDir, "config-robustness-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public ConfigServiceRobustnessTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "config.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void WriteAtomic_ShouldReplaceContentAndLeaveNoTempFile()
    {
        File.WriteAllText(_path, "old content");

        ConfigService.WriteAtomic(_path, "{\"a\":1}");

        Assert.Equal("{\"a\":1}", File.ReadAllText(_path));
        Assert.False(File.Exists(_path + ".tmp"));
    }

    [Fact]
    public void WriteAtomic_ShouldCreateMissingDirectory()
    {
        string nested = Path.Combine(_dir, "sub", "config.json");

        ConfigService.WriteAtomic(nested, "{}");

        Assert.Equal("{}", File.ReadAllText(nested));
    }

    [Fact]
    public void Load_WithCorruptJson_ShouldBackUpFileAndResetToDefaults()
    {
        const string corrupt = "{\"Username\": \"Pilot\", \"ServerAddress\": ";
        File.WriteAllText(_path, corrupt);

        var service = new ConfigService(_path);
        service.Load();

        var backups = Directory.GetFiles(_dir, "config.json.corrupt-*");
        Assert.Single(backups);
        Assert.Equal(corrupt, File.ReadAllText(backups[0]));

        Assert.Equal("", service.Config.Username);
        Assert.False(string.IsNullOrWhiteSpace(service.Config.Hwid));
        Assert.False(string.IsNullOrWhiteSpace(service.Config.CompanionToken));

        // The reset configuration was written back as valid JSON.
        using var doc = JsonDocument.Parse(File.ReadAllText(_path));
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
    }

    [Fact]
    public void Load_WithEmptyHwid_ShouldRegenerateAndPersistIt()
    {
        File.WriteAllText(_path, "{\"Username\": \"Pilot\", \"Hwid\": \"\"}");

        var service = new ConfigService(_path);
        service.Load();

        Assert.Equal("Pilot", service.Config.Username);
        Assert.False(string.IsNullOrWhiteSpace(service.Config.Hwid));

        using var doc = JsonDocument.Parse(File.ReadAllText(_path));
        Assert.Equal(service.Config.Hwid, doc.RootElement.GetProperty("Hwid").GetString());
    }

    [Fact]
    public void Load_WithPlaintextSecrets_ShouldMigrateThemToDpapi()
    {
        File.WriteAllText(_path,
            "{\"Username\": \"Pilot\", \"ServerPassword\": \"server-secret\", \"UserPassword\": \"user-secret\", \"CompanionToken\": \"companion-token-value\"}");

        var service = new ConfigService(_path);
        service.Load();

        // In memory the values stay usable as plain text.
        Assert.Equal("server-secret", service.Config.ServerPassword);
        Assert.Equal("user-secret", service.Config.UserPassword);
        Assert.Equal("companion-token-value", service.Config.CompanionToken);

        // On disk they are encrypted.
        string raw = File.ReadAllText(_path);
        Assert.DoesNotContain("server-secret", raw);
        Assert.DoesNotContain("user-secret", raw);
        Assert.DoesNotContain("companion-token-value", raw);
        using (var doc = JsonDocument.Parse(raw))
        {
            foreach (var name in ConfigService.SecretPropertyNames)
            {
                Assert.StartsWith(ConfigService.ProtectedPrefix, doc.RootElement.GetProperty(name).GetString());
            }
        }

        // A second load decrypts them transparently.
        var reloaded = new ConfigService(_path);
        reloaded.Load();
        Assert.Equal("server-secret", reloaded.Config.ServerPassword);
        Assert.Equal("user-secret", reloaded.Config.UserPassword);
        Assert.Equal("companion-token-value", reloaded.Config.CompanionToken);
    }

    [Fact]
    public void Save_ShouldNotEncryptEmptySecrets()
    {
        var service = new ConfigService(_path);
        service.Load();
        service.Config.ServerPassword = "";
        service.Save();

        using var doc = JsonDocument.Parse(File.ReadAllText(_path));
        Assert.Equal("", doc.RootElement.GetProperty(nameof(AppConfig.ServerPassword)).GetString());
    }

    [Fact]
    public void Load_WithUndecryptableSecret_ShouldClearItAndRegenerateToken()
    {
        File.WriteAllText(_path,
            $"{{\"UserPassword\": \"{ConfigService.ProtectedPrefix}AAAA\", \"CompanionToken\": \"{ConfigService.ProtectedPrefix}not-base64!\"}}");

        var service = new ConfigService(_path);
        service.Load();

        Assert.Equal("", service.Config.UserPassword);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", service.Config.CompanionToken);
    }

    [Fact]
    public void ProtectSecret_ShouldRoundTrip()
    {
        string stored = ConfigService.ProtectSecret("p@ss w0rd é");

        Assert.StartsWith(ConfigService.ProtectedPrefix, stored);
        Assert.True(ConfigService.TryUnprotectSecret(stored, out string plain));
        Assert.Equal("p@ss w0rd é", plain);
        Assert.False(ConfigService.TryUnprotectSecret("plain", out _));
    }

    [Fact]
    public void ExtractIfMissingOrTruncated_ShouldRewriteTruncatedFileAndSkipCompleteOne()
    {
        string target = Path.Combine(_dir, "tessdata", "eng.traineddata");
        byte[] payload = Enumerable.Range(0, 10000).Select(i => (byte)(i % 251)).ToArray();

        // Missing file: extracted.
        Assert.True(ConfigService.ExtractIfMissingOrTruncated(new MemoryStream(payload), target));
        Assert.Equal(payload, File.ReadAllBytes(target));
        Assert.False(File.Exists(target + ".tmp"));

        // Complete file: left untouched.
        Assert.False(ConfigService.ExtractIfMissingOrTruncated(new MemoryStream(payload), target));

        // Truncated file (interrupted extraction): extracted again.
        File.WriteAllBytes(target, payload.Take(1234).ToArray());
        Assert.True(ConfigService.ExtractIfMissingOrTruncated(new MemoryStream(payload), target));
        Assert.Equal(payload, File.ReadAllBytes(target));
    }
}
