using XuruVoipClient.Controllers;
using XuruVoipClient.Services;

namespace XuruVoipClient.ViewModels;

/// <summary>
/// Everything <see cref="MainViewModel"/> needs, built by the composition root
/// (<see cref="XuruVoipClient.Composition.AppComposition"/>). Grouped in a parameter object because of the number
/// of services. The view model takes ownership of the services and disposes them.
/// </summary>
public sealed class MainViewModelDependencies
{
    /// <summary>Configuration, already loaded.</summary>
    public required ConfigService Config { get; init; }

    /// <summary>Localized UI strings.</summary>
    public required ILocalizer Localizer { get; init; }

    /// <summary>UI thread dispatcher.</summary>
    public required IUiDispatcher Ui { get; init; }

    /// <summary>Creates the UI-thread timers of the view model (diagnostics, voice command panel, VU meter).</summary>
    public required Func<IUiTimer> CreateTimer { get; init; }

    public required OcrService Ocr { get; init; }
    public required PositionWebSocketService PositionChannel { get; init; }
    public required AudioUdpService AudioChannel { get; init; }
    public required AudioCaptureService Capture { get; init; }
    public required AudioPlaybackService Playback { get; init; }
    public required SpeechToTextService Stt { get; init; }
    public required DiscordRpcService DiscordRpc { get; init; }
    public required GlobalKeyHook KeyHook { get; init; }
    public required GameDetectionService GameDetector { get; init; }
    public required VoiceCommandService VoiceCommand { get; init; }
    public required TtsService Tts { get; init; }

    public required RemotePlayersStore RemotePlayers { get; init; }
    public required RadioController Radio { get; init; }
    public required PositionTrackingController PositionTracking { get; init; }
    public required HotkeyController Hotkeys { get; init; }
    public required HailController Hail { get; init; }

    /// <summary>Creates the companion app server; called when the setting is enabled (at startup or on apply).</summary>
    public required Func<MainViewModel, CompanionAppService> CreateCompanionApp { get; init; }

    /// <summary>Creates the telemetry broadcaster; called when the setting is enabled (at startup or on apply).</summary>
    public required Func<MainViewModel, TelemetryService> CreateTelemetry { get; init; }
}
