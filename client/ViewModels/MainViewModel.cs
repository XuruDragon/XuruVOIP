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
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.ViewModels;

public class MainViewModel : INotifyPropertyChanged, IAsyncDisposable
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    private static (Key MainKey, bool Ctrl, bool Alt, bool Shift) ParseHotkey(string hotkeyStr)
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

    private bool IsHotkeyMainKey(string hotkeyString, Key pressedKey)
    {
        if (string.IsNullOrEmpty(hotkeyString) || hotkeyString.Equals("None", StringComparison.OrdinalIgnoreCase))
            return false;

        var (mainKey, _, _, _) = ParseHotkey(hotkeyString);
        return pressedKey == mainKey;
    }

    /// <summary>Tells whether the Star Citizen window is in the foreground. Replaceable for tests.</summary>
    internal Func<bool> GameForegroundProbe { get; set; }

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
    private readonly DispatcherTimer _ocrTimer = new();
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

    public PlayerPosition LastSentPos => _lastSentPos;
    public System.Collections.Concurrent.ConcurrentDictionary<string, PlayerPosition> RemotePositions => _remotePositions;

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

    // ─── Observable state ────────────────────────────────────────────────────
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _remoteHelmets = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, PlayerPosition> _remotePositions = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _remoteLanguages = new();
    public System.Collections.Concurrent.ConcurrentDictionary<string, string> RemoteLanguages => _remoteLanguages;

    private HailState _hailState = HailState.Idle;
    public HailState CurrentHailState { get => _hailState; set => Set(ref _hailState, value); }

    private string _hailPeerName = "";
    public string HailPeerName { get => _hailPeerName; set => Set(ref _hailPeerName, value); }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _remoteChannels = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _remoteRepeaters = new();
    private bool _wasRadioTransmitting = false;
    private readonly List<string> _availableChannels = [];
    public IReadOnlyList<string> AvailableChannels => _availableChannels;
    private string _activeChannel = "";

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

    private double _listenerHeadingX = 0.0;
    private double _listenerHeadingY = 1.0; // Default facing North / +Y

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
                if (_hasPosition && !string.IsNullOrEmpty(value) && oldVal != value)
                {
                    AddEventLog("GPS", $"Arrived at {value}");
                }
            }
        }
    }

    /// <summary>True once a position has been received; until then CurrentZone shows a waiting message.</summary>
    private bool _hasPosition;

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
        if (!_hasPosition)
        {
            CurrentZone = WaitingZoneText();
        }
    }

    private string _currentPos = "";
    public string CurrentPos { get => _currentPos; set => Set(ref _currentPos, value); }

    /// <summary>Shard read from Game.log (empty when unknown). Only used while log confirmation is enabled.</summary>
    private string _gameLogShard = "";

    /// <summary>Shard sent with the position: empty when log confirmation is disabled or the shard is unknown.</summary>
    private string EffectiveShard => Config.Config.UseGameLogConfirmation ? _gameLogShard : "";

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

    /// <summary>Clears the position when Game.log reports a session change and no new position follows.</summary>
    private readonly StalePositionGuard _stalePositionGuard = new();
    private readonly DispatcherTimer _stalePositionTimer = new() { Interval = TimeSpan.FromSeconds(1) };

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

    private bool _isPttProximityDown = false;
    private bool _isPttRadioDown = false;
    private bool _isPttProfileDown = false;
    private bool _isPttPaDown = false;
    public bool IsPttPaDown => _isPttPaDown;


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

    private PlayerPosition _lastSentPos = new();

    public MainViewModel()
    {
        GameForegroundProbe = _gameDetector.IsGameWindowForeground;
        _voiceCommandResetTimer.Tick += OnVoiceCommandResetTimerTick;
        Config.Load();
        _tts = new TtsService(Config);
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
        _keyHook.IgnoreInjectedKeys = !Config.Config.AllowInjectedHotkeys;
        _keyHook.KeyEvent += (key, isDown) =>
        {
            var cfg = Config.Config;

            if (cfg.EnableVoiceCommands)
            {
                if (isDown && IsHotkeyTriggered(cfg.VoiceCommandHotkey, key))
                {
                    if (_stt.IsModelReady && AreActionHotkeysAllowed(cfg))
                    {
                        HandleVoiceCommandHotkey(true);
                    }
                    return;
                }
                else if (!isDown && IsHotkeyMainKey(cfg.VoiceCommandHotkey, key))
                {
                    if (_stt.IsModelReady)
                    {
                        HandleVoiceCommandHotkey(false);
                    }
                    return;
                }
            }

            if (isDown)
            {
                if (IsHotkeyTriggered(cfg.PttProximityKey, key))
                {
                    _isPttProximityDown = cfg.EnablePttLatch ? !_isPttProximityDown : true;
                    UpdatePttState();
                }
                else if (IsHotkeyTriggered(cfg.PttRadioKey, key))
                {
                    _isPttRadioDown = cfg.EnablePttLatch ? !_isPttRadioDown : true;
                    UpdatePttState();
                }
                else if (IsHotkeyTriggered(cfg.PttProfileKey, key))
                {
                    _isPttProfileDown = cfg.EnablePttLatch ? !_isPttProfileDown : true;
                    UpdatePttState();
                }
                else if (IsHotkeyTriggered(cfg.PttPaKey, key))
                {
                    _isPttPaDown = cfg.EnablePttLatch ? !_isPttPaDown : true;
                    UpdatePttState();
                }
                else if (!AreActionHotkeysAllowed(cfg))
                {
                    // Toggle and action hotkeys are ignored while another application is in the foreground.
                }
                else if (IsHotkeyTriggered(cfg.InitiateHailKey, key))
                {
                    InitiateHailCall();
                }
                else if (IsHotkeyTriggered(cfg.AcceptHailKey, key))
                {
                    AcceptHailCall();
                }
                else if (IsHotkeyTriggered(cfg.DeclineHailKey, key))
                {
                    DeclineHailCall();
                }
                else if (IsHotkeyTriggered(cfg.HelmetToggleKey, key))
                {
                    ToggleHelmet();
                }
                else if (IsHotkeyTriggered(cfg.RadioCycleKey, key))
                {
                    CycleRadioChannel();
                }
                else if (IsHotkeyTriggered(cfg.WhisperModeHotkey, key))
                {
                    WhisperModeActive = !WhisperModeActive;
                }
                else if (IsHotkeyTriggered(cfg.MuteProximityKey, key))
                {
                    MicProximityMuted = !MicProximityMuted;
                    string msgKey = MicProximityMuted ? "MsgMicProximityMuted" : "MsgMicProximityUnmuted";
                    StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Microphone Proximity: {(MicProximityMuted ? "MUTED" : "UNMUTED")}";
                }
                else if (IsHotkeyTriggered(cfg.MuteRadioKey, key))
                {
                    MicRadioMuted = !MicRadioMuted;
                    string msgKey = MicRadioMuted ? "MsgMicRadioMuted" : "MsgMicRadioUnmuted";
                    StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Microphone Radio: {(MicRadioMuted ? "MUTED" : "UNMUTED")}";
                }
                else if (IsHotkeyTriggered(cfg.MuteProfileKey, key))
                {
                    MicProfileMuted = !MicProfileMuted;
                    string msgKey = MicProfileMuted ? "MsgMicProfileMuted" : "MsgMicProfileUnmuted";
                    StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Microphone Profile: {(MicProfileMuted ? "MUTED" : "UNMUTED")}";
                }
                else if (IsHotkeyTriggered(cfg.MuteAudioProximityKey, key))
                {
                    AudioProximityMuted = !AudioProximityMuted;
                    string msgKey = AudioProximityMuted ? "MsgAudioProximityMuted" : "MsgAudioProximityUnmuted";
                    StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Proximity audio: {(AudioProximityMuted ? "MUTED" : "UNMUTED")}";
                }
                else if (IsHotkeyTriggered(cfg.MuteAudioRadioKey, key))
                {
                    AudioRadioMuted = !AudioRadioMuted;
                    string msgKey = AudioRadioMuted ? "MsgAudioRadioMuted" : "MsgAudioRadioUnmuted";
                    StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Radio audio: {(AudioRadioMuted ? "MUTED" : "UNMUTED")}";
                }
                else if (IsHotkeyTriggered(cfg.MuteAudioProfileKey, key))
                {
                    AudioProfileMuted = !AudioProfileMuted;
                    string msgKey = AudioProfileMuted ? "MsgAudioProfileMuted" : "MsgAudioProfileUnmuted";
                    StatusMessage = Application.Current?.TryFindResource(msgKey) as string ?? $"Profile audio: {(AudioProfileMuted ? "MUTED" : "UNMUTED")}";
                }
            }
            else
            {
                if (!cfg.EnablePttLatch)
                {
                    if (IsHotkeyMainKey(cfg.PttProximityKey, key))
                    {
                        _isPttProximityDown = false;
                        UpdatePttState();
                    }
                    if (IsHotkeyMainKey(cfg.PttRadioKey, key))
                    {
                        _isPttRadioDown = false;
                        UpdatePttState();
                    }
                    if (IsHotkeyMainKey(cfg.PttProfileKey, key))
                    {
                        _isPttProfileDown = false;
                        UpdatePttState();
                    }
                    if (IsHotkeyMainKey(cfg.PttPaKey, key))
                    {
                        _isPttPaDown = false;
                        UpdatePttState();
                    }
                }
            }
        };
        _keyHook.Install();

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
        _gameDetector.PositionReceived += OnGrtprPositionReceived;
        _gameDetector.GameLogSessionChanged += session => RunOnUi(() => OnGameLogSessionChanged(session), "Game.log session");
        _stalePositionTimer.Tick += (_, _) => CheckStalePosition();
        _stalePositionTimer.Start();
        _gameDetector.GForceReceived += gforce => RunOnUi(() =>
        {
            if (Config.Config.EnableExertionDistortion)
            {
                GForce = gforce;
            }
        }, "g-force update");
        _gameDetector.ExertionReceived += exertion => RunOnUi(() =>
        {
            if (Config.Config.EnableExertionDistortion)
            {
                Exertion = exertion;
            }
        }, "exertion update");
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
        _ocrTimer.Tick += OnOcrTick;
        ApplyTrackingSource();

        // VU meter and transmitting indicator refresh
        var vuTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        vuTimer.Tick += (_, _) =>
        {
            var cfg = Config.Config;
            if (cfg.AudioMode == AudioMode.PTT)
            {
                bool anyPttPressed = _isPttProximityDown || _isPttRadioDown || _isPttProfileDown || _isVoiceCommandListening || IsCalibrationListening;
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
            _availableChannels.Clear();
            _availableChannels.AddRange(channels);
            _activeChannel = activeChan;
            ActiveChannelName = string.IsNullOrEmpty(activeChan) ? "General" : activeChan;
            UpdateDiscordPresence();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvailableChannels)));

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

                if (type == "welcome")
                {
                    if (doc.RootElement.TryGetProperty("players", out var playersEl) && playersEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var player in playersEl.EnumerateArray())
                        {
                            string name = player.GetProperty("name").GetString() ?? "";
                            if (IsLocalPlayer(name)) continue;

                            if (player.TryGetProperty("pos", out var posEl) && posEl.ValueKind == JsonValueKind.Object)
                            {
                                double x = posEl.GetProperty("x").GetDouble();
                                double y = posEl.GetProperty("y").GetDouble();
                                double z = posEl.GetProperty("z").GetDouble();
                                string zone = posEl.GetProperty("zone").GetString() ?? "";
                                string containerId = "";
                                if (posEl.TryGetProperty("container_id", out var cIdEl))
                                {
                                    containerId = cIdEl.GetString() ?? "";
                                }
                                string containerName = "";
                                if (posEl.TryGetProperty("container_name", out var cNameEl))
                                {
                                    containerName = cNameEl.GetString() ?? "";
                                }
                                _remotePositions[name] = new PlayerPosition 
                                { 
                                    X = x, 
                                    Y = y, 
                                    Z = z, 
                                    Zone = zone,
                                    ContainerID = containerId,
                                    ContainerName = containerName
                                };
                            }

                            if (player.TryGetProperty("helmet_on", out var helmEl))
                            {
                                _remoteHelmets[name] = helmEl.GetBoolean();
                            }

                            if (player.TryGetProperty("active_channel", out var chanEl))
                            {
                                _remoteChannels[name] = chanEl.GetString() ?? "";
                            }

                            if (player.TryGetProperty("is_radio_repeater", out var repEl))
                            {
                                _remoteRepeaters[name] = repEl.GetBoolean();
                            }

                            if (player.TryGetProperty("language", out var langEl))
                            {
                                _remoteLanguages[name] = langEl.GetString() ?? "en";
                            }
                        }
                    }
                }
                else if (type == "join")
                {
                    if (doc.RootElement.TryGetProperty("name", out var nameEl))
                    {
                        string remoteName = nameEl.GetString() ?? "";
                        if (doc.RootElement.TryGetProperty("active_channel", out var chanEl))
                        {
                            _remoteChannels[remoteName] = chanEl.GetString() ?? "";
                        }
                        if (doc.RootElement.TryGetProperty("is_radio_repeater", out var repEl))
                        {
                            _remoteRepeaters[remoteName] = repEl.GetBoolean();
                        }
                        if (doc.RootElement.TryGetProperty("language", out var langEl))
                        {
                            _remoteLanguages[remoteName] = langEl.GetString() ?? "en";
                        }
                    }
                }
                else if (type == "player_repeater")
                {
                    if (doc.RootElement.TryGetProperty("name", out var nameEl) &&
                        doc.RootElement.TryGetProperty("active", out var actEl))
                    {
                        string remoteName = nameEl.GetString() ?? "";
                        _remoteRepeaters[remoteName] = actEl.GetBoolean();
                    }
                }
                else if (type == "helmet")
                {
                    if (doc.RootElement.TryGetProperty("name", out var nameEl) &&
                        doc.RootElement.TryGetProperty("helmet_on", out var helmEl))
                    {
                        string remoteName = nameEl.GetString() ?? "";
                        bool remoteHelmet = helmEl.GetBoolean();
                        _remoteHelmets[remoteName] = remoteHelmet;
                    }
                }
                else if (type == "pos")
                {
                    if (doc.RootElement.TryGetProperty("name", out var nameEl) &&
                        doc.RootElement.TryGetProperty("pos", out var posEl))
                    {
                        string remoteName = nameEl.GetString() ?? "";
                        double x = posEl.GetProperty("x").GetDouble();
                        double y = posEl.GetProperty("y").GetDouble();
                        double z = posEl.GetProperty("z").GetDouble();
                        string zone = posEl.GetProperty("zone").GetString() ?? "";
                        string containerId = "";
                        if (posEl.TryGetProperty("container_id", out var cIdEl))
                        {
                            containerId = cIdEl.GetString() ?? "";
                        }
                        string containerName = "";
                        if (posEl.TryGetProperty("container_name", out var cNameEl))
                        {
                            containerName = cNameEl.GetString() ?? "";
                        }
                        _remotePositions[remoteName] = new PlayerPosition 
                        { 
                            X = x, 
                            Y = y, 
                            Z = z, 
                            Zone = zone,
                            ContainerID = containerId,
                            ContainerName = containerName
                        };
                    }
                }
                else if (type == "position_clear")
                {
                    if (doc.RootElement.TryGetProperty("name", out var nameEl))
                    {
                        _remotePositions.TryRemove(nameEl.GetString() ?? "", out _);
                    }
                }
                else if (type == "leave")
                {
                    if (doc.RootElement.TryGetProperty("name", out var nameEl))
                    {
                        string remoteName = nameEl.GetString() ?? "";
                        _remoteHelmets.TryRemove(remoteName, out _);
                        _remotePositions.TryRemove(remoteName, out _);
                        _remoteChannels.TryRemove(remoteName, out _);
                        _remoteRepeaters.TryRemove(remoteName, out _);
                        _remoteLanguages.TryRemove(remoteName, out _);
                        _playback.RemovePlayer(remoteName);
                    }
                }
                else if (type == "hail_ringing")
                {
                    if (doc.RootElement.TryGetProperty("peer", out var peerEl))
                    {
                        string peer = peerEl.GetString() ?? "";
                        CurrentHailState = HailState.Outgoing;
                        HailPeerName = peer;
                        StatusMessage = $"Hailing {peer}...";
                        _tts.Speak($"Hailing {peer}");
                        StartHailChimeLoop(HailState.Outgoing);
                    }
                }
                else if (type == "hail_incoming")
                {
                    if (doc.RootElement.TryGetProperty("peer", out var peerEl))
                    {
                        string peer = peerEl.GetString() ?? "";
                        CurrentHailState = HailState.Incoming;
                        HailPeerName = peer;
                        StatusMessage = $"Incoming hail from {peer}";
                        _tts.Speak($"Incoming call from {peer}");
                        StartHailChimeLoop(HailState.Incoming);
                    }
                }
                else if (type == "hail_connected")
                {
                    if (doc.RootElement.TryGetProperty("peer", out var peerEl))
                    {
                        string peer = peerEl.GetString() ?? "";
                        CurrentHailState = HailState.Connected;
                        HailPeerName = peer;
                        StatusMessage = $"Hail connected to {peer}";
                        _tts.Speak($"Call connected to {peer}");
                        StopHailChimeLoop();
                        _playback.PlayHailConnectedFeedback();
                    }
                }
                else if (type == "hail_disconnected")
                {
                    var prev = CurrentHailState;
                    CurrentHailState = HailState.Idle;
                    HailPeerName = "";
                    StatusMessage = "Hail disconnected.";
                    _tts.Speak("Call disconnected");
                    StopHailChimeLoop();
                    if (prev != HailState.Idle)
                    {
                        _playback.PlayHailDisconnectedFeedback();
                    }
                }
                else if (type == "hail_error")
                {
                    if (doc.RootElement.TryGetProperty("reason", out var reasonEl))
                    {
                        string reason = reasonEl.GetString() ?? "";
                        string friendlyReason = reason switch
                        {
                            "target_offline" => "Target player is offline.",
                            "out_of_range" => "Target is out of hailing range (5,000m).",
                            "busy" => "Target line is busy.",
                            _ => $"Call failed: {reason}"
                        };
                        StatusMessage = friendlyReason;
                        _tts.Speak(friendlyReason);
                    }
                    var prev = CurrentHailState;
                    CurrentHailState = HailState.Idle;
                    HailPeerName = "";
                    StopHailChimeLoop();
                    if (prev != HailState.Idle)
                    {
                        _playback.PlayHailDisconnectedFeedback();
                    }
                }
                else if (type == "player_channel")
                {
                    if (doc.RootElement.TryGetProperty("name", out var nameEl) &&
                        doc.RootElement.TryGetProperty("channel", out var chanEl))
                    {
                        string name = nameEl.GetString() ?? "";
                        string channel = chanEl.GetString() ?? "";
                        _remoteChannels[name] = channel;
                        if (IsLocalPlayer(name))
                        {
                            _activeChannel = channel;
                            ActiveChannelName = string.IsNullOrEmpty(channel) ? "General" : channel;
                            LogService.Info($"Active channel updated by server: {ActiveChannelName}");
                        }
                    }
                }
                else if (type == "channels_list")
                {
                    if (doc.RootElement.TryGetProperty("channels", out var chanEl) && chanEl.ValueKind == JsonValueKind.Array)
                    {
                        _availableChannels.Clear();
                        foreach (var item in chanEl.EnumerateArray())
                        {
                            var s = item.GetString();
                            if (s != null) _availableChannels.Add(s);
                        }
                        if (!_availableChannels.Contains(_activeChannel))
                        {
                            _activeChannel = _availableChannels.Contains("General") ? "General" : (_availableChannels.Count > 0 ? _availableChannels[0] : "");
                            ActiveChannelName = string.IsNullOrEmpty(_activeChannel) ? "General" : _activeChannel;
                        }
                        LogService.Info($"Available channels list updated by server. Count: {_availableChannels.Count}");
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvailableChannels)));
                    }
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
            _remoteHelmets.TryGetValue(name, out bool remoteHelmet);
            bool applyRadio = (type == 0x01 || type == 0x02) || (type == 0x00 && (localHelmet || remoteHelmet));

            // Calculate distance for radio degradation if it is a Radio packet (type 0x01)
            double distance = -1.0;
            if (type == 0x01)
            {
                if (_remotePositions.TryGetValue(name, out var remotePos))
                {
                    distance = CalculateEffectiveRadioDistance(name, remotePos);
                }
            }

            string speakerZone = "";
            if (_remotePositions.TryGetValue(name, out var remotePos2))
            {
                speakerZone = remotePos2.Zone ?? "";
            }
            string listenerZone = _lastSentPos.Zone ?? "";

            bool isIntercom = false;
            if (type == 0x01)
            {
                _remoteChannels.TryGetValue(name, out var remoteChan);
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
                _remoteLanguages.TryGetValue(name, out var remoteLang);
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

        _gameDetector.ChatReceived += (sender, message) =>
        {
            _tts.Speak($"{sender}: {message}");
            AddSubtitleLog($"[Game Chat] {sender}", message);
        };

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

    private void UpdatePttState()
    {
        bool isRadioTransmitting = _isPttRadioDown && !MicRadioMuted;
        if (isRadioTransmitting != _wasRadioTransmitting)
        {
            _playback.PlayLocalPttChime(isRadioTransmitting);
            _wasRadioTransmitting = isRadioTransmitting;
        }

        if (_isPttPaDown && Config.Config.EnableShipPa)
        {
            _capture.SetPttState(true, 0x03);
            IsTalking = true;
        }
        else if (_isPttProfileDown)
        {
            _capture.SetPttState(true, 0x02);
            IsTalking = !MicProfileMuted;
        }
        else if (_isPttRadioDown)
        {
            _capture.SetPttState(true, 0x01);
            IsTalking = !MicRadioMuted;
        }
        else if (_isPttProximityDown && Config.Config.AudioMode == AudioMode.PTT)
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
        if (_availableChannels.Count == 0) return;
        int idx = _availableChannels.IndexOf(_activeChannel);
        int nextIdx = (idx + 1) % _availableChannels.Count;
        _activeChannel = _availableChannels[nextIdx];
        ActiveChannelName = _activeChannel;

        await _posWs.SetChannelAsync(_activeChannel);
        UpdateDiscordPresence();
    }

    public async Task ChangeRadioChannelAsync(string channel)
    {
        if (!_availableChannels.Contains(channel)) return;
        _activeChannel = channel;
        ActiveChannelName = channel;

        await _posWs.SetChannelAsync(channel);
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

    private void OnGrtprPositionReceived(PlayerPosition pos)
    {
        if (!Config.Config.UseGrtpr) return;
        RunOnUiAsync(() => ProcessNewPositionAsync(pos), "Game.log position");
    }

    /// <summary>True while an OCR capture runs on the thread pool; further timer ticks are skipped meanwhile.</summary>
    private bool _ocrCaptureInProgress;

    private async void OnOcrTick(object? sender, EventArgs e)
    {
        if (Config.Config.UseGrtpr) return;
        if (_ocrCaptureInProgress) return;
        if (!_gameDetector.CheckIfGameFocused()) return;

        _ocrCaptureInProgress = true;
        try
        {
            var cfg = Config.Config;
            var gameRect = _gameDetector.GetGameClientRectInScreenCoords();
            var capturedAtUtc = DateTime.UtcNow;
            var pos = await Task.Run(() =>
                _ocr.Capture(cfg.OcrMonitorIndex, cfg.OcrRegion, gameRect));

            if (pos == null) return;

            await ProcessNewPositionAsync(pos, capturedAtUtc);
        }
        catch (Exception ex)
        {
            LogService.Error("OCR capture failed", ex);
        }
        finally
        {
            _ocrCaptureInProgress = false;
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread. Called from the UI thread it runs inline; from any other
    /// thread it is queued without blocking the caller (unlike Dispatcher.Invoke) and exceptions are logged.
    /// </summary>
    private void RunOnUi(Action action, string context)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                LogService.Error($"UI handler failed ({context})", ex);
            }
            return;
        }

        if (dispatcher.HasShutdownStarted) return;
        var operation = dispatcher.InvokeAsync(action);
        operation.Task.ContinueWith(
            t => LogService.Error($"UI handler failed ({context})", t.Exception?.GetBaseException()),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    /// <summary>
    /// Asynchronous variant of <see cref="RunOnUi"/>: the returned task is always observed so exceptions thrown
    /// after an await are logged instead of being lost (as they were with Dispatcher.Invoke(async () => ...)).
    /// </summary>
    private void RunOnUiAsync(Func<Task> action, string context)
    {
        var dispatcher = Application.Current?.Dispatcher;
        Task task;
        try
        {
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                task = action();
            }
            else
            {
                if (dispatcher.HasShutdownStarted) return;
                task = dispatcher.InvokeAsync(action).Task.Unwrap();
            }
        }
        catch (Exception ex)
        {
            LogService.Error($"UI handler failed ({context})", ex);
            return;
        }

        task.ContinueWith(
            t => LogService.Error($"UI handler failed ({context})", t.Exception?.GetBaseException()),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    /// <summary>
    /// Handles a Game.log session change: updates the shard and, on join or leave, starts the delayed
    /// invalidation of the current position. Ignored while log confirmation is disabled.
    /// </summary>
    private void OnGameLogSessionChanged(GameLogSessionSnapshot session)
    {
        _gameLogShard = session.Shard;
        RefreshShardText();
        if (!Config.Config.UseGameLogConfirmation) return;

        switch (session.Kind)
        {
            case GameLogSessionEvent.JoinedWorld:
                AddEventLog("GPS", string.IsNullOrEmpty(session.Shard) ? "Joined a game server" : $"Joined shard {session.Shard}");
                _stalePositionGuard.Arm(DateTime.UtcNow);
                break;
            case GameLogSessionEvent.LeftWorld:
                AddEventLog("GPS", "Left the game world");
                _stalePositionGuard.Arm(DateTime.UtcNow);
                break;
            case GameLogSessionEvent.Recovered:
                // The log shows that the last session already ended: a position still shown is stale
                // unless a new one is captured
                if (session.SessionEnded && _hasPosition)
                {
                    _stalePositionGuard.Arm(DateTime.UtcNow);
                }
                break;
        }
    }

    private void CheckStalePosition()
    {
        if (!Config.Config.UseGameLogConfirmation)
        {
            _stalePositionGuard.Disarm();
            return;
        }
        if (_stalePositionGuard.ShouldClear(DateTime.UtcNow))
        {
            RunOnUiAsync(ClearLocalPositionAsync, "stale position");
        }
    }

    /// <summary>
    /// Forgets the local position (left the game world): the server removes the player from proximity and the
    /// location panel shows its waiting text again. A new valid position restores everything.
    /// </summary>
    private async Task ClearLocalPositionAsync()
    {
        if (!_hasPosition) return;
        LogService.Info("No new position after the Game.log session event: clearing the local position.");

        _hasPosition = false;
        UpdateIntercomChannels(_lastSentPos.ContainerID, "");
        _lastSentPos = new PlayerPosition();
        CurrentZone = WaitingZoneText();
        CurrentPos = "";
        AddEventLog("GPS", "Position cleared (no position since leaving the game world)");
        UpdateDiscordPresence();

        if (PosConnected)
        {
            await _posWs.SendPositionClearAsync();
        }
    }

    /// <summary>Updates the local intercom channel list when the container changes.</summary>
    private void UpdateIntercomChannels(string oldContainerID, string newContainerID)
    {
        if (oldContainerID == newContainerID) return;

        if (!string.IsNullOrEmpty(oldContainerID))
        {
            string oldIntercom = "Intercom_" + oldContainerID;
            if (_availableChannels.Contains(oldIntercom))
            {
                _availableChannels.Remove(oldIntercom);
                if (_activeChannel == oldIntercom)
                {
                    _activeChannel = "General";
                    ActiveChannelName = "General";
                }
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvailableChannels)));
            }
        }
        if (!string.IsNullOrEmpty(newContainerID))
        {
            string newIntercom = "Intercom_" + newContainerID;
            if (!_availableChannels.Contains(newIntercom))
            {
                _availableChannels.Add(newIntercom);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvailableChannels)));
            }
        }
    }

    private async Task ProcessNewPositionAsync(PlayerPosition pos, DateTime? capturedAtUtc = null)
    {
        _stalePositionGuard.OnPosition(capturedAtUtc ?? DateTime.UtcNow);
        pos.Shard = EffectiveShard;

        // Parse ContainerID and ContainerName from Zone if inside a vehicle
        string zone = pos.Zone;
        if (!string.IsNullOrEmpty(zone))
        {
            int lastSep = Math.Max(zone.LastIndexOf('_'), zone.LastIndexOf(' '));
            if (lastSep > 0)
            {
                string lastPart = zone.Substring(lastSep + 1);
                if (int.TryParse(lastPart, out _))
                {
                    pos.ContainerName = zone.Substring(0, lastSep);
                    pos.ContainerID = zone.Replace(' ', '_');
                }
            }
        }

        UpdateIntercomChannels(_lastSentPos.ContainerID, pos.ContainerID);

        bool firstPosition = !_hasPosition;
        _hasPosition = true;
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

        // Update playback service with current listener position
        _playback.ListenerX = pos.X;
        _playback.ListenerY = pos.Y;
        _playback.ListenerZ = pos.Z;

        // Estimate heading if moved significantly and it's not the initial frame
        if (_lastSentPos.X != 0 || _lastSentPos.Y != 0)
        {
            double dx = pos.X - _lastSentPos.X;
            double dy = pos.Y - _lastSentPos.Y;
            double distMoved = Math.Sqrt(dx * dx + dy * dy);
            if (distMoved > 0.5)
            {
                _listenerHeadingX = dx / distMoved;
                _listenerHeadingY = dy / distMoved;
            }
        }

        _playback.ListenerHeadingX = _listenerHeadingX;
        _playback.ListenerHeadingY = _listenerHeadingY;

        // Send only if changed significantly (1m threshold)
        bool changed =
            Math.Abs(pos.X - _lastSentPos.X) > 1 ||
            Math.Abs(pos.Y - _lastSentPos.Y) > 1 ||
            Math.Abs(pos.Z - _lastSentPos.Z) > 1 ||
            pos.Zone != _lastSentPos.Zone ||
            pos.ParentZone != _lastSentPos.ParentZone ||
            Math.Abs(pos.ParentX - _lastSentPos.ParentX) > 1 ||
            Math.Abs(pos.ParentY - _lastSentPos.ParentY) > 1 ||
            Math.Abs(pos.ParentZ - _lastSentPos.ParentZ) > 1 ||
            pos.Shard != _lastSentPos.Shard;

        if (changed && PosConnected)
        {
            bool zoneChanged = pos.Zone != _lastSentPos.Zone || string.IsNullOrEmpty(_lastSentPos.Zone);
            await _posWs.SendPositionAsync(pos);
            _lastSentPos = pos;
            if (zoneChanged)
            {
                UpdateDiscordPresence();
            }
        }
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
        var cfg = Config.Config;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UsesGameLogPosition)));
        RefreshWaitingZoneText();
        if (cfg.UseGrtpr)
        {
            LogService.Info("Position Tracking: Using Game.log Reader (GRTPR). Disabling OCR Engine.");
            _ocrTimer.Stop();
            if (_ocr.IsInitialized)
            {
                _ocr.ReleaseEngine();
            }
        }
        else
        {
            LogService.Info("Position Tracking: Using OCR Screen Scanner. Initializing Tesseract Engine.");
            try
            {
                var tessDir = ConfigService.EnsureTessdata();
                // No-op when the engine already exists for this data folder (settings re-applied).
                _ocr.Initialize(tessDir);
            }
            catch (Exception ex)
            {
                StatusMessage = $"OCR init failed: {ex.Message}";
                LogService.Error("OCR initialization failed", ex);
            }

            _ocrTimer.Interval = TimeSpan.FromMilliseconds(cfg.OcrIntervalMs);
            if (!_ocrTimer.IsEnabled)
            {
                _ocrTimer.Start();
            }
        }
    }

    public void ApplySettings()
    {
        LogService.Info("ApplySettings: Applying settings update...");
        // Update general logging switch instantly
        LogService.EnableGeneralLogs = Config.Config.EnableGeneralLogs;
        _keyHook.IgnoreInjectedKeys = !Config.Config.AllowInjectedHotkeys;

        if (Application.Current != null)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                ThemeManager.ApplyTheme(Config.Config.HudTheme);
            }));
        }
        _gameDetector.CustomGameLogPath = Config.Config.CustomGameLogPath;
        if (!Config.Config.UseGameLogConfirmation)
        {
            _stalePositionGuard.Disarm();
        }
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
            if (_isPttProfileDown)
            {
                return MicProfileMuted 
                    ? (Application.Current?.TryFindResource("MicProfilePttMuted") as string ?? "Profile PTT (Muted)")
                    : (Application.Current?.TryFindResource("MicProfilePttOn") as string ?? "Profile PTT (ON)");
            }
            else if (_isPttRadioDown)
            {
                return MicRadioMuted 
                    ? (Application.Current?.TryFindResource("MicRadioPttMuted") as string ?? "Radio Channel PTT (Muted)")
                    : (Application.Current?.TryFindResource("MicRadioPttOn") as string ?? "Radio Channel PTT (ON)");
            }
            else if (_isPttProximityDown && cfg.AudioMode == AudioMode.PTT)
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
                bool activePtt = (_isPttProfileDown && !MicProfileMuted) || 
                                 (_isPttRadioDown && !MicRadioMuted) || 
                                 (_isPttProximityDown && !MicProximityMuted);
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
        _ocrTimer.Stop();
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

    public double CalculateEffectiveRadioDistance(string senderName, PlayerPosition senderPos)
    {
        // 1. If radio repeaters are disabled globally or on client, or if sender/receiver in different zones, return direct distance or infinity
        if (!Config.Config.EnableRadioRepeaters || senderPos.Zone != _lastSentPos.Zone)
        {
            if (senderPos.Zone != _lastSentPos.Zone) return 99999.0;
            double dx = senderPos.X - _lastSentPos.X;
            double dy = senderPos.Y - _lastSentPos.Y;
            double dz = senderPos.Z - _lastSentPos.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // 2. Identify all possible node positions in the same zone
        var nodes = new List<(string Name, PlayerPosition Pos)>();
        nodes.Add((senderName, senderPos));
        
        foreach (var kvp in _remotePositions)
        {
            string name = kvp.Key;
            PlayerPosition pos = kvp.Value;
            if (name == senderName) continue;
            
            // Check if this player is a repeater in the same zone
            _remoteRepeaters.TryGetValue(name, out bool isRep);
            if (isRep && pos.Zone == senderPos.Zone)
            {
                nodes.Add((name, pos));
            }
        }
        
        // Add local player (destination)
        string localName = LocalPlayerName;
        nodes.Add((localName, _lastSentPos));

        int n = nodes.Count;
        
        // Find a path from sender (index 0) to local player (index n-1)
        // that minimizes the maximum hop distance along the path.
        double[] maxHopDist = new double[n];
        int[] parent = new int[n];
        for (int i = 0; i < n; i++)
        {
            maxHopDist[i] = double.MaxValue;
            parent[i] = -1;
        }
        maxHopDist[0] = 0;

        bool[] visited = new bool[n];

        for (int step = 0; step < n; step++)
        {
            // Find unvisited node with minimum maxHopDist
            int u = -1;
            double minDist = double.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (!visited[i] && maxHopDist[i] < minDist)
                {
                    minDist = maxHopDist[i];
                    u = i;
                }
            }

            if (u == -1) break;
            visited[u] = true;

            if (u == n - 1) break;

            // Relax neighbors
            for (int v = 0; v < n; v++)
            {
                if (visited[v]) continue;

                double dx = nodes[u].Pos.X - nodes[v].Pos.X;
                double dy = nodes[u].Pos.Y - nodes[v].Pos.Y;
                double dz = nodes[u].Pos.Z - nodes[v].Pos.Z;
                double edgeDist = Math.Sqrt(dx * dx + dy * dy + dz * dz);

                // Hops must be under 8000m
                if (edgeDist <= 8000.0)
                {
                    double currentMaxHop = Math.Max(maxHopDist[u], edgeDist);
                    if (currentMaxHop < maxHopDist[v])
                    {
                        maxHopDist[v] = currentMaxHop;
                        parent[v] = u;
                    }
                }
            }
        }

        double routedMaxHop = maxHopDist[n - 1];
        if (routedMaxHop > 8000.0)
        {
            // No path under 8000m exists
            double directDx = senderPos.X - _lastSentPos.X;
            double directDy = senderPos.Y - _lastSentPos.Y;
            double directDz = senderPos.Z - _lastSentPos.Z;
            return Math.Sqrt(directDx * directDx + directDy * directDy + directDz * directDz);
        }

        // Trace path to count hops
        int hops = 0;
        int curr = n - 1;
        while (curr != 0 && parent[curr] != -1)
        {
            hops++;
            curr = parent[curr];
        }

        double penalty = hops > 1 ? 650.0 * (hops - 1) : 0.0;
        return routedMaxHop + penalty;
    }

    public void SetMockPttPaState(bool isDown)
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            _isPttPaDown = isDown;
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

        if (!string.IsNullOrEmpty(_activeChannel))
        {
            state = $"On Radio: {_activeChannel}";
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
        var result = _voiceCommand.ParseAndExecute(text, Config.Config.Language, _availableChannels, Config.Config.VoiceCommandConfidence, Config.Config.VoiceMacros);
        
        if (IsCalibrationActive)
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                CalibrationDetectedText = text;
                CalibrationConfidence = result.Similarity;
                if (result.Action != VoiceCommandAction.None)
                {
                    string actionLabel = result.Action switch
                    {
                        VoiceCommandAction.VisorToggle => Application.Current?.TryFindResource("LblHelmetToggle") as string ?? "Visor Toggle",
                        VoiceCommandAction.MicMuteProximity => "Mute Proximity",
                        VoiceCommandAction.MicUnmuteProximity => "Unmute Proximity",
                        VoiceCommandAction.MicMuteRadio => "Mute Radio",
                        VoiceCommandAction.MicUnmuteRadio => "Unmute Radio",
                        VoiceCommandAction.MicMuteProfile => "Mute Profile",
                        VoiceCommandAction.MicUnmuteProfile => "Unmute Profile",
                        VoiceCommandAction.MicMuteAll => "Mute All",
                        VoiceCommandAction.MicUnmuteAll => "Unmute All",
                        VoiceCommandAction.RadioChannelSwitch => $"Channel: {result.TargetChannel}",
                        VoiceCommandAction.VoiceChangerProfile => $"Voice Changer: {result.TargetProfile}",
                        VoiceCommandAction.ShipPowerToggle => "Toggle Ship Power",
                        VoiceCommandAction.ShipDoorsToggle => "Toggle Ship Doors",
                        VoiceCommandAction.ShipShieldsFront => "Shields Forward",
                        VoiceCommandAction.ShipLandingGearToggle => "Toggle Landing Gear",
                        VoiceCommandAction.ShipEnginesToggle => "Toggle Engines",
                        VoiceCommandAction.ShipWeaponsToggle => "Toggle Weapons",
                        VoiceCommandAction.ShipShieldsToggle => "Toggle Shields",
                        VoiceCommandAction.ShipShieldsReset => "Equalize Shields",
                        VoiceCommandAction.ShipVtolToggle => "Toggle VTOL",
                        VoiceCommandAction.ShipQuantumSpool => "Spool Quantum Drive",
                        VoiceCommandAction.ShipCruiseControl => "Toggle Cruise Control",
                        VoiceCommandAction.ShipLandingRequest => "Request Landing",
                        VoiceCommandAction.ShipFlyMode => "Flight Mode",
                        VoiceCommandAction.ShipScanMode => "Scanning Mode",
                        VoiceCommandAction.ShipMiningMode => "Mining Mode",
                        VoiceCommandAction.ShipSalvageMode => "Salvage Mode",
                        VoiceCommandAction.ShipPowerWeapons => "Power Weapons",
                        VoiceCommandAction.ShipPowerShields => "Power Shields",
                        VoiceCommandAction.ShipPowerEngines => "Power Engines",
                        VoiceCommandAction.ShipPowerReset => "Balance Power",
                        VoiceCommandAction.ShipDecoy => "Launch Decoy",
                        VoiceCommandAction.ShipNoise => "Launch Noise",
                        VoiceCommandAction.ShipLights => "Toggle Lights",
                        VoiceCommandAction.ShipPrepareForLanding => "Prepare for Landing",
                        VoiceCommandAction.ShipPrepareForCombat => "Prepare for Combat",
                        VoiceCommandAction.CustomMacro => result.MatchedMacro != null ? result.MatchedMacro.Name : "Custom Macro",
                        _ => result.Action.ToString()
                    };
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
                string actionLabel = result.Action switch
                {
                    VoiceCommandAction.VisorToggle => Application.Current?.TryFindResource("LblHelmetToggle") as string ?? "Visor Toggle",
                    VoiceCommandAction.MicMuteProximity => "Mute Proximity",
                    VoiceCommandAction.MicUnmuteProximity => "Unmute Proximity",
                    VoiceCommandAction.MicMuteRadio => "Mute Radio",
                    VoiceCommandAction.MicUnmuteRadio => "Unmute Radio",
                    VoiceCommandAction.MicMuteProfile => "Mute Profile",
                    VoiceCommandAction.MicUnmuteProfile => "Unmute Profile",
                    VoiceCommandAction.MicMuteAll => "Mute All",
                    VoiceCommandAction.MicUnmuteAll => "Unmute All",
                    VoiceCommandAction.RadioChannelSwitch => $"Channel: {result.TargetChannel}",
                    VoiceCommandAction.VoiceChangerProfile => $"Voice Changer: {result.TargetProfile}",
                    VoiceCommandAction.ShipPowerToggle => "Toggle Ship Power",
                    VoiceCommandAction.ShipDoorsToggle => "Toggle Ship Doors",
                    VoiceCommandAction.ShipShieldsFront => "Shields Forward",
                    VoiceCommandAction.ShipLandingGearToggle => "Toggle Landing Gear",
                    VoiceCommandAction.ShipEnginesToggle => "Toggle Engines",
                    VoiceCommandAction.ShipWeaponsToggle => "Toggle Weapons",
                    VoiceCommandAction.ShipShieldsToggle => "Toggle Shields",
                    VoiceCommandAction.ShipShieldsReset => "Equalize Shields",
                    VoiceCommandAction.ShipVtolToggle => "Toggle VTOL",
                    VoiceCommandAction.ShipQuantumSpool => "Spool Quantum Drive",
                    VoiceCommandAction.ShipCruiseControl => "Toggle Cruise Control",
                    VoiceCommandAction.ShipLandingRequest => "Request Landing",
                    VoiceCommandAction.ShipFlyMode => "Flight Mode",
                    VoiceCommandAction.ShipScanMode => "Scanning Mode",
                    VoiceCommandAction.ShipMiningMode => "Mining Mode",
                    VoiceCommandAction.ShipSalvageMode => "Salvage Mode",
                    VoiceCommandAction.ShipPowerWeapons => "Power Weapons",
                    VoiceCommandAction.ShipPowerShields => "Power Shields",
                    VoiceCommandAction.ShipPowerEngines => "Power Engines",
                    VoiceCommandAction.ShipPowerReset => "Balance Power",
                    VoiceCommandAction.ShipDecoy => "Launch Decoy",
                    VoiceCommandAction.ShipNoise => "Launch Noise",
                    VoiceCommandAction.ShipLights => "Toggle Lights",
                    VoiceCommandAction.ShipPrepareForLanding => "Prepare for Landing",
                    VoiceCommandAction.ShipPrepareForCombat => "Prepare for Combat",
                    VoiceCommandAction.CustomMacro => result.MatchedMacro != null ? result.MatchedMacro.Name : "Custom Macro",
                    _ => "Command"
                };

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

    private CancellationTokenSource? _hailChimeCts;

    private void StartHailChimeLoop(HailState state)
    {
        _hailChimeCts?.Cancel();
        _hailChimeCts = new CancellationTokenSource();
        var ct = _hailChimeCts.Token;

        Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    if (state == HailState.Outgoing && CurrentHailState == HailState.Outgoing)
                    {
                        _playback.PlayOutgoingHailFeedback();
                        await Task.Delay(2000, ct);
                    }
                    else if (state == HailState.Incoming && CurrentHailState == HailState.Incoming)
                    {
                        _playback.PlayIncomingHailFeedback();
                        await Task.Delay(1500, ct);
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                LogService.Error("Error in HailChimeLoop", ex);
            }
        }, ct);
    }

    private void StopHailChimeLoop()
    {
        _hailChimeCts?.Cancel();
        _hailChimeCts = null;
    }

    public async Task InitiateHailCallAsync()
    {
        if (!_posWs.IsConnected)
        {
            StatusMessage = "Cannot initiate call: Disconnected from position server.";
            return;
        }

        if (CurrentHailState != HailState.Idle)
        {
            StatusMessage = "Cannot initiate call: Already in a calling state.";
            return;
        }

        var localPos = LastSentPos;
        if (localPos == null || localPos.IsEmpty)
        {
            StatusMessage = "Cannot initiate call: Your location is unknown.";
            return;
        }

        string? closestPlayerName = null;
        double minDistance = double.MaxValue;

        foreach (var kvp in _remotePositions)
        {
            var remotePos = kvp.Value;
            if (remotePos.Zone != localPos.Zone) continue;

            double dx = remotePos.X - localPos.X;
            double dy = remotePos.Y - localPos.Y;
            double dz = remotePos.Z - localPos.Z;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);

            if (dist <= 5000.0 && dist < minDistance)
            {
                minDistance = dist;
                closestPlayerName = kvp.Key;
            }
        }

        if (closestPlayerName == null)
        {
            StatusMessage = "No cockpit targets found within 5,000m.";
            return;
        }

        StatusMessage = $"Initiating private calling link to {closestPlayerName}...";
        await _posWs.SendHailRequestAsync(closestPlayerName);
    }

    public void InitiateHailCall()
    {
        _ = InitiateHailCallAsync();
    }

    public async Task AcceptHailCallAsync()
    {
        if (CurrentHailState != HailState.Incoming) return;
        StatusMessage = "Accepting incoming call...";
        await _posWs.SendHailAcceptAsync();
    }

    public void AcceptHailCall()
    {
        _ = AcceptHailCallAsync();
    }

    public async Task DeclineHailCallAsync()
    {
        if (CurrentHailState == HailState.Idle) return;
        StatusMessage = "Ending call...";
        await _posWs.SendHailDeclineAsync();
    }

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
