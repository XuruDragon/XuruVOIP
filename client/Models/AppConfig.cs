using System.Windows;

namespace XuruVoipClient.Models;

public enum AudioMode { PTT, VAD }

/// <summary>
/// Persisted configuration stored in %AppData%\XuruVoip\config.json
/// </summary>
public class AppConfig
{
    // --- Connection ---
    public string ServerAddress { get; set; } = "127.0.0.1";
    public string Language { get; set; } = "";
    public string ServerPassword { get; set; } = "";
    public string UserPassword { get; set; } = "";
    public int PositionPort { get; set; } = 8888;
    public int AudioPort { get; set; } = 8889;
    public string Username { get; set; } = "";
    public string Hwid { get; set; } = "";
    public bool EnableGeneralLogs { get; set; } = false;
    public string CustomGameLogPath { get; set; } = "";

    /// <summary>
    /// TLS certificate pins (trust on first use), keyed by "host:port".
    /// Values are SHA-256 fingerprints of the certificate DER encoding, uppercase hex pairs separated by ':'.
    /// </summary>
    public System.Collections.Generic.Dictionary<string, string> PinnedCertificates { get; set; } = new();

    // --- OCR ---
    /// <summary>
    /// Read positions from Game.log instead of OCR. Only works with Star Citizen 4.9 and earlier:
    /// 4.10 no longer writes player coordinates to Game.log.
    /// </summary>
    public bool UseGrtpr { get; set; } = false;

    /// <summary>
    /// Use Game.log, when available, to confirm the position: the shard is sent with the position (players on
    /// different shards are not in proximity) and the position is cleared 10 s after leaving the game world or
    /// joining another server unless a new position is captured. Positional audio never requires Game.log.
    /// </summary>
    public bool UseGameLogConfirmation { get; set; } = true;

    /// <summary>Set once the 4.10 switch from the Game.log reader to OCR has been applied.</summary>
    public bool PositionSourceMigrated410 { get; set; }
    public int OcrMonitorIndex { get; set; } = 0;
    public Rect OcrRegion { get; set; } = new Rect(0, 0, 900, 200);
    public int OcrIntervalMs { get; set; } = 500;

    // --- Audio Mode ---
    public AudioMode AudioMode { get; set; } = AudioMode.PTT;
    public string PttProximityKey { get; set; } = "CapsLock";
    public string PttRadioKey { get; set; } = "NumPad1";
    public string PttProfileKey { get; set; } = "NumPad2";
    public string HelmetToggleKey { get; set; } = "H";
    public string RadioCycleKey { get; set; } = "NumPad3";
    public string MuteProximityKey { get; set; } = "M";
    public string MuteRadioKey { get; set; } = "OemComma";
    public string MuteProfileKey { get; set; } = "OemPeriod";
    public string MuteAudioProximityKey { get; set; } = "None";
    public string MuteAudioRadioKey { get; set; } = "None";
    public string MuteAudioProfileKey { get; set; } = "None";
    public string InitiateHailKey { get; set; } = "None";
    public string AcceptHailKey { get; set; } = "None";
    public string DeclineHailKey { get; set; } = "None";
    public int VadSensitivity { get; set; } = 2; // 0=Very Low, 1=Low, 2=Medium, 3=High
    public bool WhisperModeActive { get; set; } = false;
    public string WhisperModeHotkey { get; set; } = "Alt + W";

    /// <summary>
    /// When true, toggle and action hotkeys (helmet, mutes, radio cycle, hails, whisper mode, voice commands)
    /// only fire while the Star Citizen window is in the foreground. Push-to-talk keys always work.
    /// </summary>
    public bool HotkeysOnlyWhenGameFocused { get; set; } = true;

    /// <summary>
    /// When true, synthetic key events sent by other software (macro or joystick tools) can trigger hotkeys.
    /// On by default because such tools commonly send push-to-talk. Keys sent by this app never trigger hotkeys.
    /// </summary>
    public bool AllowInjectedHotkeys { get; set; } = true;

