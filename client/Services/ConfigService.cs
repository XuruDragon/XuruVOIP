using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using XuruVoipClient.Models;

namespace XuruVoipClient.Services;

public class ConfigService
{
    internal static string ConfigDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XuruVoip");

    internal static string ConfigPath = Path.Combine(ConfigDir, "config.json");

    /// <summary>Prefix marking a secret value protected with DPAPI (CurrentUser scope) in config.json.</summary>
    internal const string ProtectedPrefix = "dpapi:";

    private static readonly byte[] SecretEntropy = Encoding.UTF8.GetBytes("XuruVoip.Config.v1");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Serializes concurrent writers of config.json within this process.</summary>
    private static readonly object SaveLock = new();

    /// <summary>Names of the configuration properties stored encrypted with DPAPI.</summary>
    internal static readonly string[] SecretPropertyNames =
    {
        nameof(AppConfig.ServerPassword),
        nameof(AppConfig.UserPassword),
        nameof(AppConfig.CompanionToken)
    };

    private readonly string _configPath;

    public AppConfig Config { get; private set; } = new();

    public ConfigService() : this(ConfigPath)
    {
    }

    internal ConfigService(string configPath)
    {
        _configPath = configPath;
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                var json = File.ReadAllText(_configPath);
                AppConfig? loaded;
                try
                {
                    loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOpts);
                }
                catch (JsonException jsonEx)
                {
                    string? backup = BackupCorruptFile(_configPath);
                    LogService.Error($"Configuration file is not valid JSON. Backed up to '{backup ?? "(backup failed)"}' and reset to defaults.", jsonEx);
                    Config = CreateDefaultConfig();
                    Save();
                    return;
                }

                Config = loaded ?? new AppConfig();
                Config.PinnedCertificates ??= new();
                bool needsSave = UnprotectSecrets(Config);

                // Clean up ServerAddress if it contains scheme/port or is localhost
                if (!string.IsNullOrEmpty(Config.ServerAddress))
                {
                    string addr = Config.ServerAddress.Trim();
                    if (addr.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
                        addr = addr.Substring(5);
                    else if (addr.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
                        addr = addr.Substring(6);

                    int colonIndex = addr.IndexOf(':');
                    if (colonIndex != -1)
                        addr = addr.Substring(0, colonIndex);
                    int slashIndex = addr.IndexOf('/');
                    if (slashIndex != -1)
                        addr = addr.Substring(0, slashIndex);

                    if (addr.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                        addr = "127.0.0.1";

                    Config.ServerAddress = addr;
                }


                // Migration logic for old OcrRegion height
                if (Config.OcrRegion.Height < 150)
                {
                    Config.OcrRegion = new System.Windows.Rect(Config.OcrRegion.X, Config.OcrRegion.Y, Config.OcrRegion.Width, 200);
                }

                // Migration logic for old key + modifier settings
                if (!string.IsNullOrEmpty(Config.VoiceCommandDoorsModifier) && Config.VoiceCommandDoorsModifier != "None" && !Config.VoiceCommandDoorsKey.Contains("+"))
                {
                    Config.VoiceCommandDoorsKey = $"{Config.VoiceCommandDoorsModifier} + {Config.VoiceCommandDoorsKey}";
                    Config.VoiceCommandDoorsModifier = "None";
                }
                if (!string.IsNullOrEmpty(Config.VoiceCommandLandingRequestModifier) && Config.VoiceCommandLandingRequestModifier != "None" && !Config.VoiceCommandLandingRequestKey.Contains("+"))
                {
                    Config.VoiceCommandLandingRequestKey = $"{Config.VoiceCommandLandingRequestModifier} + {Config.VoiceCommandLandingRequestKey}";
                    Config.VoiceCommandLandingRequestModifier = "None";
                }

                if (string.IsNullOrWhiteSpace(Config.Hwid))
                {
                    Config.Hwid = GetOrCreateHwid();
                    needsSave = true;
                }

                if (MigratePositionSource(Config))
                {
                    LogService.Info("Position Tracking: switched from Game.log Reader to OCR (Star Citizen 4.10+ no longer logs player coordinates).");
                    needsSave = true;
                }

                if (EnsureCompanionToken(Config))
                {
                    needsSave = true;
                }

                if (needsSave)
                {
                    Save();
                }

                LogService.Info("Configuration loaded successfully from: " + _configPath);
            }
            else
            {
                Config = CreateDefaultConfig();
                Save();
                LogService.Info("No configuration found. Created a default configuration at: " + _configPath);
            }
        }
        catch (Exception ex)
        {
            Config = new AppConfig { Hwid = GetOrCreateHwid(), PositionSourceMigrated410 = true };
            EnsureCompanionToken(Config);
            LogService.Error("Failed to load configuration", ex);
        }
    }

    public void Save()
    {
        try
        {
            lock (SaveLock)
            {
                var node = JsonSerializer.SerializeToNode(Config, JsonOpts) as JsonObject
                    ?? throw new InvalidOperationException("Configuration did not serialize to a JSON object.");
                ProtectSecrets(node);
                WriteAtomic(_configPath, node.ToJsonString(JsonOpts));
            }
            LogService.Info("Configuration saved successfully to: " + _configPath);
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to save configuration", ex);
        }
    }

    private static AppConfig CreateDefaultConfig()
    {
        // Auto-generate HWID on first launch
        var config = new AppConfig { Hwid = GetOrCreateHwid(), PositionSourceMigrated410 = true };
        EnsureCompanionToken(config);
        return config;
    }

