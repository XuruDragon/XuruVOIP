using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Controllers;

/// <summary>
/// Local position tracking: OCR capture ticks or Game.log (GRTPR) positions, change detection and sending to the
/// position server, listener heading estimation, Game.log session handling (shard, delayed invalidation of a
/// stale position) and quantum travel reporting. UI state (zone and coordinate text, event log, Discord presence,
/// intercom channels) is left to the owner through events, all raised on the UI thread.
/// </summary>
public sealed class PositionTrackingController
{
    private readonly ConfigService _config;
    private readonly OcrService _ocr;
    private readonly GameDetectionService _gameDetector;
    private readonly IPositionSender _sender;
    private readonly IUiDispatcher _ui;
    private readonly IUiTimer _ocrTimer;
    private readonly IUiTimer _stalePositionTimer;
    private readonly Func<bool> _isPositionConnected;
    private readonly Func<DateTime> _utcNow;

    /// <summary>Clears the position when Game.log reports a session change and no new position follows.</summary>
    private readonly StalePositionGuard _stalePositionGuard = new();

    /// <summary>True while an OCR capture runs on the thread pool; further timer ticks are skipped meanwhile.</summary>
    private bool _ocrCaptureInProgress;

    /// <summary>True once a position has been received; until then the zone shows a waiting message.</summary>
    private bool _hasPosition;

    /// <summary>Shard read from Game.log (empty when unknown). Only used while log confirmation is enabled.</summary>
    private string _gameLogShard = "";

    private double _listenerHeadingX = 0.0;
    private double _listenerHeadingY = 1.0; // Default facing North / +Y

