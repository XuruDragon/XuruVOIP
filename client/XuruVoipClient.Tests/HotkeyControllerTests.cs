using System.Windows.Input;
using Xunit;
using XuruVoipClient.Controllers;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

/// <summary>
/// Drives <see cref="HotkeyController"/> key events without installing the native hook. Hotkeys use keys
/// without modifiers so the physical keyboard state does not matter.
/// </summary>
public sealed class HotkeyControllerTests : IDisposable
{
    private readonly GlobalKeyHook _keyHook = new();
    private readonly ConfigService _config = new();
    private readonly List<HotkeyAction> _actions = new();
    private readonly List<bool> _voiceKeys = new();
    private int _pttChanges;
    private bool _gameFocused = true;
    private bool _modelReady = true;
    private readonly HotkeyController _controller;

    public HotkeyControllerTests()
    {
        _config.Config.HotkeysOnlyWhenGameFocused = true;
        _config.Config.EnablePttLatch = false;
        _config.Config.EnableVoiceCommands = false;
        _config.Config.PttProximityKey = "F13";
        _config.Config.PttRadioKey = "F14";
        _config.Config.PttProfileKey = "None";
        _config.Config.PttPaKey = "None";
        _config.Config.HelmetToggleKey = "F15";
        _config.Config.MuteProximityKey = "F16";
        _config.Config.VoiceCommandHotkey = "F17";

        _controller = new HotkeyController(_keyHook, _config, () => _modelReady, () => _gameFocused);
        _controller.ActionTriggered += _actions.Add;
        _controller.VoiceCommandHotkey += _voiceKeys.Add;
        _controller.PttStateChanged += () => _pttChanges++;
    }

    public void Dispose() => _keyHook.Dispose();

    private void Press(Key key, bool isDown) => _controller.OnKeyEvent(key, isDown);

    [Theory]
    [InlineData("Ctrl+Shift+F5", Key.F5, true, false, true)]
    [InlineData("alt + page up", Key.PageUp, false, true, false)]
    [InlineData("CapsLock", Key.Capital, false, false, false)]
    [InlineData("None", Key.None, false, false, false)]
    [InlineData("", Key.None, false, false, false)]
    public void ParseHotkey_ShouldReadModifiersAndMainKey(string text, Key key, bool ctrl, bool alt, bool shift)
    {
        Assert.Equal((key, ctrl, alt, shift), HotkeyController.ParseHotkey(text));
    }

    [Fact]
    public void Ptt_HoldMode_ShouldFollowKeyDownAndUp()
    {
        Press(Key.F13, true);
        Assert.True(_controller.IsPttProximityDown);

        Press(Key.F13, false);
        Assert.False(_controller.IsPttProximityDown);
        Assert.Equal(2, _pttChanges);
    }

    [Fact]
    public void Ptt_LatchMode_ShouldToggleOnKeyDownOnly()
    {
        _config.Config.EnablePttLatch = true;

        Press(Key.F14, true);
        Press(Key.F14, false);
        Assert.True(_controller.IsPttRadioDown);

        Press(Key.F14, true);
        Assert.False(_controller.IsPttRadioDown);
    }

    [Fact]
    public void Ptt_ShouldWorkWhenGameIsNotFocused()
    {
        _gameFocused = false;

        Press(Key.F13, true);

        Assert.True(_controller.IsPttProximityDown);
    }

    [Fact]
    public void ActionHotkeys_ShouldBeFilteredOnGameFocus()
    {
        _gameFocused = false;
        Press(Key.F15, true);
        Assert.Empty(_actions);

        _gameFocused = true;
        Press(Key.F15, true);
        Press(Key.F16, true);
        Assert.Equal(new[] { HotkeyAction.ToggleHelmet, HotkeyAction.ToggleMicProximityMute }, _actions);

        _config.Config.HotkeysOnlyWhenGameFocused = false;
        _gameFocused = false;
        Press(Key.F15, true);
        Assert.Equal(3, _actions.Count);
    }

    [Fact]
    public void FailingFocusProbe_ShouldBlockActionHotkeys()
    {
        _controller.GameForegroundProbe = () => throw new InvalidOperationException("probe");

        Press(Key.F15, true);

        Assert.Empty(_actions);
    }

    [Fact]
    public void VoiceCommandHotkey_ShouldRequireTheModel_AndSwallowTheKey()
    {
        _config.Config.EnableVoiceCommands = true;
        _config.Config.VoiceCommandHotkey = "F15";

        Press(Key.F15, true);
        Press(Key.F15, false);
        Assert.Equal(new[] { true, false }, _voiceKeys);
        Assert.Empty(_actions);

        _modelReady = false;
        Press(Key.F15, true);
        Assert.Equal(2, _voiceKeys.Count);
    }
}
