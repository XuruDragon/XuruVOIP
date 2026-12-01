using XuruVoipClient.Controllers;
using XuruVoipClient.Services;
using XuruVoipClient.ViewModels;

namespace XuruVoipClient.Composition;

/// <summary>
/// Composition root of the client: builds the configuration, the services, the controllers and the main view
/// model with manual constructor injection, and releases the graph on exit. <see cref="App"/> creates it once at
/// startup; tests create it to obtain a fully wired view model.
/// </summary>
public sealed class AppComposition
{
    /// <summary>Upper bound for disposing the object graph when the application exits.</summary>
    public static readonly TimeSpan ExitDisposeTimeout = TimeSpan.FromSeconds(3);

    private AppComposition(MainViewModel viewModel)
    {
        ViewModel = viewModel;
    }

    /// <summary>Main view model; it owns the services and disposes them.</summary>
    public MainViewModel ViewModel { get; }

    /// <summary>Loaded configuration shared by the whole graph.</summary>
    public ConfigService Config => ViewModel.Config;

    /// <summary>
    /// Builds the object graph. The configuration is loaded before any service is created. Without arguments the
    /// WPF implementations are used (application resources, application dispatcher, dispatcher timers); they
    /// resolve the running application on each call, so the graph can be built before the main window exists.
    /// </summary>
    public static AppComposition Create(
        ILocalizer? localizer = null,
        IUiDispatcher? ui = null,
        Func<IUiTimer>? createTimer = null)
    {
        localizer ??= new WpfResourceLocalizer();
        ui ??= new WpfUiDispatcher();
        createTimer ??= () => new DispatcherUiTimer();

        var config = new ConfigService();
        config.Load();

        // Services
        var ocr = new OcrService();
        var positionChannel = new PositionWebSocketService();
        var audioChannel = new AudioUdpService();
        var capture = new AudioCaptureService();
        var playback = new AudioPlaybackService(config);
        var stt = new SpeechToTextService();
        var discordRpc = new DiscordRpcService();
        var keyHook = new GlobalKeyHook();
        var gameDetector = new GameDetectionService();
        var voiceCommand = new VoiceCommandService();
        var tts = new TtsService(config);

        // Some controller callbacks read view-model state (local player identity, connection state), so they are
        // bound to the view model created below. The view model starts services (game detector) from its
        // constructor, so a callback may run on another thread before the assignment: it then sees the initial
        // view-model state (not connected, no server identity yet).
        MainViewModel? viewModel = null;

        // Controllers
        var remotePlayers = new RemotePlayersStore(name => viewModel?.IsLocalPlayer(name) ?? false);
        var staleTimer = createTimer();
        staleTimer.Interval = TimeSpan.FromSeconds(1);
        var positionTracking = new PositionTrackingController(
            config, ocr, gameDetector, positionChannel, ui,
            createTimer(),
            staleTimer,
            () => viewModel?.PosConnected ?? false);
        var radio = new RadioController(
            config, remotePlayers, positionChannel,
            () => positionTracking.LastSentPos,
            () => viewModel?.LocalPlayerName ?? config.Config.Username);
        var hotkeys = new HotkeyController(keyHook, config, () => stt.IsModelReady, gameDetector.IsGameWindowForeground);
        var hail = new HailController(
            positionChannel, new HailFeedback(tts, playback), remotePlayers,
            () => positionTracking.LastSentPos);

        viewModel = new MainViewModel(new MainViewModelDependencies
        {
            Config = config,
            Localizer = localizer,
            Ui = ui,
            CreateTimer = createTimer,
            Ocr = ocr,
            PositionChannel = positionChannel,
            AudioChannel = audioChannel,
            Capture = capture,
            Playback = playback,
            Stt = stt,
            DiscordRpc = discordRpc,
            KeyHook = keyHook,
            GameDetector = gameDetector,
            VoiceCommand = voiceCommand,
            Tts = tts,
            RemotePlayers = remotePlayers,
            Radio = radio,
            PositionTracking = positionTracking,
            Hotkeys = hotkeys,
            Hail = hail,
            CreateCompanionApp = vm => new CompanionAppService(vm),
            CreateTelemetry = vm => new TelemetryService(vm),
        });

        // The capture service reads the live configuration and local player state from the view model
        capture.Context = viewModel;

        return new AppComposition(viewModel);
    }

    /// <summary>
    /// Exit sequence: disconnects, saves the configuration and disposes the graph within
    /// <paramref name="timeout"/>. Returns false when the disposal did not complete in time.
    /// </summary>
    public bool Shutdown(TimeSpan timeout)
    {
        ViewModel.Disconnect();
        ViewModel.SaveConfig();
        return DisposeBounded(ViewModel, timeout);
    }

    /// <summary>
    /// Disposes synchronously with an upper bound. The exit handler cannot be async: the process may end before
    /// any continuation runs. The synchronous part of DisposeAsync (timers, keyboard hook) still runs on the UI
    /// thread, while continuations are forced onto the thread pool (no synchronization context) so waiting here
    /// cannot deadlock against the blocked dispatcher.
    /// </summary>
    internal static bool DisposeBounded(IAsyncDisposable disposable, TimeSpan timeout)
    {
        var previousContext = SynchronizationContext.Current;
        Task task;
        try
        {
            SynchronizationContext.SetSynchronizationContext(null);
            task = disposable.DisposeAsync().AsTask();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        try
        {
            if (task.Wait(timeout))
            {
                return true;
            }
            LogService.Error($"View model disposal did not complete within {timeout.TotalSeconds:F0} s; exiting anyway.");
        }
        catch (Exception ex)
        {
            LogService.Error("Error while disposing the view model on exit", ex);
        }
        return false;
    }
}
