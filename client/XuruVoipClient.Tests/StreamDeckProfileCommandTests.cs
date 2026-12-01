using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

/// <summary>
/// The Stream Deck "Voice Command Macro" keys post their text to /api/action (simulate_voice_command),
/// which runs it through <see cref="VoiceCommandService.ParseAndExecute"/>. Every text shipped in the
/// bundled profiles must therefore match a built-in command.
/// </summary>
public class StreamDeckProfileCommandTests
{
    private const string VoiceCommandUuid = "com.xurudragon.xuruvoip.action.voice-command";

    // Channel keys target channels an administrator creates; the default server only has "General"
    private static readonly string[] ServerChannels = { "General", "Alpha", "Beta" };

    private static readonly Dictionary<string, VoiceCommandAction> ExpectedActions = new()
    {
        ["wipe visor"] = VoiceCommandAction.ShipWipeVisor,
        ["toggle visor"] = VoiceCommandAction.VisorToggle,
        ["prepare for landing"] = VoiceCommandAction.ShipPrepareForLanding,
        ["prepare for combat"] = VoiceCommandAction.ShipPrepareForCombat,
        ["open hangar"] = VoiceCommandAction.ShipLandingRequest,
        ["request landing"] = VoiceCommandAction.ShipLandingRequest,
        ["power to shields"] = VoiceCommandAction.ShipPowerShields,
        ["balance shields"] = VoiceCommandAction.ShipShieldsReset,
        ["balance power"] = VoiceCommandAction.ShipPowerReset,
        ["quantum spool"] = VoiceCommandAction.ShipQuantumSpool,
        ["mute proximity"] = VoiceCommandAction.MicMuteProximity,
        ["unmute proximity"] = VoiceCommandAction.MicUnmuteProximity,
        ["set channel to alpha"] = VoiceCommandAction.RadioChannelSwitch,
        ["set channel to beta"] = VoiceCommandAction.RadioChannelSwitch,
        ["voice changer off"] = VoiceCommandAction.VoiceChangerProfile,
        ["voice changer cyborg"] = VoiceCommandAction.VoiceChangerProfile,
    };

    private static string FindProfilesDirectory()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null)
        {
            string candidate = Path.Combine(dir, "streamdeck", "profiles");
            if (Directory.Exists(candidate)) return candidate;
            dir = Path.GetDirectoryName(dir);
        }
        throw new DirectoryNotFoundException("streamdeck/profiles not found above the test output directory");
    }

    private static List<(string Profile, string Command)> LoadProfileCommands()
    {
        var result = new List<(string, string)>();
        foreach (string file in Directory.GetFiles(FindProfilesDirectory(), "manifest.json", SearchOption.AllDirectories))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var keys = doc.RootElement.GetProperty("Rooms").GetProperty("0").GetProperty("Keys");
            foreach (var key in keys.EnumerateObject())
            {
                if (key.Value.GetProperty("Action").GetString() != VoiceCommandUuid) continue;
                string command = key.Value.GetProperty("Settings").GetProperty("command").GetString() ?? "";
                result.Add((file, command));
            }
        }
        return result;
    }

    [Fact]
    public void BundledProfiles_ShouldContainVoiceCommandKeys()
    {
        Assert.NotEmpty(LoadProfileCommands());
    }

    [Fact]
    public void BundledProfiles_EveryVoiceCommandText_ShouldMatchItsExpectedCommand()
    {
        var service = new VoiceCommandService();
        double confidence = new AppConfig().VoiceCommandConfidence;

        foreach (var (profile, command) in LoadProfileCommands())
        {
            Assert.True(ExpectedActions.ContainsKey(command), $"{profile}: unexpected voice command text '{command}'");

            var result = service.ParseAndExecute(command, "en", ServerChannels, confidence);
            Assert.True(result.Action == ExpectedActions[command],
                $"{profile}: '{command}' resolved to {result.Action}, expected {ExpectedActions[command]}");
        }
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("de")]
    [InlineData("ja")]
    public void BundledProfiles_EnglishCommandTexts_ShouldMatchWhateverTheClientLanguage(string language)
    {
        var service = new VoiceCommandService();
        double confidence = new AppConfig().VoiceCommandConfidence;

        foreach (var command in LoadProfileCommands().Select(c => c.Command).Distinct())
        {
            var result = service.ParseAndExecute(command, language, ServerChannels, confidence);
            Assert.True(result.Action == ExpectedActions[command],
                $"'{command}' with language {language} resolved to {result.Action}, expected {ExpectedActions[command]}");
        }
    }
}