    // --- Audio Devices & Gain ---
    public int InputDeviceIndex { get; set; } = 0;
    public double InputGainDb { get; set; } = 0.0;   // -20 to +20 dB
    public int OutputDeviceIndex { get; set; } = 0;
    public double OutputGainPercent { get; set; } = 100.0; // 0 to 200
    public double ProximityVolume { get; set; } = 100.0;  // 0 to 100
    public double RadioVolume { get; set; } = 100.0;      // 0 to 100
    public double ProfileVolume { get; set; } = 100.0;    // 0 to 100

    // --- Audio Channel ---
    public byte AudioType { get; set; } = 0x00; // 0=Proximity, 1=Radio, 2=Profile

    // --- Spatial & Radio Effects ---
    public bool EnableSpatialAudio { get; set; } = true;
    public bool EnableHrtf { get; set; } = false;
    public bool EnableRadioDegradation { get; set; } = true;
    public bool EnablePttChimes { get; set; } = true;
    public string PttChimeType { get; set; } = "Military";
    public bool EnableCustomChimes { get; set; } = false;
    public int ChimeFrequency { get; set; } = 900;
    public int ChimeDuration { get; set; } = 50;
    public int SquelchDuration { get; set; } = 180;
    public bool EnableMicLoopback { get; set; } = false;
    public bool EnableEnvironmentalAcoustics { get; set; } = true;
    public bool EnableHelmetModulator { get; set; } = true;
    public bool EnableVoiceChanger { get; set; } = false;
    public string VoiceChangerType { get; set; } = "None"; // None, Alien, Cyborg, Robotic, PitchShift
    public float VoicePitchFactor { get; set; } = 1.0f;
    public bool EnableCustomModulator { get; set; } = false;
    public float CustomPitchShift { get; set; } = 1.0f;
    public float CustomRingModFreq { get; set; } = 100f;
    public float CustomRingModMix { get; set; } = 0.0f;
    public float CustomFlangerDepth { get; set; } = 0.0f;
    public float CustomFlangerRate { get; set; } = 0.5f;
    public float CustomFlangerFeedback { get; set; } = 0.0f;
    public bool CustomBitcrushEnabled { get; set; } = false;
    public int CustomBitcrushBits { get; set; } = 16;
    public bool EnableAtmosphereSimulation { get; set; } = false;
    public bool EnableRadioDelay { get; set; } = false;

    // --- Borderless Overlay ---
    public bool EnableOverlay { get; set; } = false;
    public string OverlayPosition { get; set; } = "TopLeft";
    public string HudTheme { get; set; } = "RSI";
    public bool HudShowRadar { get; set; } = true;
    public bool HudShowActiveSpeakers { get; set; } = true;
    public bool HudShowChannel { get; set; } = true;
    public bool EnableRadar { get; set; } = true;

    public double RadarRange { get; set; } = 50.0;
    public bool EnableStt { get; set; } = false;
    public bool EnableVisorSpectrogram { get; set; } = false;
    public bool EnableTranslationSubtitles { get; set; } = false;
    public bool EnableVoiceCommands { get; set; } = false;
    public string VoiceCommandHotkey { get; set; } = "V";
    public double VoiceCommandConfidence { get; set; } = 0.5;
    public string VoiceCommandPowerKey { get; set; } = "U";
    public string VoiceCommandDoorsKey { get; set; } = "K";
    public string VoiceCommandDoorsModifier { get; set; } = "Alt";
    public string VoiceCommandShieldsKey { get; set; } = "Up";
    public string VoiceCommandLandingGearKey { get; set; } = "N";
    public string VoiceCommandEnginesKey { get; set; } = "I";
    public string VoiceCommandWeaponsKey { get; set; } = "P";
    public string VoiceCommandShieldsToggleKey { get; set; } = "O";
    public string VoiceCommandShieldsResetKey { get; set; } = "NumPad5";
    public string VoiceCommandVtolKey { get; set; } = "K";
    public string VoiceCommandQuantumKey { get; set; } = "B";
    public string VoiceCommandCruiseKey { get; set; } = "C";
    public string VoiceCommandLandingRequestKey { get; set; } = "N";
    public string VoiceCommandLandingRequestModifier { get; set; } = "Alt";
    public string VoiceCommandFlyModeKey { get; set; } = "V";
    public string VoiceCommandScanModeKey { get; set; } = "Tab";
    public string VoiceCommandMiningModeKey { get; set; } = "M";
    public string VoiceCommandSalvageModeKey { get; set; } = "M";
    public string VoiceCommandPowerWeaponsKey { get; set; } = "F7";
    public string VoiceCommandPowerShieldsKey { get; set; } = "F6";
    public string VoiceCommandPowerEnginesKey { get; set; } = "F5";
    public string VoiceCommandPowerResetKey { get; set; } = "F8";
    public string VoiceCommandDecoyKey { get; set; } = "H";
    public string VoiceCommandNoiseKey { get; set; } = "J";
    public string VoiceCommandLightsKey { get; set; } = "L";
    public string VoiceCommandTargetHostileKey { get; set; } = "5";
    public string VoiceCommandCycleSubsystemsKey { get; set; } = "8";
    public string VoiceCommandGimbalModeKey { get; set; } = "G";
    public string VoiceCommandPinTargetKey { get; set; } = "1";
    public string VoiceCommandDecoupledKey { get; set; } = "Alt + C";
    public string VoiceCommandGSafeKey { get; set; } = "None";
    public string VoiceCommandSpeedLimiterKey { get; set; } = "None";
    public string VoiceCommandDecoyBurstKey { get; set; } = "Alt + H";
    public string VoiceCommandDecoyResetKey { get; set; } = "Alt + J";
    public string VoiceCommandWipeVisorKey { get; set; } = "Alt + X";
    public string VoiceCommandHailTargetKey { get; set; } = "6";

