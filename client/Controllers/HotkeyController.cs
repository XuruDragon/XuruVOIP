using System.Windows.Input;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Controllers;

/// <summary>Toggle and action hotkeys handled by the owner of a <see cref="HotkeyController"/>.</summary>
public enum HotkeyAction
{
    InitiateHail,
    AcceptHail,
    DeclineHail,
    ToggleHelmet,
    CycleRadioChannel,
    ToggleWhisperMode,
    ToggleMicProximityMute,
    ToggleMicRadioMute,
    ToggleMicProfileMute,
    ToggleAudioProximityMute,
    ToggleAudioRadioMute,
    ToggleAudioProfileMute,
}

/// <summary>
/// Global keyboard hotkeys: matches key hook events against the configured hotkeys, keeps the push-to-talk
/// state (hold or latch mode) and filters toggle and action hotkeys on game focus. The resulting actions are
/// raised as events on the thread of the key hook.
/// </summary>
public sealed class HotkeyController
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    private readonly GlobalKeyHook _keyHook;
    private readonly ConfigService _config;
    private readonly Func<bool> _isVoiceModelReady;

    private bool _isPttProximityDown = false;
    private bool _isPttRadioDown = false;
    private bool _isPttProfileDown = false;
    private bool _isPttPaDown = false;

    /// <param name="keyHook">Low level keyboard hook (installed by <see cref="Start"/>).</param>
    /// <param name="config">Live configuration (read on each key event).</param>
    /// <param name="isVoiceModelReady">True when the speech model is loaded (voice command hotkey).</param>
    /// <param name="gameForegroundProbe">Tells whether the Star Citizen window is in the foreground.</param>
    public HotkeyController(GlobalKeyHook keyHook, ConfigService config, Func<bool> isVoiceModelReady, Func<bool> gameForegroundProbe)
    {
        _keyHook = keyHook;
        _config = config;
        _isVoiceModelReady = isVoiceModelReady;
        GameForegroundProbe = gameForegroundProbe;
    }

    /// <summary>Raised when the voice command hotkey is pressed (true) or released (false).</summary>
    public event Action<bool>? VoiceCommandHotkey;

    /// <summary>Raised after a push-to-talk state changed.</summary>
    public event Action? PttStateChanged;

    /// <summary>Raised for a toggle or action hotkey.</summary>
    public event Action<HotkeyAction>? ActionTriggered;

    /// <summary>Tells whether the Star Citizen window is in the foreground. Replaceable for tests.</summary>
    public Func<bool> GameForegroundProbe { get; set; }

    public bool IsPttProximityDown => _isPttProximityDown;
    public bool IsPttRadioDown => _isPttRadioDown;
    public bool IsPttProfileDown => _isPttProfileDown;

    /// <summary>Ship PA push-to-talk state; also settable by the companion app.</summary>
    public bool IsPttPaDown
    {
        get => _isPttPaDown;
        set => _isPttPaDown = value;
    }

    /// <summary>Applies the settings, subscribes to the key hook and installs it.</summary>
    public void Start()
    {
        ApplySettings();
        _keyHook.KeyEvent += OnKeyEvent;
        _keyHook.Install();
    }

    /// <summary>Applies the hotkey related settings to the key hook.</summary>
    public void ApplySettings()
    {
        _keyHook.IgnoreInjectedKeys = !_config.Config.AllowInjectedHotkeys;
    }

    internal static (Key MainKey, bool Ctrl, bool Alt, bool Shift) ParseHotkey(string hotkeyStr)
    {
        if (string.IsNullOrWhiteSpace(hotkeyStr) || hotkeyStr.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            return (Key.None, false, false, false);
        }

        var parts = hotkeyStr.Split('+').Select(p => p.Trim()).ToList();
        bool ctrl = false;
        bool alt = false;
        bool shift = false;
        Key mainKey = Key.None;

        foreach (var part in parts)
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
                ctrl = true;
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                alt = true;
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                shift = true;
            else
            {
                if (Enum.TryParse<Key>(part, true, out var key))
                {
                    mainKey = key;
                }
                else
                {
                    string sanitized = part.Replace(" ", "");
                    if (Enum.TryParse<Key>(sanitized, true, out key))
                    {
                        mainKey = key;
                    }
                }
            }
        }

        return (mainKey, ctrl, alt, shift);
    }

    private bool IsHotkeyTriggered(string hotkeyString, Key pressedKey)
    {
        if (string.IsNullOrEmpty(hotkeyString) || hotkeyString.Equals("None", StringComparison.OrdinalIgnoreCase))
            return false;

        var (mainKey, ctrl, alt, shift) = ParseHotkey(hotkeyString);
        if (pressedKey != mainKey) return false;

        bool ctrlDown = _keyHook.MockCtrlPressed || (GetKeyState(0x11) & 0x8000) != 0;
        bool altDown = _keyHook.MockAltPressed || (GetKeyState(0x12) & 0x8000) != 0;
        bool shiftDown = _keyHook.MockShiftPressed || (GetKeyState(0x10) & 0x8000) != 0;

        return (ctrl == ctrlDown) && (alt == altDown) && (shift == shiftDown);
    }

    private static bool IsHotkeyMainKey(string hotkeyString, Key pressedKey)
    {
        if (string.IsNullOrEmpty(hotkeyString) || hotkeyString.Equals("None", StringComparison.OrdinalIgnoreCase))
            return false;

        var (mainKey, _, _, _) = ParseHotkey(hotkeyString);
        return pressedKey == mainKey;
    }

    /// <summary>
    /// Toggle and action hotkeys (everything except push-to-talk) only fire while the game is focused
    /// when <see cref="AppConfig.HotkeysOnlyWhenGameFocused"/> is enabled.
    /// </summary>
    private bool AreActionHotkeysAllowed(AppConfig cfg)
    {
        if (!cfg.HotkeysOnlyWhenGameFocused) return true;
        try
        {
            return GameForegroundProbe();
        }
        catch (Exception ex)
        {
            LogService.Error("Game focus check failed", ex);
            return false;
        }
    }

    private void Trigger(HotkeyAction action) => ActionTriggered?.Invoke(action);

    internal void OnKeyEvent(Key key, bool isDown)
    {
        var cfg = _config.Config;

        if (cfg.EnableVoiceCommands)
        {
            if (isDown && IsHotkeyTriggered(cfg.VoiceCommandHotkey, key))
            {
                if (_isVoiceModelReady() && AreActionHotkeysAllowed(cfg))
                {
                    VoiceCommandHotkey?.Invoke(true);
                }
                return;
            }
            else if (!isDown && IsHotkeyMainKey(cfg.VoiceCommandHotkey, key))
            {
                if (_isVoiceModelReady())
                {
                    VoiceCommandHotkey?.Invoke(false);
                }
                return;
            }
        }

        if (isDown)
        {
            if (IsHotkeyTriggered(cfg.PttProximityKey, key))
            {
                _isPttProximityDown = cfg.EnablePttLatch ? !_isPttProximityDown : true;
                PttStateChanged?.Invoke();
            }
            else if (IsHotkeyTriggered(cfg.PttRadioKey, key))
            {
                _isPttRadioDown = cfg.EnablePttLatch ? !_isPttRadioDown : true;
                PttStateChanged?.Invoke();
            }
            else if (IsHotkeyTriggered(cfg.PttProfileKey, key))
            {
                _isPttProfileDown = cfg.EnablePttLatch ? !_isPttProfileDown : true;
                PttStateChanged?.Invoke();
            }
            else if (IsHotkeyTriggered(cfg.PttPaKey, key))
            {
                _isPttPaDown = cfg.EnablePttLatch ? !_isPttPaDown : true;
                PttStateChanged?.Invoke();
            }
            else if (!AreActionHotkeysAllowed(cfg))
            {
                // Toggle and action hotkeys are ignored while another application is in the foreground.
            }
            else if (IsHotkeyTriggered(cfg.InitiateHailKey, key))
            {
                Trigger(HotkeyAction.InitiateHail);
            }
            else if (IsHotkeyTriggered(cfg.AcceptHailKey, key))
            {
                Trigger(HotkeyAction.AcceptHail);
            }
            else if (IsHotkeyTriggered(cfg.DeclineHailKey, key))
            {
                Trigger(HotkeyAction.DeclineHail);
            }
            else if (IsHotkeyTriggered(cfg.HelmetToggleKey, key))
            {
                Trigger(HotkeyAction.ToggleHelmet);
            }
            else if (IsHotkeyTriggered(cfg.RadioCycleKey, key))
            {
                Trigger(HotkeyAction.CycleRadioChannel);
            }
            else if (IsHotkeyTriggered(cfg.WhisperModeHotkey, key))
            {
                Trigger(HotkeyAction.ToggleWhisperMode);
            }
            else if (IsHotkeyTriggered(cfg.MuteProximityKey, key))
            {
                Trigger(HotkeyAction.ToggleMicProximityMute);
            }
            else if (IsHotkeyTriggered(cfg.MuteRadioKey, key))
            {
                Trigger(HotkeyAction.ToggleMicRadioMute);
            }
            else if (IsHotkeyTriggered(cfg.MuteProfileKey, key))
            {
                Trigger(HotkeyAction.ToggleMicProfileMute);
            }
            else if (IsHotkeyTriggered(cfg.MuteAudioProximityKey, key))
            {
                Trigger(HotkeyAction.ToggleAudioProximityMute);
            }
            else if (IsHotkeyTriggered(cfg.MuteAudioRadioKey, key))
            {
                Trigger(HotkeyAction.ToggleAudioRadioMute);
            }
            else if (IsHotkeyTriggered(cfg.MuteAudioProfileKey, key))
            {
                Trigger(HotkeyAction.ToggleAudioProfileMute);
            }
        }
        else
        {
            if (!cfg.EnablePttLatch)
            {
                if (IsHotkeyMainKey(cfg.PttProximityKey, key))
                {
                    _isPttProximityDown = false;
                    PttStateChanged?.Invoke();
                }
                if (IsHotkeyMainKey(cfg.PttRadioKey, key))
                {
                    _isPttRadioDown = false;
                    PttStateChanged?.Invoke();
                }
                if (IsHotkeyMainKey(cfg.PttProfileKey, key))
                {
                    _isPttProfileDown = false;
                    PttStateChanged?.Invoke();
                }
                if (IsHotkeyMainKey(cfg.PttPaKey, key))
                {
                    _isPttPaDown = false;
                    PttStateChanged?.Invoke();
                }
            }
        }
    }
}
