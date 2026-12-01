using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.Wave;
using XuruVoipClient.Controllers;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.ViewModels;

public class MainViewModel : INotifyPropertyChanged, IAsyncDisposable
{
    /// <summary>Tells whether the Star Citizen window is in the foreground. Replaceable for tests.</summary>
    internal Func<bool> GameForegroundProbe
    {
        get => _hotkeys.GameForegroundProbe;
        set => _hotkeys.GameForegroundProbe = value;
    }

    // ─── Services ────────────────────────────────────────────────────────────
    public ConfigService Config { get; } = new();
    private readonly OcrService _ocr = new();
    private readonly PositionWebSocketService _posWs = new();
    private readonly AudioUdpService _audioWs = new();
    private readonly AudioCaptureService _capture = new();
    private readonly AudioPlaybackService _playback = new();
    public AudioPlaybackService Playback => _playback;
    private readonly SpeechToTextService _stt = new();
    public SpeechToTextService Stt => _stt;
    private readonly DiscordRpcService _discordRpc = new();
    private readonly GlobalKeyHook _keyHook = new();
    public GlobalKeyHook KeyHook => _keyHook;
    private readonly HotkeyController _hotkeys;
    private readonly DispatcherTimer _diagnosticsTimer = new();
    private readonly GameDetectionService _gameDetector = new();
    public GameDetectionService GameDetector => _gameDetector;
    private CompanionAppService? _companionApp;
    private TelemetryService? _telemetry;
    public bool DisableDispatcherRouting { get; set; }

    private bool _isCalibrationActive;
    public bool IsCalibrationActive
    {
        get => _isCalibrationActive;
        set
        {
            if (Set(ref _isCalibrationActive, value))
            {
                InputSimulator.BypassInputSimulation = value;
                if (value)
                {
                    CalibrationDetectedText = "";
                    CalibrationConfidence = 0.0;
                    CalibrationMatchedAction = "";
                }
            }
        }
    }

    private string _calibrationDetectedText = "";
    public string CalibrationDetectedText { get => _calibrationDetectedText; set => Set(ref _calibrationDetectedText, value); }

    private double _calibrationConfidence = 0.0;
    public double CalibrationConfidence { get => _calibrationConfidence; set => Set(ref _calibrationConfidence, value); }

    private string _calibrationMatchedAction = "";
    public string CalibrationMatchedAction { get => _calibrationMatchedAction; set => Set(ref _calibrationMatchedAction, value); }

    private bool _isCalibrationListening;
    public bool IsCalibrationListening
    {
        get => _isCalibrationListening;
        set
        {
            if (Set(ref _isCalibrationListening, value))
            {
                if (value)
                {
                    IsCalibrationActive = true;
                    CalibrationDetectedText = "...";
                    CalibrationConfidence = 0.0;
                    CalibrationMatchedAction = "...";
                    _capture.StartCommandRecording();
                }
                else
                {
                    float[] samples = _capture.StopCommandRecording();
                    if (samples.Length > 0)
                    {
                        _stt.QueueTranscription("LocalPlayerCommand", samples, 255, Config.Config.Language);
                    }
                    else
                    {
                        CalibrationDetectedText = "";
                        CalibrationMatchedAction = "";
                    }
                }
            }
        }
    }

    public PlayerPosition LastSentPos => _positionTracking.LastSentPos;
    public IReadOnlyDictionary<string, PlayerPosition> RemotePositions => _remotePlayers.Positions;

    private bool _isManualDisconnect = true;
    private bool _isReconnecting = false;
    private readonly object _reconnectLock = new();
    private CancellationTokenSource? _reconnectCts;

    private readonly VoiceCommandService _voiceCommand = new();
    public VoiceCommandService VoiceCommand => _voiceCommand;
    private readonly TtsService _tts;

    private bool _isVoiceListening;
    public bool IsVoiceListening { get => _isVoiceListening; set => Set(ref _isVoiceListening, value); }

    private string _voiceCommandStatusText = "";
    public string VoiceCommandStatusText { get => _voiceCommandStatusText; set => Set(ref _voiceCommandStatusText, value); }

    private string _voiceCommandStatusColor = "Cyan";
    public string VoiceCommandStatusColor { get => _voiceCommandStatusColor; set => Set(ref _voiceCommandStatusColor, value); }

    private bool _showVoiceCommandPanel;
    public bool ShowVoiceCommandPanel { get => _showVoiceCommandPanel; set => Set(ref _showVoiceCommandPanel, value); }

    private bool _isVoiceCommandListening = false;
    /// <summary>Single reusable UI-thread timer hiding the voice command panel (ticks on the dispatcher).</summary>
    private readonly DispatcherTimer _voiceCommandResetTimer = new();

    // ─── Controllers ─────────────────────────────────────────────────────────
    private readonly IUiDispatcher _ui;
    private readonly RemotePlayersStore _remotePlayers;
    /// <summary>Remote player state (positions, helmets, channels, repeaters, languages).</summary>
    internal RemotePlayersStore RemotePlayers => _remotePlayers;
    public IReadOnlyDictionary<string, string> RemoteLanguages => _remotePlayers.Languages;

    private readonly HailController _hail;
    public HailState CurrentHailState { get => _hail.State; set => _hail.State = value; }
    public string HailPeerName { get => _hail.PeerName; set => _hail.PeerName = value; }

    private readonly RadioController _radio;
    private bool _wasRadioTransmitting = false;
    public IReadOnlyList<string> AvailableChannels => _radio.AvailableChannels;

    private bool _posConnected;
    public bool PosConnected { get => _posConnected; set => Set(ref _posConnected, value); }

    private bool _whisperModeActive;
    public bool WhisperModeActive
    {
        get => _whisperModeActive;
        set
        {
            if (Set(ref _whisperModeActive, value))
            {
                Config.Config.WhisperModeActive = value;
                SaveConfig();
                _ = _posWs.SendProxShortAsync(value);
                
                string msgKey = value ? "MsgWhisperModeActivated" : "MsgWhisperModeDeactivated";
                StatusMessage = Application.Current?.TryFindResource(msgKey) as string 
                    ?? $"Whisper Mode: {(value ? "ENABLED" : "DISABLED")}";
            }
        }
    }

    public bool IsMicClipping => _capture.IsClipping;

    public event Action? ScreenshotCaptured;

    /// <summary>
    /// Raised when the server requires a newer client and the user accepted to update.
    /// The main window handles it through the existing update path.
    /// </summary>
    public event Action? ClientUpdateRequested;

    /// <summary>
    /// Local player identity: the canonical name returned by the server (welcome.my_name),
    /// or the configured username when not connected.
    /// </summary>
    public string LocalPlayerName => string.IsNullOrEmpty(_posWs.MyName) ? Config.Config.Username : _posWs.MyName;

    private bool IsLocalPlayer(string name) => string.Equals(name, LocalPlayerName, StringComparison.OrdinalIgnoreCase);

    private bool _isUpdateAvailable;
    public bool IsUpdateAvailable { get => _isUpdateAvailable; set => Set(ref _isUpdateAvailable, value); }

    private string _latestVersion = "";
    public string LatestVersion { get => _latestVersion; set => Set(ref _latestVersion, value); }

    private bool _isSpatialAudioSupportedByServer = true; // default to true so it is editable offline
    public bool IsSpatialAudioSupportedByServer { get => _isSpatialAudioSupportedByServer; set => Set(ref _isSpatialAudioSupportedByServer, value); }

    private bool _audioConnected;
    public bool AudioConnected { get => _audioConnected; set => Set(ref _audioConnected, value); }

    private string _latency = "--";
    public string Latency { get => _latency; set => Set(ref _latency, value); }

    private string _jitter = "--";
    public string Jitter { get => _jitter; set => Set(ref _jitter, value); }

    private string _packetLoss = "--";
    public string PacketLoss { get => _packetLoss; set => Set(ref _packetLoss, value); }

    private bool _isDiagnosticsRunning;
    public bool IsDiagnosticsRunning { get => _isDiagnosticsRunning; set => Set(ref _isDiagnosticsRunning, value); }

    private bool _isTalking;
    public bool IsTalking
    {
        get => _isTalking;
        set
        {
            if (Set(ref _isTalking, value))
            {
                NotifyMicStatusChanged();
            }
        }
    }

    private readonly System.Collections.ObjectModel.ObservableCollection<string> _eventLogs = new();
    public System.Collections.ObjectModel.ObservableCollection<string> EventLogs => _eventLogs;

