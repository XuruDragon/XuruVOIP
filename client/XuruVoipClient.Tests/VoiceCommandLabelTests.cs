using System;
using System.Collections.Generic;
using Xunit;
using XuruVoipClient.Models;
using XuruVoipClient.Services;
using XuruVoipClient.ViewModels;

namespace XuruVoipClient.Tests;

public class VoiceCommandLabelTests
{
    private static readonly Func<string, string?> NoResources = _ => null;

    public static IEnumerable<object[]> FixedLabels() => new[]
    {
        new object[] { VoiceCommandAction.MicMuteProximity, "Mute Proximity" },
        new object[] { VoiceCommandAction.MicUnmuteProximity, "Unmute Proximity" },
        new object[] { VoiceCommandAction.MicMuteRadio, "Mute Radio" },
        new object[] { VoiceCommandAction.MicUnmuteRadio, "Unmute Radio" },
        new object[] { VoiceCommandAction.MicMuteProfile, "Mute Profile" },
        new object[] { VoiceCommandAction.MicUnmuteProfile, "Unmute Profile" },
        new object[] { VoiceCommandAction.MicMuteAll, "Mute All" },
        new object[] { VoiceCommandAction.MicUnmuteAll, "Unmute All" },
        new object[] { VoiceCommandAction.ShipPowerToggle, "Toggle Ship Power" },
        new object[] { VoiceCommandAction.ShipDoorsToggle, "Toggle Ship Doors" },
        new object[] { VoiceCommandAction.ShipShieldsFront, "Shields Forward" },
        new object[] { VoiceCommandAction.ShipLandingGearToggle, "Toggle Landing Gear" },
        new object[] { VoiceCommandAction.ShipEnginesToggle, "Toggle Engines" },
        new object[] { VoiceCommandAction.ShipWeaponsToggle, "Toggle Weapons" },
        new object[] { VoiceCommandAction.ShipShieldsToggle, "Toggle Shields" },
        new object[] { VoiceCommandAction.ShipShieldsReset, "Equalize Shields" },
        new object[] { VoiceCommandAction.ShipVtolToggle, "Toggle VTOL" },
        new object[] { VoiceCommandAction.ShipQuantumSpool, "Spool Quantum Drive" },
        new object[] { VoiceCommandAction.ShipCruiseControl, "Toggle Cruise Control" },
        new object[] { VoiceCommandAction.ShipLandingRequest, "Request Landing" },
        new object[] { VoiceCommandAction.ShipFlyMode, "Flight Mode" },
        new object[] { VoiceCommandAction.ShipScanMode, "Scanning Mode" },
        new object[] { VoiceCommandAction.ShipMiningMode, "Mining Mode" },
        new object[] { VoiceCommandAction.ShipSalvageMode, "Salvage Mode" },
        new object[] { VoiceCommandAction.ShipPowerWeapons, "Power Weapons" },
        new object[] { VoiceCommandAction.ShipPowerShields, "Power Shields" },
        new object[] { VoiceCommandAction.ShipPowerEngines, "Power Engines" },
        new object[] { VoiceCommandAction.ShipPowerReset, "Balance Power" },
        new object[] { VoiceCommandAction.ShipDecoy, "Launch Decoy" },
        new object[] { VoiceCommandAction.ShipNoise, "Launch Noise" },
        new object[] { VoiceCommandAction.ShipLights, "Toggle Lights" },
        new object[] { VoiceCommandAction.ShipPrepareForLanding, "Prepare for Landing" },
        new object[] { VoiceCommandAction.ShipPrepareForCombat, "Prepare for Combat" },
    };

    [Theory]
    [MemberData(nameof(FixedLabels))]
    public void FixedActions_MapToTheirLabel(VoiceCommandAction action, string expected)
    {
        var result = new VoiceCommandResult { Action = action };

        Assert.Equal(expected, MainViewModel.GetVoiceCommandActionLabel(result, "Command", NoResources));
    }

    [Fact]
    public void FixedLabelTable_HasExactlyTheExpectedEntries()
    {
        Assert.Equal(33, MainViewModel.VoiceCommandActionLabels.Count);
    }

    [Fact]
    public void VisorToggle_UsesResourceWhenAvailable()
    {
        var result = new VoiceCommandResult { Action = VoiceCommandAction.VisorToggle };

        Assert.Equal("Casque", MainViewModel.GetVoiceCommandActionLabel(
            result, "Command", key => key == "LblHelmetToggle" ? "Casque" : null));
        Assert.Equal("Visor Toggle", MainViewModel.GetVoiceCommandActionLabel(result, "Command", NoResources));
    }

    [Fact]
    public void DynamicActions_UseResultData()
    {
        Assert.Equal("Channel: Alpha", MainViewModel.GetVoiceCommandActionLabel(
            new VoiceCommandResult { Action = VoiceCommandAction.RadioChannelSwitch, TargetChannel = "Alpha" }, "Command", NoResources));
        Assert.Equal("Voice Changer: Robot", MainViewModel.GetVoiceCommandActionLabel(
            new VoiceCommandResult { Action = VoiceCommandAction.VoiceChangerProfile, TargetProfile = "Robot" }, "Command", NoResources));
        Assert.Equal("My Macro", MainViewModel.GetVoiceCommandActionLabel(
            new VoiceCommandResult { Action = VoiceCommandAction.CustomMacro, MatchedMacro = new VoiceMacro { Name = "My Macro" } }, "Command", NoResources));
        Assert.Equal("Custom Macro", MainViewModel.GetVoiceCommandActionLabel(
            new VoiceCommandResult { Action = VoiceCommandAction.CustomMacro }, "Command", NoResources));
    }

    [Theory]
    [InlineData(VoiceCommandAction.ShipTargetHostile)]
    [InlineData(VoiceCommandAction.ShipScreenshot)]
    [InlineData(VoiceCommandAction.ShipWipeVisor)]
    public void UnlabeledActions_UseTheCallerFallback(VoiceCommandAction action)
    {
        var result = new VoiceCommandResult { Action = action };

        Assert.Equal("Command", MainViewModel.GetVoiceCommandActionLabel(result, "Command", NoResources));
        Assert.Equal(action.ToString(), MainViewModel.GetVoiceCommandActionLabel(result, action.ToString(), NoResources));
    }
}