    /// <param name="config">Live configuration (read on each use).</param>
    /// <param name="ocr">OCR engine used for screen captures.</param>
    /// <param name="gameDetector">Game window, Game.log positions and session events, quantum reporting.</param>
    /// <param name="sender">Position server channel.</param>
    /// <param name="ui">UI thread dispatcher.</param>
    /// <param name="ocrTimer">Timer driving OCR captures.</param>
    /// <param name="stalePositionTimer">One second timer checking the stale position guard.</param>
    /// <param name="isPositionConnected">True while the position server connection is established.</param>
    /// <param name="utcNow">UTC clock; defaults to <see cref="DateTime.UtcNow"/>.</param>
    public PositionTrackingController(
        ConfigService config,
        OcrService ocr,
        GameDetectionService gameDetector,
        IPositionSender sender,
        IUiDispatcher ui,
        IUiTimer ocrTimer,
        IUiTimer stalePositionTimer,
        Func<bool> isPositionConnected,
        Func<DateTime>? utcNow = null)
    {
        _config = config;
        _ocr = ocr;
        _gameDetector = gameDetector;
        _sender = sender;
        _ui = ui;
        _ocrTimer = ocrTimer;
        _stalePositionTimer = stalePositionTimer;
        _isPositionConnected = isPositionConnected;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>Raised when the container changes (old id, new id); either may be empty.</summary>
    public event Action<string, string>? ContainerChanged;

    /// <summary>Raised for each accepted position, before it is sent. The flag is true for the first position.</summary>
    public event Action<PlayerPosition, bool>? PositionDisplayed;

    /// <summary>Raised with the new listener position and heading (unit vector X, Y) for spatial audio.</summary>
    public event Action<PlayerPosition, double, double>? ListenerMoved;

    /// <summary>Raised after a position with a new zone was sent to the server.</summary>
    public event Action? ZoneSent;

    /// <summary>Raised after the local position was cleared (no position since leaving the game world).</summary>
    public event Action? PositionCleared;

    /// <summary>Raised when the Game.log shard changed.</summary>
    public event Action? ShardChanged;

    /// <summary>Raised with a message for the GPS category of the event log.</summary>
    public event Action<string>? GpsEvent;

    /// <summary>Raised when the OCR engine could not be initialized.</summary>
    public event Action<Exception>? OcrInitializationFailed;

    /// <summary>True once a position has been received and not cleared since.</summary>
    public bool HasPosition => _hasPosition;

    /// <summary>Last position sent to the server (empty before the first one).</summary>
    public PlayerPosition LastSentPos { get; internal set; } = new();

    /// <summary>Shard sent with the position: empty when log confirmation is disabled or the shard is unknown.</summary>
    public string EffectiveShard => _config.Config.UseGameLogConfirmation ? _gameLogShard : "";

    /// <summary>Subscribes to the game detector and the timers and starts the stale position check.</summary>
    public void Start()
    {
        _gameDetector.PositionReceived += OnGrtprPositionReceived;
        _gameDetector.GameLogSessionChanged += session => _ui.Run(() => OnGameLogSessionChanged(session), "Game.log session");
        _stalePositionTimer.Tick += (_, _) => CheckStalePosition();
        _stalePositionTimer.Start();
        _ocrTimer.Tick += OnOcrTick;
    }

    /// <summary>Stops OCR captures (shutdown).</summary>
    public void StopOcr() => _ocrTimer.Stop();

    /// <summary>Starts OCR captures or the Game.log reader according to the configuration.</summary>
    public void ApplyTrackingSource()
    {
        var cfg = _config.Config;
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
                OcrInitializationFailed?.Invoke(ex);
                LogService.Error("OCR initialization failed", ex);
            }

            _ocrTimer.Interval = TimeSpan.FromMilliseconds(cfg.OcrIntervalMs);
            if (!_ocrTimer.IsEnabled)
            {
                _ocrTimer.Start();
            }
        }
    }

    /// <summary>Stops waiting for a position after a session event when log confirmation was disabled.</summary>
    public void ApplyConfirmationSetting()
    {
        if (!_config.Config.UseGameLogConfirmation)
        {
            _stalePositionGuard.Disarm();
        }
    }

    private void OnGrtprPositionReceived(PlayerPosition pos)
    {
        if (!_config.Config.UseGrtpr) return;
        _ui.RunAsync(() => ProcessNewPositionAsync(pos), "Game.log position");
    }

    private async void OnOcrTick(object? sender, EventArgs e)
    {
        if (_config.Config.UseGrtpr) return;
        if (_ocrCaptureInProgress) return;
        if (!_gameDetector.CheckIfGameFocused()) return;

        _ocrCaptureInProgress = true;
        try
        {
            var cfg = _config.Config;
            var gameRect = _gameDetector.GetGameClientRectInScreenCoords();
            var capturedAtUtc = _utcNow();
            var pos = await Task.Run(() =>
                _ocr.Capture(cfg.OcrMonitorIndex, cfg.OcrRegion, gameRect));

            if (pos == null) return;

            // Quantum travel starts are detected from the OCR speed (Game.log only reports the arrival)
            _gameDetector.ReportPosition(pos);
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
    /// Handles a Game.log session change: updates the shard and, on join or leave, starts the delayed
    /// invalidation of the current position. Ignored while log confirmation is disabled.
    /// </summary>
    internal void OnGameLogSessionChanged(GameLogSessionSnapshot session)
    {
        _gameLogShard = session.Shard;
        ShardChanged?.Invoke();
        if (!_config.Config.UseGameLogConfirmation) return;

        switch (session.Kind)
        {
            case GameLogSessionEvent.JoinedWorld:
                GpsEvent?.Invoke(string.IsNullOrEmpty(session.Shard) ? "Joined a game server" : $"Joined shard {session.Shard}");
                _stalePositionGuard.Arm(_utcNow());
                break;
            case GameLogSessionEvent.LeftWorld:
                GpsEvent?.Invoke("Left the game world");
                _stalePositionGuard.Arm(_utcNow());
                break;
            case GameLogSessionEvent.Recovered:
                // The log shows that the last session already ended: a position still shown is stale
                // unless a new one is captured
                if (session.SessionEnded && _hasPosition)
                {
                    _stalePositionGuard.Arm(_utcNow());
                }
                break;
        }
    }

    internal void CheckStalePosition()
    {
        if (!_config.Config.UseGameLogConfirmation)
        {
            _stalePositionGuard.Disarm();
            return;
        }
        if (_stalePositionGuard.ShouldClear(_utcNow()))
        {
            _ui.RunAsync(ClearLocalPositionAsync, "stale position");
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
        ContainerChanged?.Invoke(LastSentPos.ContainerID, "");
        LastSentPos = new PlayerPosition();
        PositionCleared?.Invoke();

        if (_isPositionConnected())
        {
            await _sender.SendPositionClearAsync();
        }
    }

    internal async Task ProcessNewPositionAsync(PlayerPosition pos, DateTime? capturedAtUtc = null)
    {
        _stalePositionGuard.OnPosition(capturedAtUtc ?? _utcNow());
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

        var lastSentPos = LastSentPos;
        ContainerChanged?.Invoke(lastSentPos.ContainerID, pos.ContainerID);

        bool firstPosition = !_hasPosition;
        _hasPosition = true;
        PositionDisplayed?.Invoke(pos, firstPosition);

        // Estimate heading if moved significantly and it's not the initial frame
        if (lastSentPos.X != 0 || lastSentPos.Y != 0)
        {
            double dx = pos.X - lastSentPos.X;
            double dy = pos.Y - lastSentPos.Y;
            double distMoved = Math.Sqrt(dx * dx + dy * dy);
            if (distMoved > 0.5)
            {
                _listenerHeadingX = dx / distMoved;
                _listenerHeadingY = dy / distMoved;
            }
        }

        // Update the listener position and heading used by spatial audio
        ListenerMoved?.Invoke(pos, _listenerHeadingX, _listenerHeadingY);

        if (HasChangedSignificantly(pos, lastSentPos) && _isPositionConnected())
        {
            bool zoneChanged = pos.Zone != lastSentPos.Zone || string.IsNullOrEmpty(lastSentPos.Zone);
            await _sender.SendPositionAsync(pos);
            LastSentPos = pos;
            if (zoneChanged)
            {
                ZoneSent?.Invoke();
            }
        }
    }

    /// <summary>A position is sent only when it changed significantly (1m threshold) or its zone or shard changed.</summary>
    internal static bool HasChangedSignificantly(PlayerPosition pos, PlayerPosition lastSentPos) =>
        Math.Abs(pos.X - lastSentPos.X) > 1 ||
        Math.Abs(pos.Y - lastSentPos.Y) > 1 ||
        Math.Abs(pos.Z - lastSentPos.Z) > 1 ||
        pos.Zone != lastSentPos.Zone ||
        pos.ParentZone != lastSentPos.ParentZone ||
        Math.Abs(pos.ParentX - lastSentPos.ParentX) > 1 ||
        Math.Abs(pos.ParentY - lastSentPos.ParentY) > 1 ||
        Math.Abs(pos.ParentZ - lastSentPos.ParentZ) > 1 ||
        pos.Shard != lastSentPos.Shard;
}