    public void AddEventLog(string category, string message)
    {
        if (DisableDispatcherRouting)
        {
            InsertEvent(category, message);
            return;
        }
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.HasShutdownStarted)
        {
            if (dispatcher.CheckAccess())
            {
                InsertEvent(category, message);
            }
            else
            {
                try
                {
                    dispatcher.BeginInvoke(new Action(() => InsertEvent(category, message)));
                }
                catch (Exception)
                {
                    InsertEvent(category, message);
                }
            }
        }
        else
        {
            InsertEvent(category, message);
        }
    }

    private void InsertEvent(string category, string message)
    {
        string timeStr = DateTime.Now.ToString("HH:mm:ss");
        string entry = $"[{timeStr}] {category.ToUpper()}: {message}";
        _eventLogs.Insert(0, entry);
        while (_eventLogs.Count > 15)
        {
            _eventLogs.RemoveAt(_eventLogs.Count - 1);
        }
    }

    private readonly System.Collections.ObjectModel.ObservableCollection<string> _subtitleLogs = new();
    public System.Collections.ObjectModel.ObservableCollection<string> SubtitleLogs => _subtitleLogs;

    public void AddSubtitleLog(string playerName, string text)
    {
        if (DisableDispatcherRouting)
        {
            InsertSubtitle(playerName, text);
            return;
        }
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.HasShutdownStarted)
        {
            if (dispatcher.CheckAccess())
            {
                InsertSubtitle(playerName, text);
            }
            else
            {
                try
                {
                    dispatcher.BeginInvoke(new Action(() => InsertSubtitle(playerName, text)));
                }
                catch (Exception)
                {
                    InsertSubtitle(playerName, text);
                }
            }
        }
        else
        {
            InsertSubtitle(playerName, text);
        }
    }

    private void InsertSubtitle(string playerName, string text)
    {
        string timeStr = DateTime.Now.ToString("HH:mm:ss");
        string entry = $"[{timeStr}] {playerName}: {text}";
        _subtitleLogs.Insert(0, entry);
        while (_subtitleLogs.Count > 30) // Allow up to 30 captions
        {
            _subtitleLogs.RemoveAt(_subtitleLogs.Count - 1);
        }
    }

    private string _currentZone = "Waiting for SC...";
    public string CurrentZone
    {
        get => _currentZone;
        set
        {
            string oldVal = _currentZone;
            if (Set(ref _currentZone, value))
            {
                if (_positionTracking.HasPosition && !string.IsNullOrEmpty(value) && oldVal != value)
                {
                    AddEventLog("GPS", $"Arrived at {value}");
                }
            }
        }
    }

    /// <summary>True when positions come from Game.log instead of OCR (drives the location panel title).</summary>
    public bool UsesGameLogPosition => Config.Config.UseGrtpr;

    /// <summary>Localized placeholder shown before the first position for the active source.</summary>
    private string WaitingZoneText()
    {
        if (Application.Current == null) return "Waiting for SC...";
        string key = Config.Config.UseGrtpr ? "GameLogNoPosition" : "OcrWaiting";
        return Application.Current.TryFindResource(key) as string ?? "Waiting for SC...";
    }

    /// <summary>Refreshes the waiting placeholder after a language or source change.</summary>
    private void RefreshWaitingZoneText()
    {
        if (!_positionTracking.HasPosition)
        {
            CurrentZone = WaitingZoneText();
        }
    }

    private string _currentPos = "";
    public string CurrentPos { get => _currentPos; set => Set(ref _currentPos, value); }

    /// <summary>Shard sent with the position: empty when log confirmation is disabled or the shard is unknown.</summary>
    private string EffectiveShard => _positionTracking.EffectiveShard;

    private string _shardText = "";
    /// <summary>Localized shard line of the location panel; empty (hidden) when the shard is unknown.</summary>
    public string ShardText { get => _shardText; private set => Set(ref _shardText, value); }

    private void RefreshShardText()
    {
        string shard = EffectiveShard;
        if (shard.Length == 0)
        {
            ShardText = "";
            return;
        }
        string format = Application.Current?.TryFindResource("LblShard") as string ?? "Shard: {0}";
        ShardText = string.Format(format, shard);
    }

    private readonly PositionTrackingController _positionTracking;
    /// <summary>Local position tracking (OCR, Game.log, change detection, stale position clearing).</summary>
    internal PositionTrackingController PositionTracking => _positionTracking;

    private string _statusMessage = "Disconnected";
    public string StatusMessage
    {
        get => _statusMessage;
        set
        {
            if (Set(ref _statusMessage, value) && !string.IsNullOrEmpty(value))
            {
                AddEventLog("SYSTEM", value);
            }
        }
    }

    private float _inputLevel;
    public float InputLevel { get => _inputLevel; set => Set(ref _inputLevel, value); }

    private double _gforce = 0.0;
    public double GForce
    {
        get => _gforce;
        set => Set(ref _gforce, double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0);
    }

    private double _exertion = 0.0;
    public double Exertion
    {
        get => _exertion;
        set => Set(ref _exertion, double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0);
    }

    private IntercomDegradationState _intercomState = IntercomDegradationState.Normal;
    public IntercomDegradationState IntercomState
    {
        get => _intercomState;
        set
        {
            if (Set(ref _intercomState, value))
            {
                _playback.CurrentIntercomState = value;
            }
        }
    }

    private bool _isHelmetOn;
    public bool IsHelmetOn
    {
        get => _isHelmetOn;
        set
        {
            if (Set(ref _isHelmetOn, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HelmetStatusText)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HelmetStatusBrush)));
            }
        }
    }

    public string HelmetStatusText => IsHelmetOn 
        ? (Application.Current?.TryFindResource("HelmetEquipped") as string ?? "EQUIPPED") 
        : (Application.Current?.TryFindResource("HelmetUnequipped") as string ?? "UNEQUIPPED");
    private static readonly SolidColorBrush BrushGreen = new(Color.FromRgb(0x3D, 0xDB, 0x85));
    private static readonly SolidColorBrush BrushRed = new(Color.FromRgb(0xFF, 0x4E, 0x6A));
    private static readonly SolidColorBrush BrushOrange = new(Color.FromRgb(0xFF, 0x98, 0x00));
    public Brush HelmetStatusBrush => IsHelmetOn ? BrushGreen : BrushRed;

    private string _activeChannelName = "None";
    public string ActiveChannelName { get => _activeChannelName; set => Set(ref _activeChannelName, value); }

    public bool IsPttPaDown => _hotkeys.IsPttPaDown;


    private bool _micProximityMuted = false;
    public bool MicProximityMuted
    {
        get => _micProximityMuted;
        set
        {
            if (Set(ref _micProximityMuted, value))
            {
                if (_capture != null) _capture.ProximityMuted = value;
                UpdatePttState();
            }
        }
    }

    private bool _micRadioMuted = false;
    public bool MicRadioMuted
    {
        get => _micRadioMuted;
        set
        {
            if (Set(ref _micRadioMuted, value))
            {
                if (_capture != null) _capture.RadioMuted = value;
                UpdatePttState();
            }
        }
    }

    private bool _micProfileMuted = false;
    public bool MicProfileMuted
    {
        get => _micProfileMuted;
        set
        {
            if (Set(ref _micProfileMuted, value))
            {
                if (_capture != null) _capture.ProfileMuted = value;
                UpdatePttState();
            }
        }
    }

    public bool AudioProximityMuted
    {
        get => _playback.ProximityMuted;
        set
        {
            if (_playback.ProximityMuted != value)
            {
                _playback.ProximityMuted = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AudioProximityMuted)));
            }
        }
    }

    public bool AudioRadioMuted
    {
        get => _playback.RadioMuted;
        set
        {
            if (_playback.RadioMuted != value)
            {
                _playback.RadioMuted = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AudioRadioMuted)));
            }
        }
    }

    public bool AudioProfileMuted
    {
        get => _playback.ProfileMuted;
        set
        {
            if (_playback.ProfileMuted != value)
            {
                _playback.ProfileMuted = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AudioProfileMuted)));
            }
        }
    }

    private bool _isScanningHelmet = false;
    private int _helmetScanVotes = 0;
    private int _helmetScanTotal = 0;

    public MainViewModel()
    {
        _ui = new WpfUiDispatcher();
        _remotePlayers = new RemotePlayersStore(IsLocalPlayer);
        _remotePlayers.PlayerLeft += name => _playback.RemovePlayer(name);
        _radio = new RadioController(Config, _remotePlayers, _posWs, () => LastSentPos, () => LocalPlayerName);
        _radio.ActiveChannelNameChanged += name => ActiveChannelName = name;
        _radio.ChannelsChanged += () => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvailableChannels)));
        _positionTracking = new PositionTrackingController(
            Config, _ocr, _gameDetector, _posWs, _ui,
            new DispatcherUiTimer(),
            new DispatcherUiTimer { Interval = TimeSpan.FromSeconds(1) },
            () => PosConnected);
        _positionTracking.ContainerChanged += (oldId, newId) => _radio.UpdateIntercomChannels(oldId, newId);
        _positionTracking.PositionDisplayed += OnPositionDisplayed;
        _positionTracking.ListenerMoved += OnListenerMoved;
        _positionTracking.ZoneSent += UpdateDiscordPresence;
        _positionTracking.PositionCleared += OnLocalPositionCleared;
        _positionTracking.ShardChanged += RefreshShardText;
        _positionTracking.GpsEvent += message => AddEventLog("GPS", message);
        _positionTracking.OcrInitializationFailed += ex => StatusMessage = $"OCR init failed: {ex.Message}";
        _hotkeys = new HotkeyController(_keyHook, Config, () => _stt.IsModelReady, _gameDetector.IsGameWindowForeground);
        _hotkeys.VoiceCommandHotkey += HandleVoiceCommandHotkey;
        _hotkeys.PttStateChanged += UpdatePttState;
        _hotkeys.ActionTriggered += OnHotkeyAction;
        _voiceCommandResetTimer.Tick += OnVoiceCommandResetTimerTick;
        Config.Load();
        _tts = new TtsService(Config);
        _hail = new HailController(_posWs, new HailFeedback(_tts, _playback), _remotePlayers, () => LastSentPos);
        _hail.StateChanged += () => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentHailState)));
        _hail.PeerNameChanged += () => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HailPeerName)));
        _hail.StatusMessage += message => StatusMessage = message;
        _whisperModeActive = Config.Config.WhisperModeActive;
        InitializeServicesAsync();

        // Localize initial values if Application is running
        if (Application.Current != null)
        {
            _currentZone = WaitingZoneText();
            _statusMessage = Application.Current.TryFindResource("StatusDisconnected") as string ?? "Disconnected";
        }
        AddEventLog("SYSTEM", "XuruVoip client initialized.");

        _diagnosticsTimer.Interval = TimeSpan.FromMilliseconds(1500);
        _diagnosticsTimer.Tick += OnDiagnosticsTick;
        _diagnosticsTimer.Start();
    }

    private async void InitializeServicesAsync()
    {
        _discordRpc.Enabled = Config.Config.EnableDiscordRpc;
        _discordRpc.Start();
        // Initialize position tracking source
        ApplyTrackingSource();

        // Hotkeys configuration
        _hotkeys.Start();

        // Game watcher (events are raised on a background thread)
        _gameDetector.HelmetStateChanged += helmetOn => RunOnUi(() =>
        {
            SetHelmetOn(helmetOn);
        }, "helmet state");
        _gameDetector.GameFocusChanged += focused => RunOnUiAsync(async () =>
        {
            if (_posWs.IsConnected)
            {
                if (focused)
                {
                    await _posWs.SetScOnlineAsync(true);
                    StartHelmetScan();
                }
                else
                {
                    await _posWs.SetScOnlineAsync(false);
                }
            }
        }, "game focus change");
        _positionTracking.Start();
        // G-force and stamina are no longer written to Game.log since Star Citizen 4.10: GForce and Exertion are
        // only set by the companion app and Stream Deck until another source is available.
        _gameDetector.IntercomStateChanged += state => RunOnUi(() =>
        {
            IntercomState = state;
        }, "intercom state");
        _gameDetector.CustomGameLogPath = Config.Config.CustomGameLogPath;
        _gameDetector.Start();

        // Companion App
        if (Config.Config.EnableCompanionApp)
        {
            _companionApp = new CompanionAppService(this);
            _companionApp.Start();
        }

        // Telemetry Broadcast
        if (Config.Config.EnableTelemetry)
        {
            _telemetry = new TelemetryService(this);
            _telemetry.Start();
        }

        // Position tracking setup
        ApplyTrackingSource();

        // VU meter and transmitting indicator refresh
        var vuTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        vuTimer.Tick += (_, _) =>
        {
            var cfg = Config.Config;
            if (cfg.AudioMode == AudioMode.PTT)
            {
                bool anyPttPressed = _hotkeys.IsPttProximityDown || _hotkeys.IsPttRadioDown || _hotkeys.IsPttProfileDown || _isVoiceCommandListening || IsCalibrationListening;
                InputLevel = anyPttPressed ? _capture.InputLevel : 0f;
            }
            else // VAD mode
            {
                InputLevel = _capture.InputLevel;
                IsTalking = _capture.IsTransmitting;
            }
        };
        vuTimer.Start();

        // Wire position server messages & state
        _audioWs.Sessions = _posWs.Sessions;
        _posWs.CertificatePinned += () => Application.Current.Dispatcher.BeginInvoke(() => Config.Save());
        // Network events are raised on receive threads: they are queued to the UI thread without blocking
        // the receive loop, and failures are logged instead of being lost.
        _posWs.Connected += () => RunOnUiAsync(async () =>
        {
            PosConnected = true;
            StatusMessage = Application.Current.TryFindResource("StatusConnecting") as string ?? "Connecting...";
            await ConnectAudioAsync();
            // Ensure server is synchronized with local Helmet Mode (OFF on start)
            await _posWs.SetHelmetAsync(IsHelmetOn);
            await _posWs.SendToggleRepeaterAsync(Config.Config.IsRadioRepeater);
            await _posWs.SendProxShortAsync(Config.Config.WhisperModeActive);
        }, "position server connected");
        _posWs.Disconnected += msg => RunOnUi(() =>
        {
            PosConnected = false;
            AudioConnected = false;
            IsSpatialAudioSupportedByServer = true; // Reset to true for offline configuration editing
            string format = Application.Current.TryFindResource("StatusConnectionFailed") as string ?? "Connection failed: {0}";
            StatusMessage = string.Format(format, msg);
            HandleUnexpectedDisconnect("Position Server");
        }, "position server disconnected");
        _posWs.WelcomeReceived += (channels, activeChan) => RunOnUi(() =>
        {
            _radio.ApplyWelcome(channels, activeChan);
            UpdateDiscordPresence();

            IsSpatialAudioSupportedByServer = _posWs.IsSpatialAudioSupportedByServer;
            if (!IsSpatialAudioSupportedByServer)
            {
                Config.Config.EnableSpatialAudio = false;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Config)));
            }
        }, "welcome");

        // Listen to extra metadata (like other players' helmets or leaves)
        _posWs.ServerMessage += json => RunOnUi(() =>
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("type", out var typeEl)) return;
                string type = typeEl.GetString() ?? "";

                _remotePlayers.Apply(type, doc.RootElement);

                if (!_hail.Apply(type, doc.RootElement))
                {
                    _radio.Apply(type, doc.RootElement, IsLocalPlayer);
                }
            }
            catch (Exception ex)
            {
                LogService.Error("Failed to handle a position server message", ex);
            }
        }, "server message");

        // Wire audio events
        _audioWs.Connected += () => RunOnUi(() =>
        {
            AudioConnected = true;
            StatusMessage = Application.Current.TryFindResource("StatusConnected") as string ?? "Connected";
            StartAudio();
            UpdateDiscordPresence();
        }, "audio server connected");
        _audioWs.Disconnected += msg => RunOnUi(() =>
        {
            AudioConnected = false;
            string format = Application.Current.TryFindResource("StatusConnectionFailed") as string ?? "Connection failed: {0}";
            StatusMessage = string.Format(format, msg);
            UpdateDiscordPresence();
            HandleUnexpectedDisconnect("Audio Server");
        }, "audio server disconnected");
        _audioWs.RegisterRejected += reject => RunOnUi(() => HandleRegisterReject(reject), "register rejected");

        _audioWs.AudioPacketReceived += (name, type, opus, metadata, seq) =>
        {
            bool localHelmet = IsHelmetOn;
            _remotePlayers.Helmets.TryGetValue(name, out bool remoteHelmet);
            bool applyRadio = (type == 0x01 || type == 0x02) || (type == 0x00 && (localHelmet || remoteHelmet));

            // Calculate distance for radio degradation if it is a Radio packet (type 0x01)
            double distance = -1.0;
            if (type == 0x01)
            {
                if (_remotePlayers.Positions.TryGetValue(name, out var remotePos))
                {
                    distance = CalculateEffectiveRadioDistance(name, remotePos);
                }
            }

            string speakerZone = "";
            if (_remotePlayers.Positions.TryGetValue(name, out var remotePos2))
            {
                speakerZone = remotePos2.Zone ?? "";
            }
            string listenerZone = _positionTracking.LastSentPos.Zone ?? "";

            bool isIntercom = false;
            if (type == 0x01)
            {
                _remotePlayers.Channels.TryGetValue(name, out var remoteChan);
                if (remoteChan != null && remoteChan.StartsWith("Intercom_"))
                {
                    isIntercom = true;
                }
            }

            _playback.ReceiveOpusFrame(name, opus, type, applyRadio, metadata, distance, speakerZone, listenerZone, seq, isIntercom);
        };

        _playback.SttAudioChunkReady += (name, samples, type) =>
        {
            bool wantsStt = Config.Config.EnableStt;
            bool wantsTranslation = Config.Config.EnableTranslationSubtitles;

            if (wantsStt || wantsTranslation)
            {
                _remotePlayers.Languages.TryGetValue(name, out var remoteLang);
                if (string.IsNullOrEmpty(remoteLang))
                {
                    remoteLang = "en";
                }

                string localLang = Config.Config.Language;
                if (string.IsNullOrEmpty(localLang))
                {
                    localLang = "en";
                }

                // If translation is enabled and the remote speaker uses a different language,
                // we must transcribe using their language so the audio is correctly interpreted before translation.
                string transcriptionLang = (wantsTranslation && remoteLang.Split('-')[0].ToLowerInvariant() != localLang.Split('-')[0].ToLowerInvariant()) 
                    ? remoteLang 
                    : localLang;

                _stt.QueueTranscription(name, samples, type, transcriptionLang);
            }
        };

        _capture.EncodedFrameReady += async (frame, txType) =>
        {
            if (Config.Config.EnableMicLoopback && frame.Length > 0)
            {
                _playback.SubmitLoopbackFrame(frame);
            }
            await _audioWs.SendAudioFrameAsync(txType, frame);
        };

        _capture.LocalSpeechCaptured += samples =>
        {
            if (Config.Config.EnableWakeWord)
            {
                _stt.QueueTranscription("LocalPlayerWakeWord", samples, 254, Config.Config.Language);
            }
        };

        // Game chat is not relayed to TTS: Star Citizen 4.10 no longer writes chat messages to Game.log.
        // TTS still announces calls and reads the decoded voice captions (OnCaptionDecoded).

        // Voice Command Service wiring
        _voiceCommand.VisorToggleRequested += () => { if (!IsCalibrationActive) ToggleHelmet(); };
        _voiceCommand.ShipScreenshotRequested += () => { if (!IsCalibrationActive) CaptureGameScreenshot(); };
        _voiceCommand.ChannelChangeRequested += chan => { if (!IsCalibrationActive) _ = ChangeRadioChannelAsync(chan); };
        _voiceCommand.ShipPowerToggleRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandPowerKey);
        _voiceCommand.ShipDoorsToggleRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandDoorsKey);
        _voiceCommand.ShipShieldsFrontRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandShieldsKey);
        _voiceCommand.ShipLandingGearToggleRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandLandingGearKey);
        _voiceCommand.ShipEnginesToggleRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandEnginesKey);
        _voiceCommand.ShipWeaponsToggleRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandWeaponsKey);
        _voiceCommand.ShipShieldsToggleRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandShieldsToggleKey);
        _voiceCommand.ShipShieldsResetRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandShieldsResetKey);
        _voiceCommand.ShipVtolToggleRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandVtolKey);
        _voiceCommand.ShipQuantumSpoolRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandQuantumKey);
        _voiceCommand.ShipCruiseControlRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandCruiseKey);
        _voiceCommand.ShipLandingRequestRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandLandingRequestKey);
        _voiceCommand.ShipFlyModeRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandFlyModeKey);
        _voiceCommand.ShipScanModeRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandScanModeKey);
        _voiceCommand.ShipMiningModeRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandMiningModeKey);
        _voiceCommand.ShipSalvageModeRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandSalvageModeKey);
        _voiceCommand.ShipPowerWeaponsRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandPowerWeaponsKey);
        _voiceCommand.ShipPowerShieldsRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandPowerShieldsKey);
        _voiceCommand.ShipPowerEnginesRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandPowerEnginesKey);
        _voiceCommand.ShipPowerResetRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandPowerResetKey);
        _voiceCommand.ShipDecoyRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandDecoyKey);
        _voiceCommand.ShipNoiseRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandNoiseKey);
        _voiceCommand.ShipLightsRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandLightsKey);
        _voiceCommand.ShipTargetHostileRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandTargetHostileKey);
        _voiceCommand.ShipCycleSubsystemsRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandCycleSubsystemsKey);
        _voiceCommand.ShipGimbalModeRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandGimbalModeKey);
        _voiceCommand.ShipPinTargetRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandPinTargetKey);
        _voiceCommand.ShipDecoupledModeRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandDecoupledKey);
        _voiceCommand.ShipGSafeToggleRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandGSafeKey);
        _voiceCommand.ShipSpeedLimiterToggleRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandSpeedLimiterKey);
        _voiceCommand.ShipDecoyBurstIncreaseRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandDecoyBurstKey);
        _voiceCommand.ShipDecoyBurstResetRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandDecoyResetKey);
        _voiceCommand.ShipWipeVisorRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandWipeVisorKey);
        _voiceCommand.ShipHailTargetRequested += () => 
            InputSimulator.SimulateHotkey(Config.Config.VoiceCommandHailTargetKey);
        _voiceCommand.ShipPrepareForLandingRequested += () => { if (!IsCalibrationActive) ExecutePrepareForLandingSequence(); };
        _voiceCommand.ShipPrepareForCombatRequested += () => { if (!IsCalibrationActive) ExecutePrepareForCombatSequence(); };
        _voiceCommand.VoiceChangerProfileRequested += profile =>
        {
            if (IsCalibrationActive) return;
            Config.Config.EnableVoiceChanger = (profile != "None");
            Config.Config.VoiceChangerType = profile;
            SaveConfig();
            ApplySettings();
        };
        _voiceCommand.CustomMacroRequested += macro =>
        {
            if (!IsCalibrationActive)
            {
                ExecuteCustomMacro(macro);
            }
        };
        _voiceCommand.MicStateChangeRequested += action =>
        {
            if (IsCalibrationActive) return;
            switch (action)
            {
                case VoiceCommandAction.MicMuteProximity:
                    MicProximityMuted = true;
                    break;
                case VoiceCommandAction.MicUnmuteProximity:
                    MicProximityMuted = false;
                    break;
                case VoiceCommandAction.MicMuteRadio:
                    MicRadioMuted = true;
                    break;
                case VoiceCommandAction.MicUnmuteRadio:
                    MicRadioMuted = false;
                    break;
                case VoiceCommandAction.MicMuteProfile:
                    MicProfileMuted = true;
                    break;
                case VoiceCommandAction.MicUnmuteProfile:
                    MicProfileMuted = false;
                    break;
                case VoiceCommandAction.MicMuteAll:
                    MicProximityMuted = true;
                    MicRadioMuted = true;
                    MicProfileMuted = true;
                    break;
                case VoiceCommandAction.MicUnmuteAll:
                    MicProximityMuted = false;
                    MicRadioMuted = false;
                    MicProfileMuted = false;
                    break;
            }
        };
        _stt.CaptionDecoded += OnCaptionDecoded;

        NotifyMicStatusChanged();
        IsHelmetOn = false;
    }

    /// <summary>Executes a toggle or action hotkey.</summary>
    private void OnHotkeyAction(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.InitiateHail:
                InitiateHailCall();
                break;
            case HotkeyAction.AcceptHail:
                AcceptHailCall();
                break;
            case HotkeyAction.DeclineHail:
                DeclineHailCall();
                break;
            case HotkeyAction.ToggleHelmet:
                ToggleHelmet();
                break;
            case HotkeyAction.CycleRadioChannel:
                CycleRadioChannel();
                break;
            case HotkeyAction.ToggleWhisperMode:
                WhisperModeActive = !WhisperModeActive;
                break;
            case HotkeyAction.ToggleMicProximityMute:
            {
                MicProximityMuted = !MicProximityMuted;
                string msgKey = MicProximityMuted ? "MsgMicProximityMuted" : "MsgMicProximityUnmuted";
                StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Microphone Proximity: {(MicProximityMuted ? "MUTED" : "UNMUTED")}";
                break;
            }
            case HotkeyAction.ToggleMicRadioMute:
            {
                MicRadioMuted = !MicRadioMuted;
                string msgKey = MicRadioMuted ? "MsgMicRadioMuted" : "MsgMicRadioUnmuted";
                StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Microphone Radio: {(MicRadioMuted ? "MUTED" : "UNMUTED")}";
                break;
            }
            case HotkeyAction.ToggleMicProfileMute:
            {
                MicProfileMuted = !MicProfileMuted;
                string msgKey = MicProfileMuted ? "MsgMicProfileMuted" : "MsgMicProfileUnmuted";
                StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Microphone Profile: {(MicProfileMuted ? "MUTED" : "UNMUTED")}";
                break;
            }
            case HotkeyAction.ToggleAudioProximityMute:
            {
                AudioProximityMuted = !AudioProximityMuted;
                string msgKey = AudioProximityMuted ? "MsgAudioProximityMuted" : "MsgAudioProximityUnmuted";
                StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Proximity audio: {(AudioProximityMuted ? "MUTED" : "UNMUTED")}";
                break;
            }
            case HotkeyAction.ToggleAudioRadioMute:
            {
                AudioRadioMuted = !AudioRadioMuted;
                string msgKey = AudioRadioMuted ? "MsgAudioRadioMuted" : "MsgAudioRadioUnmuted";
                StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Radio audio: {(AudioRadioMuted ? "MUTED" : "UNMUTED")}";
                break;
            }
            case HotkeyAction.ToggleAudioProfileMute:
            {
                AudioProfileMuted = !AudioProfileMuted;
                string msgKey = AudioProfileMuted ? "MsgAudioProfileMuted" : "MsgAudioProfileUnmuted";
                StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Profile audio: {(AudioProfileMuted ? "MUTED" : "UNMUTED")}";
                break;
            }
        }
    }

    private void UpdatePttState()
    {
        bool isRadioTransmitting = _hotkeys.IsPttRadioDown && !MicRadioMuted;
        if (isRadioTransmitting != _wasRadioTransmitting)
        {
            _playback.PlayLocalPttChime(isRadioTransmitting);
            _wasRadioTransmitting = isRadioTransmitting;
        }

        if (_hotkeys.IsPttPaDown && Config.Config.EnableShipPa)
        {
            _capture.SetPttState(true, 0x03);
            IsTalking = true;
        }
        else if (_hotkeys.IsPttProfileDown)
        {
            _capture.SetPttState(true, 0x02);
            IsTalking = !MicProfileMuted;
        }
        else if (_hotkeys.IsPttRadioDown)
        {
            _capture.SetPttState(true, 0x01);
            IsTalking = !MicRadioMuted;
        }
        else if (_hotkeys.IsPttProximityDown && Config.Config.AudioMode == AudioMode.PTT)
        {
            _capture.SetPttState(true, 0x00);
            IsTalking = !MicProximityMuted;
        }
        else
        {
            _capture.SetPttState(false, 0x00);
            if (Config.Config.AudioMode == AudioMode.PTT)
            {
                IsTalking = false;
            }
        }
        NotifyMicStatusChanged();
    }

    public void CaptureGameScreenshot()
    {
        var rect = _gameDetector.GetGameClientRectInScreenCoords();
        if (rect == null)
        {
            AddEventLog("SCREENSHOT", "Failed: Star Citizen window not found.");
            return;
        }

        int x = rect.Value.Left;
        int y = rect.Value.Top;
        int width = rect.Value.Right - rect.Value.Left;
        int height = rect.Value.Bottom - rect.Value.Top;

        if (width <= 0 || height <= 0)
        {
            AddEventLog("SCREENSHOT", "Failed: Invalid window dimensions.");
            return;
        }

        try
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string screenshotsDir = System.IO.Path.Combine(baseDir, "Screenshots");
            System.IO.Directory.CreateDirectory(screenshotsDir);

            string fileName = $"sc_screenshot_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            string filePath = System.IO.Path.Combine(screenshotsDir, fileName);

            using (var bitmap = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                {
                    graphics.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(width, height), System.Drawing.CopyPixelOperation.SourceCopy);
                }
                bitmap.Save(filePath, System.Drawing.Imaging.ImageFormat.Png);
            }

            AddEventLog("SCREENSHOT", $"Saved: {fileName}");
            ScreenshotCaptured?.Invoke();
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to capture screenshot", ex);
            AddEventLog("SCREENSHOT", $"Failed: {ex.Message}");
        }
    }

    public async void ToggleHelmet()
    {
        _isScanningHelmet = false; // Cancel active scan
        SetHelmetOn(!IsHelmetOn);
    }

    private async void SetHelmetOn(bool value)
    {
        if (IsHelmetOn == value) return;
        IsHelmetOn = value;
        await _posWs.SetHelmetAsync(value);
        UpdateDiscordPresence();
    }

    public void StartHelmetScan()
    {
        if (_isScanningHelmet) return;
        _isScanningHelmet = true;
        _helmetScanVotes = 0;
        _helmetScanTotal = 0;

        Task.Run(async () =>
        {
            for (int i = 0; i < 25; i++)
            {
                if (!_gameDetector.IsGameFocused)
                {
                    await Task.Delay(200);
                    continue;
                }

                var gameRect = _gameDetector.GetGameClientRectInScreenCoords();
                var res = _ocr.ScanHelmetCompass(Config.Config.OcrMonitorIndex, gameRect);
                if (res.HasValue)
                {
                    _helmetScanTotal++;
                    if (res.Value) _helmetScanVotes++;
                }
                await Task.Delay(200);
            }

            _isScanningHelmet = false;
            if (_helmetScanTotal > 0)
            {
                double ratio = (double)_helmetScanVotes / _helmetScanTotal;
                bool hasHelmet = ratio > 0.5;
                Application.Current.Dispatcher.Invoke(() => SetHelmetOn(hasHelmet));
            }
        });
    }

    public async void CycleRadioChannel()
    {
        try
        {
            await CycleRadioChannelAsync();
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to cycle radio channel", ex);
        }
    }

    public async Task CycleRadioChannelAsync()
    {
        if (!await _radio.CycleAsync()) return;
        UpdateDiscordPresence();
    }

    public async Task ChangeRadioChannelAsync(string channel)
    {
        if (!await _radio.ChangeAsync(channel)) return;
        UpdateDiscordPresence();
    }

    public Task ConnectAsync() => ConnectAsync(allowCertificateRetry: true);

    private async Task ConnectAsync(bool allowCertificateRetry)
    {
        if (Config.Config.UseGrtpr && string.IsNullOrWhiteSpace(Config.Config.CustomGameLogPath))
        {
            string warnTitle = Application.Current.TryFindResource("TitleWarning") as string ?? "Warning";
            string warnMsg = Application.Current.TryFindResource("WarningGrtprNoPath") as string ?? 
                "Game.log Reader (GRTPR) is enabled, but the Game.log file path is not set.\nPlease fill in your Star Citizen Game.log path under the General settings tab before trying to connect to the server.";
            System.Windows.MessageBox.Show(warnMsg, warnTitle, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return;
        }

        _isManualDisconnect = false;
        _reconnectCts?.Cancel();
        StatusMessage = Application.Current.TryFindResource("StatusConnecting") as string ?? "Connecting...";
        LogService.Info("ConnectAsync triggered. Connecting to Position Server...");
        var ok = await _posWs.ConnectAsync(Config.Config);
        if (!ok)
        {
            _isManualDisconnect = true;
            await HandlePositionConnectFailureAsync(allowCertificateRetry);
        }
        else
        {
            LogService.Info("ConnectAsync: Position Server connection succeeded.");
        }
    }

    /// <summary>
    /// Reports a failed position channel connection: certificate change prompt, localized error status,
    /// and update prompt when the client protocol is too old. Must run on the UI thread.
    /// </summary>
    private async Task HandlePositionConnectFailureAsync(bool allowCertificateRetry)
    {
        var mismatch = _posWs.CertificateMismatch;
        if (mismatch != null)
        {
            string statusFormat = Application.Current.TryFindResource("StatusConnectionFailed") as string ?? "Connection failed: {0}";
            string certError = Application.Current.TryFindResource("ErrorCertificateNotTrusted") as string ?? "Server certificate not trusted";
            StatusMessage = string.Format(statusFormat, certError);
            LogService.Error($"ConnectAsync: certificate mismatch for {mismatch.HostPort}");

            if (allowCertificateRetry && PromptTrustNewCertificate(mismatch))
            {
                CertificatePinning.Trust(Config.Config.PinnedCertificates, mismatch.HostPort, mismatch.ActualFingerprint);
                Config.Save();
                LogService.Info($"User trusted the new certificate for {mismatch.HostPort}: {mismatch.ActualFingerprint}");
                await ConnectAsync(allowCertificateRetry: false);
            }
            return;
        }

        string errorKey = ConnectionErrorMapper.GetResourceKey(_posWs.WelcomeErrorReason, _posWs.WelcomeError);
        string localizedError = Application.Current.TryFindResource(errorKey) as string ?? _posWs.WelcomeError ?? "Unknown error";
        string format = Application.Current.TryFindResource("StatusConnectionFailed") as string ?? "Connection failed: {0}";
        StatusMessage = string.Format(format, localizedError);
        LogService.Error($"ConnectAsync: Position Server connection failed: {localizedError}");

        if (errorKey == ConnectionErrorMapper.KeyUnsupportedVersion)
        {
            PromptClientUpdate(localizedError);
        }
    }

    private bool PromptTrustNewCertificate(CertificateMismatch mismatch)
    {
        string title = Application.Current.TryFindResource("TitleCertificateChanged") as string ?? "Server certificate changed";
        string intro = Application.Current.TryFindResource("CertificateChangedMessage") as string ??
            "The security certificate of server {0} has changed since your last connection. This is expected after a server reinstall, but it can also indicate an interception attempt.";
        string expectedLabel = Application.Current.TryFindResource("CertificateExpectedFingerprint") as string ?? "Trusted fingerprint (SHA-256):";
        string actualLabel = Application.Current.TryFindResource("CertificateActualFingerprint") as string ?? "Received fingerprint (SHA-256):";
        string question = Application.Current.TryFindResource("CertificateTrustQuestion") as string ??
            "Only trust the new certificate if the server administrator confirmed the change. Trust the new certificate and connect?";

        string message = string.Format(intro, mismatch.HostPort) + "\n\n" +
            expectedLabel + "\n" + mismatch.ExpectedFingerprint + "\n\n" +
            actualLabel + "\n" + mismatch.ActualFingerprint + "\n\n" +
            question;

        var result = System.Windows.MessageBox.Show(message, title, System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No);
        return result == System.Windows.MessageBoxResult.Yes;
    }

    private void PromptClientUpdate(string localizedError)
    {
        string title = Application.Current.TryFindResource("TitleUpdateRequired") as string ?? "Update required";
        string question = Application.Current.TryFindResource("UpdateRequiredQuestion") as string ?? "Do you want to update XuruVoip now?";
        var result = System.Windows.MessageBox.Show(localizedError + "\n\n" + question, title,
            System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
        if (result == System.Windows.MessageBoxResult.Yes)
        {
            ClientUpdateRequested?.Invoke();
        }
    }

    /// <summary>
    /// Handles a UDP register reject: reasons 1 and 3 reconnect the position channel to obtain a new ticket,
    /// reason 2 (unsupported protocol) stops without retrying and reports the version error.
    /// </summary>
    private void HandleRegisterReject(RegisterReject reject)
    {
        AudioConnected = false;
        if (reject.Reason == UdpProtocol.RejectUnsupportedProtocol)
        {
            _isManualDisconnect = true;
            _reconnectCts?.Cancel();
            _posWs.Disconnect();
            _audioWs.Disconnect();
            _capture.Stop();
            _playback.Stop();
            PosConnected = false;
            UpdateDiscordPresence();

            string reason = ConnectionErrorMapper.GetVersionReason(Protocol.Version, reject.MinProtocol, reject.MaxProtocol);
            string errorKey = ConnectionErrorMapper.GetResourceKey(reason, null);
            string localizedError = Application.Current.TryFindResource(errorKey) as string ?? reason;
            string format = Application.Current.TryFindResource("StatusConnectionFailed") as string ?? "Connection failed: {0}";
            StatusMessage = string.Format(format, localizedError);
            LogService.Error($"Audio Server rejected protocol {Protocol.Version} (accepted {reject.MinProtocol} to {reject.MaxProtocol}).");

            if (errorKey == ConnectionErrorMapper.KeyUnsupportedVersion)
            {
                PromptClientUpdate(localizedError);
            }
            return;
        }

        LogService.Info($"Audio Server rejected the audio ticket (reason {reject.Reason}). Reconnecting to obtain a new ticket.");
        HandleUnexpectedDisconnect("Audio Server (ticket rejected)");
    }

    private async Task ConnectAudioAsync()
    {
        if (_posWs.AudioTicket == null)
        {
            LogService.Error("ConnectAudioAsync: Cannot connect because AudioTicket is null.");
            return;
        }
        LogService.Info("ConnectAudioAsync triggered. Connecting to Audio Server...");
        await _audioWs.ConnectAsync(
            Config.Config.ServerAddress,
            Config.Config.AudioPort,
            _posWs.MySid,
            _posWs.AudioTicket);
    }

    private void StartAudio()
    {
        var cfg = Config.Config;
        LogService.Info($"StartAudio: Starting playback and capture devices. Mode={cfg.AudioMode}");
        _playback.EnableSpatialAudio = cfg.EnableSpatialAudio;
        _playback.EnableHrtfBinaural = cfg.EnableHrtf;
        _playback.EnableRadioDegradation = cfg.EnableRadioDegradation;
        _playback.EnablePttChimes = cfg.EnablePttChimes;
        _playback.PttChimeType = cfg.PttChimeType;
        _playback.EnableCustomChimes = cfg.EnableCustomChimes;
        _playback.EnableEnvironmentalAcoustics = cfg.EnableEnvironmentalAcoustics;
        _playback.EnableAtmosphereSimulation = cfg.EnableAtmosphereSimulation;
        _playback.EnableHelmetModulator = cfg.EnableHelmetModulator;
        _playback.EnableStt = cfg.EnableStt;
        _playback.EnableShipPa = cfg.EnableShipPa;
        _playback.EnableVisorSpectrogram = cfg.EnableVisorSpectrogram;
        _playback.EnableRadioDelay = cfg.EnableRadioDelay;
        _playback.ProximityVolume = cfg.ProximityVolume;
        _playback.RadioVolume = cfg.RadioVolume;
        _playback.ProfileVolume = cfg.ProfileVolume;
        _playback.Start(cfg.OutputDeviceIndex, cfg.OutputGainPercent);
        
        // Synchronize mute states
        _capture.ProximityMuted = MicProximityMuted;
        _capture.RadioMuted = MicRadioMuted;
        _capture.ProfileMuted = MicProfileMuted;
        
        // Refresh properties for bindings
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AudioProximityMuted)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AudioRadioMuted)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AudioProfileMuted)));
        
        _capture.Start(cfg.InputDeviceIndex, cfg.InputGainDb, cfg.VadSensitivity, cfg.AudioMode);
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread (see <see cref="IUiDispatcher.Run"/>).</summary>
    private void RunOnUi(Action action, string context) => _ui.Run(action, context);

    /// <summary>Runs <paramref name="action"/> on the UI thread (see <see cref="IUiDispatcher.RunAsync"/>).</summary>
    private void RunOnUiAsync(Func<Task> action, string context) => _ui.RunAsync(action, context);

    /// <summary>Shows an accepted position in the location panel.</summary>
    private void OnPositionDisplayed(PlayerPosition pos, bool firstPosition)
    {
        if (firstPosition)
        {
            // Replace the placeholder without logging an arrival from it
            _currentZone = pos.Zone;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentZone)));
            AddEventLog("GPS", $"Arrived at {pos.Zone}");
        }
        else
        {
            CurrentZone = pos.Zone;
        }
        CurrentPos = $"{pos.X:F1}m  {pos.Y:F1}m  {pos.Z:F1}m";
    }

    /// <summary>Updates the playback service with the current listener position and heading.</summary>
    private void OnListenerMoved(PlayerPosition pos, double headingX, double headingY)
    {
        _playback.ListenerX = pos.X;
        _playback.ListenerY = pos.Y;
        _playback.ListenerZ = pos.Z;
        _playback.ListenerHeadingX = headingX;
        _playback.ListenerHeadingY = headingY;
    }

    /// <summary>Shows the waiting text again after the local position was cleared.</summary>
    private void OnLocalPositionCleared()
    {
        CurrentZone = WaitingZoneText();
        CurrentPos = "";
        AddEventLog("GPS", "Position cleared (no position since leaving the game world)");
        UpdateDiscordPresence();
    }

    public void Disconnect()
    {
        _isManualDisconnect = true;
        _reconnectCts?.Cancel();
        LogService.Info("Disconnect: Shutting down all network and audio services.");
        _posWs.Disconnect();
        _audioWs.Disconnect();
        _capture.Stop();
        _playback.Stop();
        PosConnected = false;
        AudioConnected = false;
        StatusMessage = Application.Current.TryFindResource("StatusDisconnected") as string ?? "Disconnected";
        UpdateDiscordPresence();
    }

    private void HandleUnexpectedDisconnect(string source)
    {
        if (_isManualDisconnect) return;

        lock (_reconnectLock)
        {
            if (_isReconnecting) return;
            _isReconnecting = true;
        }

        LogService.Info($"Unexpected disconnect from {source}. Initiating full disconnect and auto-reconnect...");

        // Perform full clean up on the dispatcher thread
        Application.Current.Dispatcher.Invoke(() =>
        {
            // Disconnect both services cleanly
            _posWs.Disconnect();
            _audioWs.Disconnect();
            _capture.Stop();
            _playback.Stop();
            PosConnected = false;
            AudioConnected = false;
        });

        // Cancel any pending reconnect attempt
        _reconnectCts?.Cancel();
        _reconnectCts = new CancellationTokenSource();
        var token = _reconnectCts.Token;

        Task.Run(async () =>
        {
            try
            {
                int delaySeconds = 3;
                while (!token.IsCancellationRequested && !_isManualDisconnect)
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        string format = Application.Current.TryFindResource("StatusReconnectingIn") as string ?? "Reconnecting in {0}s...";
                        StatusMessage = string.Format(format, delaySeconds);
                    });

                    await Task.Delay(1000, token);
                    delaySeconds--;

                    if (delaySeconds <= 0)
                    {
                        if (token.IsCancellationRequested || _isManualDisconnect) break;

                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            StatusMessage = Application.Current.TryFindResource("StatusConnecting") as string ?? "Connecting...";
                        });

                        LogService.Info("Auto-reconnect: Attempting to reconnect to Position Server...");
                        var ok = await _posWs.ConnectAsync(Config.Config);
                        if (ok)
                        {
                            LogService.Info("Auto-reconnect: Position Server connection succeeded.");
                            // ConnectAudioAsync will be triggered automatically by _posWs.Connected event
                            lock (_reconnectLock)
                            {
                                _isReconnecting = false;
                            }
                            return; // Reconnection succeeded/initiated
                        }
                        else if (_posWs.CertificateMismatch != null || ConnectionErrorMapper.IsFatalReason(_posWs.WelcomeErrorReason))
                        {
                            // Retrying cannot succeed without user action: stop the loop and report the error
                            LogService.Error("Auto-reconnect: Position Server connection failed with a non-retryable error. Stopping auto-reconnect.");
                            _isManualDisconnect = true;
                            lock (_reconnectLock)
                            {
                                _isReconnecting = false;
                            }
                            await Application.Current.Dispatcher.InvokeAsync(() => HandlePositionConnectFailureAsync(allowCertificateRetry: true)).Task.Unwrap();
                            return;
                        }
                        else
                        {
                            LogService.Error("Auto-reconnect: Position Server connection failed. Retrying...");
                            delaySeconds = 5; // Wait 5 seconds before next retry if it failed
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                LogService.Error("Error in auto-reconnect loop", ex);
            }
            finally
            {
                lock (_reconnectLock)
                {
                    _isReconnecting = false;
                }
            }
        });
    }

    public void SaveConfig() => Config.Save();

    private void ApplyTrackingSource()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UsesGameLogPosition)));
        RefreshWaitingZoneText();
        _positionTracking.ApplyTrackingSource();
    }

    public void ApplySettings()
    {
        LogService.Info("ApplySettings: Applying settings update...");
        // Update general logging switch instantly
        LogService.EnableGeneralLogs = Config.Config.EnableGeneralLogs;
        _hotkeys.ApplySettings();

        if (Application.Current != null)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                ThemeManager.ApplyTheme(Config.Config.HudTheme);
            }));
        }
        _gameDetector.CustomGameLogPath = Config.Config.CustomGameLogPath;
        _positionTracking.ApplyConfirmationSetting();
        RefreshShardText();
        _playback.EnableSpatialAudio = Config.Config.EnableSpatialAudio; // Sync spatial audio setting
        _playback.EnableHrtfBinaural = Config.Config.EnableHrtf;
        _playback.EnableRadioDegradation = Config.Config.EnableRadioDegradation;
        _playback.EnablePttChimes = Config.Config.EnablePttChimes;
        _playback.PttChimeType = Config.Config.PttChimeType;
        _playback.EnableCustomChimes = Config.Config.EnableCustomChimes;
        _playback.EnableEnvironmentalAcoustics = Config.Config.EnableEnvironmentalAcoustics;
        _playback.EnableAtmosphereSimulation = Config.Config.EnableAtmosphereSimulation;
        _playback.EnableHelmetModulator = Config.Config.EnableHelmetModulator;
        _playback.EnableStt = Config.Config.EnableStt;
        _playback.EnableShipPa = Config.Config.EnableShipPa;
        _playback.EnableVisorSpectrogram = Config.Config.EnableVisorSpectrogram;
        _playback.EnableRadioDelay = Config.Config.EnableRadioDelay;
        _playback.ProximityVolume = Config.Config.ProximityVolume;
        _playback.RadioVolume = Config.Config.RadioVolume;
        _playback.ProfileVolume = Config.Config.ProfileVolume;
        _playback.EnableIntercomDegradation = Config.Config.EnableIntercomDegradation;
        _playback.IntercomShieldHitsEnabled = Config.Config.IntercomShieldHitsEnabled;
        _playback.IntercomCriticalPowerEnabled = Config.Config.IntercomCriticalPowerEnabled;
        _playback.IntercomQuantumTravelEnabled = Config.Config.IntercomQuantumTravelEnabled;
        _discordRpc.Enabled = Config.Config.EnableDiscordRpc;
        WhisperModeActive = Config.Config.WhisperModeActive;

        // Sync position tracking source
        ApplyTrackingSource();

        // Sync repeater state to server
        if (PosConnected)
        {
            _ = _posWs.SendToggleRepeaterAsync(Config.Config.IsRadioRepeater);
        }

        // Sync companion app state
        if (Config.Config.EnableCompanionApp)
        {
            // Restart when the port or LAN access changed, or when a previous bind failed
            if (_companionApp != null && _companionApp.NeedsRestart(Config.Config))
            {
                LogService.Info("Companion app settings changed or server not running, restarting server...");
                _companionApp.Stop();
                _companionApp = null;
            }

            if (_companionApp == null)
            {
                _companionApp = new CompanionAppService(this);
                _companionApp.Start();
            }
        }
        else
        {
            if (_companionApp != null)
            {
                _companionApp.Stop();
                _companionApp = null;
            }
        }

        // Sync telemetry state
        if (Config.Config.EnableTelemetry)
        {
            if (_telemetry != null && _telemetry.LastPort != Config.Config.TelemetryPort)
            {
                LogService.Info("Telemetry port changed, restarting telemetry...");
                _telemetry.Stop();
                _telemetry = null;
            }

            if (_telemetry == null)
            {
                _telemetry = new TelemetryService(this);
                _telemetry.Start();
            }
        }
        else
        {
            if (_telemetry != null)
            {
                _telemetry.Stop();
                _telemetry = null;
            }
        }

        if (AudioConnected)
        {
            LogService.Info("ApplySettings: Re-initializing audio devices with new parameters.");
            _capture.Stop();
            _playback.Stop();
            StartAudio();
        }
        _playback.RegeneratePttChimes();
        NotifyMicStatusChanged();
    }

    public void RefreshLocalizedStrings()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HelmetStatusText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MicModeText)));
        
        // Update StatusMessage if it matches a localized state
        if (StatusMessage == "Disconnected" || StatusMessage == "Déconnecté" || StatusMessage == "Getrennt" || StatusMessage == "Desconectado")
        {
            StatusMessage = Application.Current.TryFindResource("StatusDisconnected") as string ?? "Disconnected";
        }
        else if (StatusMessage == "Connecting..." || StatusMessage == "Connexion en cours..." || StatusMessage == "Verbinden..." || StatusMessage == "Conectando...")
        {
            StatusMessage = Application.Current.TryFindResource("StatusConnecting") as string ?? "Connecting...";
        }
        else if (StatusMessage == "Connected" || StatusMessage == "Connecté" || StatusMessage == "Verbunden" || StatusMessage == "Conectado")
        {
            StatusMessage = Application.Current.TryFindResource("StatusConnected") as string ?? "Connected";
        }

        // Update CurrentZone if it is still the waiting message
        RefreshWaitingZoneText();
        RefreshShardText();
    }

    public string MicModeText
    {
        get
        {
            var cfg = Config.Config;
            if (_hotkeys.IsPttProfileDown)
            {
                return MicProfileMuted 
                    ? (Application.Current?.TryFindResource("MicProfilePttMuted") as string ?? "Profile PTT (Muted)")
                    : (Application.Current?.TryFindResource("MicProfilePttOn") as string ?? "Profile PTT (ON)");
            }
            else if (_hotkeys.IsPttRadioDown)
            {
                return MicRadioMuted 
                    ? (Application.Current?.TryFindResource("MicRadioPttMuted") as string ?? "Radio Channel PTT (Muted)")
                    : (Application.Current?.TryFindResource("MicRadioPttOn") as string ?? "Radio Channel PTT (ON)");
            }
            else if (_hotkeys.IsPttProximityDown && cfg.AudioMode == AudioMode.PTT)
            {
                return MicProximityMuted 
                    ? (Application.Current?.TryFindResource("MicProximityPttMuted") as string ?? "Proximity PTT (Muted)")
                    : (Application.Current?.TryFindResource("MicProximityPttOn") as string ?? "Proximity PTT (ON)");
            }
            else
            {
                if (cfg.AudioMode == AudioMode.VAD)
                {
                    if (MicProximityMuted)
                    {
                        return Application.Current?.TryFindResource("MicProximityVadMuted") as string ?? "Proximity VAD (Muted)";
                    }
                    else
                    {
                        return IsTalking 
                            ? (Application.Current?.TryFindResource("MicProximityVadOn") as string ?? "Proximity VAD (ON)")
                            : (Application.Current?.TryFindResource("MicProximityVadOff") as string ?? "Proximity VAD (OFF)");
                    }
                }
                else
                {
                    return MicProximityMuted 
                        ? (Application.Current?.TryFindResource("MicProximityPttMuted") as string ?? "Proximity PTT (Muted)")
                        : (Application.Current?.TryFindResource("MicProximityPttOff") as string ?? "Proximity PTT (OFF)");
                }
            }
        }
    }

    public Brush TalkLedBrush
    {
        get
        {
            var cfg = Config.Config;
            if (cfg.AudioMode == AudioMode.VAD)
            {
                return MicProximityMuted ? BrushOrange : (IsTalking ? BrushGreen : BrushOrange);
            }
            else
            {
                bool activePtt = (_hotkeys.IsPttProfileDown && !MicProfileMuted) || 
                                 (_hotkeys.IsPttRadioDown && !MicRadioMuted) || 
                                 (_hotkeys.IsPttProximityDown && !MicProximityMuted);
                return activePtt ? BrushGreen : BrushOrange;
            }
        }
    }

    private void NotifyMicStatusChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MicModeText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TalkLedBrush)));
    }

    // ─── INotifyPropertyChanged ──────────────────────────────────────────────
    public event PropertyChangedEventHandler? PropertyChanged;
    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        _diagnosticsTimer.Stop();
        _voiceCommandResetTimer.Stop();
        _voiceCommandResetTimer.Tick -= OnVoiceCommandResetTimerTick;
        _positionTracking.StopOcr();
        _keyHook.Dispose();
        _gameDetector.Dispose();
        _capture.Dispose();
        _playback.Dispose();
        _stt.Dispose();
        _tts.Dispose();
        _ocr.Dispose();
        _discordRpc.Dispose();
        _companionApp?.Dispose();
        _telemetry?.Dispose();
        await _posWs.DisposeAsync();
        await _audioWs.DisposeAsync();
    }

    public double CalculateEffectiveRadioDistance(string senderName, PlayerPosition senderPos) =>
        _radio.CalculateEffectiveRadioDistance(senderName, senderPos);

    public void SetMockPttPaState(bool isDown)
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            _hotkeys.IsPttPaDown = isDown;
            UpdatePttState();
        });
    }

    private void UpdateDiscordPresence()
    {
        if (!AudioConnected)
        {
            _discordRpc.UpdatePresence("Idle / Disconnected", "Disconnected");
            return;
        }

        string details = $"At {CurrentZone}";
        string state = "In Proximity";

        if (!string.IsNullOrEmpty(_radio.ActiveChannel))
        {
            state = $"On Radio: {_radio.ActiveChannel}";
        }

        if (IsHelmetOn)
        {
            state += " (Helmet On)";
        }

        _discordRpc.UpdatePresence(details, state);
    }

    private void HandleVoiceCommandHotkey(bool isDown)
    {
        if (isDown)
        {
            if (_isVoiceCommandListening) return; // Prevent repeats
            _isVoiceCommandListening = true;

            // Clear visual reset timer if running
            _voiceCommandResetTimer.Stop();

            // Set HUD listening state
            ShowVoiceCommandPanel = true;
            IsVoiceListening = true;
            VoiceCommandStatusColor = "Cyan";
            VoiceCommandStatusText = Application.Current?.TryFindResource("TxtVoiceListening") as string ?? "🎙️ AEGIS LISTENING...";

            // Start capture recording
            _capture.StartCommandRecording();
        }
        else
        {
            if (!_isVoiceCommandListening) return;
            _isVoiceCommandListening = false;

            IsVoiceListening = false;

            // Stop capture recording
            float[] samples = _capture.StopCommandRecording();

            if (samples.Length > 0)
            {
                // Queue transcription with a special channel type 255 for internal parsing
                _stt.QueueTranscription("LocalPlayerCommand", samples, 255, Config.Config.Language);
            }
            else
            {
                // Hide panel if no samples
                ShowVoiceCommandPanel = false;
            }
        }
    }

    public void ProcessVoiceCommand(string text)
    {
        var result = _voiceCommand.ParseAndExecute(text, Config.Config.Language, _radio.AvailableChannels, Config.Config.VoiceCommandConfidence, Config.Config.VoiceMacros);
        
        if (IsCalibrationActive)
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                CalibrationDetectedText = text;
                CalibrationConfidence = result.Similarity;
                if (result.Action != VoiceCommandAction.None)
                {
                    string actionLabel = GetVoiceCommandActionLabel(result, result.Action.ToString());
                    CalibrationMatchedAction = actionLabel;
                }
                else
                {
                    CalibrationMatchedAction = Application.Current?.TryFindResource("TxtVoiceError") as string ?? "❌ CMD NOT RECOGNIZED";
                }
            });
            return;
        }

        Application.Current?.Dispatcher.Invoke(() =>
        {
            if (result.Action != VoiceCommandAction.None)
            {
                string actionLabel = GetVoiceCommandActionLabel(result, "Command");

                string successFormat = Application.Current?.TryFindResource("TxtVoiceSuccess") as string ?? "✔️ CMD: {0}";
                VoiceCommandStatusText = string.Format(successFormat, actionLabel);
                VoiceCommandStatusColor = "Green";
                AddEventLog("VOICE", $"Executed command: {actionLabel} (transcribed: '{text}')");
            }
            else
            {
                VoiceCommandStatusText = Application.Current?.TryFindResource("TxtVoiceError") as string ?? "❌ CMD NOT RECOGNIZED";
                VoiceCommandStatusColor = "Red";
                AddEventLog("VOICE", $"Command unrecognized: '{text}'");
            }

            ShowVoiceCommandPanel = true;

            // Show for 2 seconds, then reset panel visibility
            RestartVoiceCommandResetTimer(TimeSpan.FromSeconds(2));
        });
    }

    /// <summary>
    /// Fixed display labels for voice command actions. Actions whose label depends on the
    /// command result or on a UI resource are handled in <see cref="GetVoiceCommandActionLabel"/>.
    /// </summary>
    internal static readonly IReadOnlyDictionary<VoiceCommandAction, string> VoiceCommandActionLabels =
        new Dictionary<VoiceCommandAction, string>
        {
            [VoiceCommandAction.MicMuteProximity] = "Mute Proximity",
            [VoiceCommandAction.MicUnmuteProximity] = "Unmute Proximity",
            [VoiceCommandAction.MicMuteRadio] = "Mute Radio",
            [VoiceCommandAction.MicUnmuteRadio] = "Unmute Radio",
            [VoiceCommandAction.MicMuteProfile] = "Mute Profile",
            [VoiceCommandAction.MicUnmuteProfile] = "Unmute Profile",
            [VoiceCommandAction.MicMuteAll] = "Mute All",
            [VoiceCommandAction.MicUnmuteAll] = "Unmute All",
            [VoiceCommandAction.ShipPowerToggle] = "Toggle Ship Power",
            [VoiceCommandAction.ShipDoorsToggle] = "Toggle Ship Doors",
            [VoiceCommandAction.ShipShieldsFront] = "Shields Forward",
            [VoiceCommandAction.ShipLandingGearToggle] = "Toggle Landing Gear",
            [VoiceCommandAction.ShipEnginesToggle] = "Toggle Engines",
            [VoiceCommandAction.ShipWeaponsToggle] = "Toggle Weapons",
            [VoiceCommandAction.ShipShieldsToggle] = "Toggle Shields",
            [VoiceCommandAction.ShipShieldsReset] = "Equalize Shields",
            [VoiceCommandAction.ShipVtolToggle] = "Toggle VTOL",
            [VoiceCommandAction.ShipQuantumSpool] = "Spool Quantum Drive",
            [VoiceCommandAction.ShipCruiseControl] = "Toggle Cruise Control",
            [VoiceCommandAction.ShipLandingRequest] = "Request Landing",
            [VoiceCommandAction.ShipFlyMode] = "Flight Mode",
            [VoiceCommandAction.ShipScanMode] = "Scanning Mode",
            [VoiceCommandAction.ShipMiningMode] = "Mining Mode",
            [VoiceCommandAction.ShipSalvageMode] = "Salvage Mode",
            [VoiceCommandAction.ShipPowerWeapons] = "Power Weapons",
            [VoiceCommandAction.ShipPowerShields] = "Power Shields",
            [VoiceCommandAction.ShipPowerEngines] = "Power Engines",
            [VoiceCommandAction.ShipPowerReset] = "Balance Power",
            [VoiceCommandAction.ShipDecoy] = "Launch Decoy",
            [VoiceCommandAction.ShipNoise] = "Launch Noise",
            [VoiceCommandAction.ShipLights] = "Toggle Lights",
            [VoiceCommandAction.ShipPrepareForLanding] = "Prepare for Landing",
            [VoiceCommandAction.ShipPrepareForCombat] = "Prepare for Combat",
        };

    /// <summary>
    /// Returns the display label for a recognized voice command.
    /// </summary>
    /// <param name="result">The parsed voice command.</param>
    /// <param name="fallback">Label used for actions without a dedicated label.</param>
    /// <param name="findResource">Resolves a UI string resource by key; defaults to the application resources.</param>
    internal static string GetVoiceCommandActionLabel(
        VoiceCommandResult result, string fallback, Func<string, string?>? findResource = null)
    {
        findResource ??= key => Application.Current?.TryFindResource(key) as string;
        switch (result.Action)
        {
            case VoiceCommandAction.VisorToggle:
                return findResource("LblHelmetToggle") ?? "Visor Toggle";
            case VoiceCommandAction.RadioChannelSwitch:
                return $"Channel: {result.TargetChannel}";
            case VoiceCommandAction.VoiceChangerProfile:
                return $"Voice Changer: {result.TargetProfile}";
            case VoiceCommandAction.CustomMacro:
                return result.MatchedMacro != null ? result.MatchedMacro.Name : "Custom Macro";
        }
        return VoiceCommandActionLabels.TryGetValue(result.Action, out var label) ? label : fallback;
    }

    /// <summary>
    /// (Re)starts the single UI-thread timer that hides the voice command panel. Must be called on the UI thread.
    /// </summary>
    private void RestartVoiceCommandResetTimer(TimeSpan delay)
    {
        _voiceCommandResetTimer.Stop();
        _voiceCommandResetTimer.Interval = delay;
        _voiceCommandResetTimer.Start();
    }

    private void OnVoiceCommandResetTimerTick(object? sender, EventArgs e)
    {
        _voiceCommandResetTimer.Stop();
        ShowVoiceCommandPanel = false;
    }

    private void OnCaptionDecoded(string playerName, string text, byte channelType)
    {
        if (playerName == "LocalPlayerCommand" && channelType == 255)
        {
            ProcessVoiceCommand(text);
            AddSubtitleLog("Me (Command)", text);
        }
        else if (playerName == "LocalPlayerWakeWord" && channelType == 254)
        {
            ProcessWakeWordCommand(text);
        }
        else
        {
            string channelLabel = channelType switch
            {
                0x00 => "Proximity",
                0x01 => "Radio",
                0x02 => "Profile",
                0x03 => "PA",
                _ => "Unknown"
            };
            AddSubtitleLog($"{playerName} ({channelLabel})", text);

            if (playerName != "LocalPlayerCommand" && playerName != "LocalPlayerWakeWord" && playerName != "Me (Command)")
            {
                _tts.Speak($"{playerName}: {text}");
            }
        }
    }

    private void ProcessWakeWordCommand(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        string cleanText = text.Trim().ToLowerInvariant();
        string[] wakeWords = new[] { "aegis", "computer", "ordinateur", "computadora" };
        string matchedWakeWord = "";
        foreach (var word in wakeWords)
        {
            if (cleanText.StartsWith(word))
            {
                matchedWakeWord = word;
                break;
            }
        }

        if (!string.IsNullOrEmpty(matchedWakeWord))
        {
            string commandText = text.Substring(matchedWakeWord.Length).TrimStart(' ', ',', '.', '!', '?');
            if (!string.IsNullOrEmpty(commandText))
            {
                ProcessVoiceCommand(commandText);
            }
            else
            {
                // Captions arrive on an STT worker thread: UI state and the timer belong to the UI thread.
                RunOnUi(() =>
                {
                    ShowVoiceCommandPanel = true;
                    VoiceCommandStatusText = Application.Current?.TryFindResource("TxtVoiceListening") as string ?? "🎙️ AEGIS LISTENING...";
                    VoiceCommandStatusColor = "Cyan";

                    RestartVoiceCommandResetTimer(TimeSpan.FromSeconds(3));
                }, "wake word");
            }
        }
    }

    private void ExecutePrepareForLandingSequence()
    {
        var cfg = Config.Config;
        Task.Run(() =>
        {
            if (cfg.VoiceCommandSpeedLimiterKey != "None")
            {
                InputSimulator.SimulateHotkey(cfg.VoiceCommandSpeedLimiterKey);
                Thread.Sleep(100);
            }
            InputSimulator.SimulateHotkey(cfg.VoiceCommandVtolKey);
            Thread.Sleep(100);
            InputSimulator.SimulateHotkey(cfg.VoiceCommandLandingGearKey);
            Thread.Sleep(100);
            InputSimulator.SimulateHotkey(cfg.VoiceCommandLightsKey);
        });
    }

    private void ExecutePrepareForCombatSequence()
    {
        var cfg = Config.Config;
        Task.Run(() =>
        {
            if (cfg.VoiceCommandSpeedLimiterKey != "None")
            {
                InputSimulator.SimulateHotkey(cfg.VoiceCommandSpeedLimiterKey);
                Thread.Sleep(100);
            }
            InputSimulator.SimulateHotkey(cfg.VoiceCommandLandingGearKey);
            Thread.Sleep(100);
            InputSimulator.SimulateHotkey(cfg.VoiceCommandVtolKey);
            Thread.Sleep(100);
            InputSimulator.SimulateHotkey(cfg.VoiceCommandPowerWeaponsKey);
            Thread.Sleep(100);
            InputSimulator.SimulateHotkey(cfg.VoiceCommandShieldsResetKey);
        });
    }

    public Task InitiateHailCallAsync() => _hail.InitiateAsync();

    public void InitiateHailCall()
    {
        _ = InitiateHailCallAsync();
    }

    public Task AcceptHailCallAsync() => _hail.AcceptAsync();

    public void AcceptHailCall()
    {
        _ = AcceptHailCallAsync();
    }

    public Task DeclineHailCallAsync() => _hail.DeclineAsync();

    public void DeclineHailCall()
    {
        _ = DeclineHailCallAsync();
    }

    private void OnDiagnosticsTick(object? sender, EventArgs e)
    {
        UpdateDiagnostics();
    }

    public void UpdateDiagnostics()
    {
        if (IsDiagnosticsRunning) return;

        // Only measured values are shown (set by RunNetworkDiagnosticsAsync).
        // While connected, keep the last measurement; once disconnected, reset to placeholders.
        if (!AudioConnected || !PosConnected)
        {
            Latency = "--";
            Jitter = "--";
            PacketLoss = "--";
        }
    }

    public async Task RunNetworkDiagnosticsAsync()
    {
        if (IsDiagnosticsRunning) return;
        IsDiagnosticsRunning = true;

        try
        {
            string serverIp = Config.Config.ServerAddress;
            int audioPort = Config.Config.AudioPort;
            int posPort = Config.Config.PositionPort;

            var audioMetrics = await AudioUdpService.PingUdpPortAsync(serverIp, audioPort);
            var posMetrics = await AudioUdpService.PingUdpPortAsync(serverIp, posPort);

            double finalRtt = (audioMetrics.rtt + posMetrics.rtt) / 2.0;
            double finalJitter = (audioMetrics.jitter + posMetrics.jitter) / 2.0;
            double finalLoss = (audioMetrics.loss + posMetrics.loss) / 2.0;

            Latency = $"{finalRtt:F1} ms";
            Jitter = $"{finalJitter:F1} ms";
            PacketLoss = $"{finalLoss:F1}%";
        }
        catch (Exception ex)
        {
            LogService.Error("Error running network diagnostics", ex);
            Latency = "Error";
            Jitter = "Error";
            PacketLoss = "Error";
        }
        finally
        {
            IsDiagnosticsRunning = false;
        }
    }

    private void ExecuteCustomMacro(VoiceMacro macro)
    {
        if (macro == null) return;
        Task.Run(() =>
        {
            AddEventLog("MACRO", $"Executing macro '{macro.Name}'");
            foreach (var step in macro.Steps)
            {
                if (!string.IsNullOrEmpty(step.Key) && step.Key != "None")
                {
                    InputSimulator.SimulateHotkey(step.Key);
                }
                if (step.DelayMs > 0)
                {
                    Thread.Sleep(step.DelayMs);
                }
            }
        });
    }
}
