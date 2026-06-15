using System;
using System.Collections.Generic;
using Xunit;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class VoiceMacroTests
{
    [Fact]
    public void ParseAndExecute_WithMatchingCustomMacro_ShouldTriggerCustomMacroRequestedEvent()
    {
        // GIVEN
        var service = new VoiceCommandService();
        var macros = new List<VoiceMacro>
        {
            new VoiceMacro
            {
                Name = "Landing Mode",
                TriggerPhrase = "prepare for landing",
                Steps = new List<VoiceMacroStep>
                {
                    new VoiceMacroStep { Key = "N", DelayMs = 100 }
                }
            },
            new VoiceMacro
            {
                Name = "Shields Full",
                TriggerPhrase = "shields up",
                Steps = new List<VoiceMacroStep>
                {
                    new VoiceMacroStep { Key = "7", DelayMs = 200 }
                }
            }
        };

        VoiceMacro? triggeredMacro = null;
        service.CustomMacroRequested += (m) =>
        {
            triggeredMacro = m;
        };

        // WHEN: We call ParseAndExecute with a matching phrase
        var result = service.ParseAndExecute("prepare for landing", "en", new List<string> { "Proximity" }, 0.5, macros);

        // THEN: The result action should be CustomMacro, and the event should have fired with the correct macro
        Assert.Equal(VoiceCommandAction.CustomMacro, result.Action);
        Assert.NotNull(result.MatchedMacro);
        Assert.Equal("Landing Mode", result.MatchedMacro.Name);
        Assert.NotNull(triggeredMacro);
        Assert.Equal("Landing Mode", triggeredMacro.Name);
        Assert.Equal("N", triggeredMacro.Steps[0].Key);
    }

    [Fact]
    public void ParseAndExecute_WithNonMatchingPhrase_ShouldNotTriggerCustomMacroRequestedEvent()
    {
        // GIVEN
        var service = new VoiceCommandService();
        var macros = new List<VoiceMacro>
        {
            new VoiceMacro
            {
                Name = "Landing Mode",
                TriggerPhrase = "prepare for landing",
                Steps = new List<VoiceMacroStep>()
            }
        };

        bool triggered = false;
        service.CustomMacroRequested += (m) => triggered = true;

        // WHEN: We call with a phrase that doesn't match
        var result = service.ParseAndExecute("some random command phrase", "en", new List<string> { "Proximity" }, 0.5, macros);

        // THEN: Event should not be triggered, and action should not be CustomMacro
        Assert.NotEqual(VoiceCommandAction.CustomMacro, result.Action);
        Assert.False(triggered);
    }
}