    // --- Discord RPC ---
    public bool EnableDiscordRpc { get; set; } = true;

    // --- Companion App ---
    public bool EnableCompanionApp { get; set; } = false;
    public int CompanionAppPort { get; set; } = 8891;
    public bool EnableCompanionMap { get; set; } = false;

    /// <summary>
    /// When false the companion server only listens on 127.0.0.1. When true it listens on all interfaces
    /// and network callers must present <see cref="CompanionToken"/>.
    /// </summary>
    public bool CompanionAllowLan { get; set; } = false;

    /// <summary>Installation token (256-bit, base64url) required from local network callers. Generated on load when empty.</summary>
    public string CompanionToken { get; set; } = "";

    // --- Telemetry Sync ---
    public bool EnableTelemetry { get; set; } = false;
    public int TelemetryPort { get; set; } = 8895;

    // --- Immersive Features ---
    public bool EnableExertionDistortion { get; set; } = false;
    public bool EnableRadioRepeaters { get; set; } = false;
    public bool IsRadioRepeater { get; set; } = false;
    public bool EnableShipPa { get; set; } = false;
    public string PttPaKey { get; set; } = "P";

    // --- Intercom Degradation ---
    public bool EnableIntercomDegradation { get; set; } = false;
    public bool IntercomShieldHitsEnabled { get; set; } = true;
    public bool IntercomCriticalPowerEnabled { get; set; } = true;
    public bool IntercomQuantumTravelEnabled { get; set; } = true;

    // --- New Features ---
    public bool EnableNoiseGate { get; set; } = false;
    public double NoiseGateThreshold { get; set; } = -45.0;
    public bool EnablePttLatch { get; set; } = false;
    public bool EnableTts { get; set; } = false;
    public string HailRingtoneProfile { get; set; } = "Aegis";
    public bool EnableWakeWord { get; set; } = false;

    // --- Custom Chimes & Macros ---
    public string CustomChimeWaveform { get; set; } = "Sine";
    public int CustomChimeStartFreq { get; set; } = 800;
    public int CustomChimeEndFreq { get; set; } = 1000;
    public int CustomChimeAttackMs { get; set; } = 50;
    public int CustomChimeDecayMs { get; set; } = 150;
    public System.Collections.Generic.List<VoiceMacro> VoiceMacros { get; set; } = new();
}

public class VoiceMacroStep
{
    public string Key { get; set; } = "None";
    public int DelayMs { get; set; } = 100;
}

public class VoiceMacro
{
    public string Name { get; set; } = "";
    public string TriggerPhrase { get; set; } = "";
    public System.Collections.Generic.List<VoiceMacroStep> Steps { get; set; } = new();
}