    /// <summary>
    /// Writes <paramref name="content"/> to a temporary file next to <paramref name="path"/>, flushes it to disk,
    /// then moves it over the destination so an interrupted write never leaves a truncated file behind.
    /// </summary>
    internal static void WriteAtomic(string path, string content)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = path + ".tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(content);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Copies an unreadable configuration file aside as "config.json.corrupt-yyyyMMdd-HHmmss".
    /// Returns the backup path, or null when the copy failed.
    /// </summary>
    internal static string? BackupCorruptFile(string path)
    {
        try
        {
            string basePath = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            string backupPath = basePath;
            int counter = 1;
            while (File.Exists(backupPath))
            {
                backupPath = $"{basePath}-{counter++}";
            }
            File.Copy(path, backupPath);
            return backupPath;
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to back up the corrupt configuration file", ex);
            return null;
        }
    }

    private static void ProtectSecrets(JsonObject node)
    {
        foreach (var name in SecretPropertyNames)
        {
            if (node[name] is JsonValue value && value.TryGetValue(out string? plain) && !string.IsNullOrEmpty(plain))
            {
                node[name] = ProtectSecret(plain);
            }
        }
    }

    /// <summary>
    /// Decrypts DPAPI-protected secrets in place. Returns true when the file must be rewritten
    /// (plaintext secrets to migrate, or protected values that could not be decrypted).
    /// </summary>
    private static bool UnprotectSecrets(AppConfig config)
    {
        bool needsSave = false;
        config.ServerPassword = UnprotectField(config.ServerPassword, nameof(AppConfig.ServerPassword), ref needsSave);
        config.UserPassword = UnprotectField(config.UserPassword, nameof(AppConfig.UserPassword), ref needsSave);
        config.CompanionToken = UnprotectField(config.CompanionToken, nameof(AppConfig.CompanionToken), ref needsSave);
        return needsSave;
    }

    private static string UnprotectField(string? stored, string fieldName, ref bool needsSave)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        if (!stored.StartsWith(ProtectedPrefix, StringComparison.Ordinal))
        {
            // Plaintext value written by an older version: keep it and rewrite it encrypted.
            needsSave = true;
            return stored;
        }
        if (TryUnprotectSecret(stored, out string plain))
        {
            return plain;
        }
        LogService.Error($"Could not decrypt configuration secret '{fieldName}' (the file was probably copied from another Windows account or machine). The value was cleared.");
        needsSave = true;
        return "";
    }

    internal static string ProtectSecret(string plain)
    {
        byte[] data = Encoding.UTF8.GetBytes(plain);
        byte[] protectedData = ProtectedData.Protect(data, SecretEntropy, DataProtectionScope.CurrentUser);
        return ProtectedPrefix + Convert.ToBase64String(protectedData);
    }

    internal static bool TryUnprotectSecret(string stored, out string plain)
    {
        plain = "";
        if (!stored.StartsWith(ProtectedPrefix, StringComparison.Ordinal)) return false;
        try
        {
            byte[] protectedData = Convert.FromBase64String(stored.Substring(ProtectedPrefix.Length));
            byte[] data = ProtectedData.Unprotect(protectedData, SecretEntropy, DataProtectionScope.CurrentUser);
            plain = Encoding.UTF8.GetString(data);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// One-time switch from the Game.log reader to OCR. The Game.log reader used to be the default, but
    /// Star Citizen 4.10 stopped writing player coordinates to Game.log, so it no longer yields a position.
    /// Returns true when the config was changed.
    /// </summary>
    internal static bool MigratePositionSource(AppConfig config)
    {
        if (config.PositionSourceMigrated410) return false;
        config.PositionSourceMigrated410 = true;
        config.UseGrtpr = false;
        return true;
    }

    /// <summary>Generates the companion installation token when it is missing. Returns true when it was generated.</summary>
    public static bool EnsureCompanionToken(AppConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.CompanionToken))
        {
            return false;
        }
        config.CompanionToken = CompanionSecurity.GenerateToken();
        return true;
    }

    private static string GetOrCreateHwid()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine
                .OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue("MachineGuid") as string
                ?? Guid.NewGuid().ToString();
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to get MachineGuid from Registry, falling back to new Guid", ex);
            return Guid.NewGuid().ToString();
        }
    }

    /// <summary>
    /// Extracts embedded eng.traineddata to %AppData%\XuruVoip\tessdata\ when it is missing or when its size
    /// does not match the embedded resource (for example after an interrupted extraction).
    /// </summary>
    public static string EnsureTessdata()
    {
        var tessDir = Path.Combine(ConfigDir, "tessdata");
        var tessFile = Path.Combine(tessDir, "eng.traineddata");

        try
        {
            var asm = System.Reflection.Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream("tessdata/eng.traineddata");
            if (stream == null)
                throw new FileNotFoundException("Embedded tessdata not found. Rebuild the project with eng.traineddata in Resources/tessdata/.");

            if (ExtractIfMissingOrTruncated(stream, tessFile))
            {
                LogService.Info("Successfully extracted embedded tessdata eng.traineddata to: " + tessFile);
            }
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to extract embedded tessdata", ex);
            throw;
        }

        return tessDir; // Tesseract 5.x takes the tessdata folder itself
    }

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="destination"/> through a temporary file, unless the
    /// destination already exists with the same length. Returns true when the file was (re)written.
    /// </summary>
    internal static bool ExtractIfMissingOrTruncated(Stream source, string destination)
    {
        long expectedLength = source.Length;
        var existing = new FileInfo(destination);
        if (existing.Exists && existing.Length == expectedLength)
        {
            return false;
        }

        string? dir = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = destination + ".tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                source.CopyTo(fs);
                fs.Flush(flushToDisk: true);
            }

            long written = new FileInfo(tempPath).Length;
            if (written != expectedLength)
            {
                throw new IOException($"Extracted {written} bytes to '{tempPath}' but expected {expectedLength}.");
            }

            File.Move(tempPath, destination, overwrite: true);
            return true;
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }
}
