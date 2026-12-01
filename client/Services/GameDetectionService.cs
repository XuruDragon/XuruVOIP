using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using XuruVoipClient.Models;

namespace XuruVoipClient.Services;

public enum IntercomDegradationState
{
    Normal,
    ShieldHit,
    CriticalPower,
    QuantumTravel
}

public class GameDetectionService : IDisposable
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private Process? _gameProcess;
    private FileStream? _logStream;
    private StreamReader? _logReader;
    private long _lastLogSize = 0;
    private readonly LogLineAssembler _lineAssembler = new();
    private readonly char[] _readBuffer = new char[8192];
    private Task? _watcherTask;
    private CancellationTokenSource? _cts;

    /// <summary>Process id of the detected game, or 0. Read without locking by the keyboard hook.</summary>
    private volatile int _gamePid;

    private readonly object _lock = new();

    private IntercomDegradationState _lastIntercomState = IntercomDegradationState.Normal;
    private bool _isPowerOffline = false;
    private bool _isQuantumActive = false;
    private DateTime _shieldHitEndTime = DateTime.MinValue;

    public RECT? GetGameClientRectInScreenCoords()
    {
        lock (_lock)
        {
            if (_gameProcess == null || _gameProcess.HasExited)
            {
                AssignGameProcess(GetGameProcess());
            }
            if (_gameProcess == null) return null;

            IntPtr hWnd = _gameProcess.MainWindowHandle;
            if (hWnd == IntPtr.Zero) return null;

            if (GetClientRect(hWnd, out RECT rect))
            {
                var pt = new POINT { X = 0, Y = 0 };
                if (ClientToScreen(hWnd, ref pt))
                {
                    return new RECT
                    {
                        Left = pt.X,
                        Top = pt.Y,
                        Right = pt.X + rect.Right,
                        Bottom = pt.Y + rect.Bottom
                    };
                }
            }
            return null;
        }
    }

    public event Action<bool>? HelmetStateChanged; // (helmetOn)
    public event Action<PlayerPosition>? PositionReceived;
    public event Action<bool>? GameFocusChanged; // (isFocused)
    public event Action<bool>? GameRunningChanged; // (isRunning)
    public event Action<double>? GForceReceived;
    public event Action<double>? ExertionReceived;
    public event Action<IntercomDegradationState>? IntercomStateChanged;
    public event Action<string, string>? ChatReceived;

    /// <summary>
    /// Raised (on the watcher thread) when the Game.log session state changes: join, shard update, leave,
    /// state recovered from existing log content when the log is opened, or session forgotten on game exit.
    /// </summary>
    public event Action<GameLogSessionSnapshot>? GameLogSessionChanged;

    /// <summary>Maximum amount of existing Game.log content scanned when the log is opened.</summary>
    internal const long SessionBacklogBytes = 16L * 1024 * 1024;

    private readonly GameLogSessionTracker _session = new();
    private readonly object _sessionLock = new();

    /// <summary>Current Game.log session state (kind None). Safe to call from any thread.</summary>
    public GameLogSessionSnapshot GameLogSession
    {
        get
        {
            lock (_sessionLock)
            {
                return _session.Snapshot(GameLogSessionEvent.None);
            }
        }
    }

    private static readonly Regex HelmetRegex = new(
        @"<AttachmentReceived>\s+Player\[(?<player>[^\]]+)\]\s+Attachment\[(?<att>[^\]]+)\]\s+Status\[(?<status>[^\]]+)\]\s+Port\[(?<port>[^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PosRegex = new(
        @"Zone:\s+(.+?)\s+Pos:\s+([-\d.]+)([a-zA-Z]*)\s+([-\d.]+)([a-zA-Z]*)\s+([-\d.]+)([a-zA-Z]*)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex GForceRegex = new(
        @"g-force:?\s*(?<gval>[\d.]+)\s*g",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex StaminaRegex = new(
        @"stamina:?\s*(?<val>[\d.]+)\s*%?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ShieldHitRegex = new(
        @"\[Vehicle\]\s+Shield\s+hit|Shield\s+collapse|Vehicle\s+damage",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PowerOfflineRegex = new(
        @"Main\s+power\s+offline|Reactor\s+overload|Power\s+distribution\s+offline|System\s+power\s+offline|Critical\s+system\s+failure",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PowerOnlineRegex = new(
        @"Main\s+power\s+online|Power\s+distribution\s+online|System\s+power\s+online|Engine\s+online|Reactor\s+stable",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex QuantumStartRegex = new(
        @"QuantumTravel\s+start|Quantum\s+travel\s+started|Entering\s+Quantum|QuantumDrive\s+active",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex QuantumEndRegex = new(
        @"QuantumTravel\s+end|Quantum\s+travel\s+ended|Exiting\s+Quantum",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ChatRegex = new(
        @"(?:\[Chat\]|Chat:)\s*(?:\[[^\]]+\]\s*)?(?<sender>[^:]+):\s*(?<message>.+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public bool IsGameRunning => _gameProcess != null && !_gameProcess.HasExited;
    public bool IsGameFocused { get; private set; }
    public string? CustomGameLogPath { get; set; }

    /// <summary>
    /// Starts the watcher on the thread pool. The loop performs process enumeration and file I/O, which must
    /// never run on the UI thread: that thread also services the low-level keyboard hook, and Windows silently
    /// removes a hook whose callback is delayed. Events are therefore raised on a background thread.
    /// </summary>
    public void Start()
    {
        if (_watcherTask != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _watcherTask = Task.Run(() => WatchLoopAsync(token));
    }

    /// <summary>
    /// Cheap check (two user32 calls, no process enumeration) telling whether the game window is in the foreground.
    /// Safe to call from the keyboard hook callback.
    /// </summary>
    public bool IsGameWindowForeground()
    {
        int pid = _gamePid;
        if (pid == 0) return false;
        IntPtr fgWindow = GetForegroundWindow();
        if (fgWindow == IntPtr.Zero) return false;
        GetWindowThreadProcessId(fgWindow, out uint fgPid);
        return fgPid == (uint)pid;
    }

    /// <summary>Replaces the tracked game process. Must hold <see cref="_lock"/>.</summary>
    private void AssignGameProcess(Process? process)
    {
        _gameProcess = process;
        try
        {
            _gamePid = process != null && !process.HasExited ? process.Id : 0;
        }
        catch
        {
            _gamePid = 0;
        }
    }

    public bool CheckIfGameFocused()
    {
        lock (_lock)
        {
            if (_gameProcess == null || _gameProcess.HasExited)
            {
                AssignGameProcess(GetGameProcess());
                if (_gameProcess == null)
                {
                    if (IsGameFocused)
                    {
                        IsGameFocused = false;
                        GameFocusChanged?.Invoke(false);
                    }
                    return false;
                }
            }

            IntPtr fgWindow = GetForegroundWindow();
            if (fgWindow == IntPtr.Zero)
            {
                if (IsGameFocused)
                {
                    IsGameFocused = false;
                    GameFocusChanged?.Invoke(false);
                }
                return false;
            }

            GetWindowThreadProcessId(fgWindow, out uint pid);
            bool focused = (pid == _gameProcess.Id);
            if (focused != IsGameFocused)
            {
                IsGameFocused = focused;
                GameFocusChanged?.Invoke(focused);
            }
            return IsGameFocused;
        }
    }

    private Process? GetGameProcess()
    {
        var processes = Process.GetProcessesByName("StarCitizen");
        for (int i = 1; i < processes.Length; i++)
        {
            processes[i].Dispose();
        }
        if (processes.Length > 0)
        {
            return processes[0];
        }
        return null;
    }

    private async Task WatchLoopAsync(CancellationToken ct)
    {
        string? lastLogPath = null;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                bool runningBefore = IsGameRunning;
                bool currentlyRunning = false;

                lock (_lock)
                {
                    if (_gameProcess == null || _gameProcess.HasExited)
                    {
                        AssignGameProcess(GetGameProcess());
                    }
                    currentlyRunning = _gameProcess != null && !_gameProcess.HasExited;
                }

                if (runningBefore != currentlyRunning)
                {
                    GameRunningChanged?.Invoke(currentlyRunning);
                    if (!currentlyRunning)
                    {
                        CloseLogFile();
                        ResetSession();
                        lastLogPath = null;
                        _isPowerOffline = false;
                        _isQuantumActive = false;
                        _shieldHitEndTime = DateTime.MinValue;
                        UpdateIntercomState();
                    }
                }

                if (currentlyRunning)
                {
                    // Check focus status
                    CheckIfGameFocused();

                    // Watch Game.log
                    string? logPath = GetGameLogPath();
                    if (logPath != null && logPath != lastLogPath)
                    {
                        OpenLogFile(logPath);
                        lastLogPath = logPath;
                    }

                    if (_logReader != null)
                    {
                        ReadLogChanges();
                    }
                    UpdateIntercomState();
                }

                await Task.Delay(1000, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                LogService.Error("Game watcher loop error", ex);
                try
                {
                    await Task.Delay(2000, ct);
                }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private string? GetGameLogPath()
    {
        if (!string.IsNullOrWhiteSpace(CustomGameLogPath) && File.Exists(CustomGameLogPath))
        {
            return CustomGameLogPath;
        }

        lock (_lock)
        {
            if (_gameProcess == null || _gameProcess.HasExited) return null;
            try
            {
                var exePath = _gameProcess.MainModule?.FileName;
                if (exePath == null) return null;
                // StarCitizen.exe is in .../<VERSION>/Bin64/StarCitizen.exe
                var bin64Dir = Path.GetDirectoryName(exePath);
                if (bin64Dir == null) return null;
                var versionDir = Path.GetDirectoryName(bin64Dir);
                if (versionDir == null) return null;
                var logPath = Path.Combine(versionDir, "Game.log");
                if (File.Exists(logPath))
                {
                    return logPath;
                }
            }
            catch { }
            return null;
        }
    }

    private void OpenLogFile(string path)
    {
        CloseLogFile();
        try
        {
            // Delete sharing lets the game rotate or recreate Game.log while it is open here.
            _logStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            _logReader = new StreamReader(_logStream, System.Text.Encoding.UTF8);

            // Live events are only read from the end, but the session state (shard, left the world) is recovered
            // from the existing content so a client started after joining still knows its shard.
            RecoverSession(_logStream);

            _logStream.Seek(0, SeekOrigin.End); // Start from the end of the log to capture only live entries
            _logReader.DiscardBufferedData();
            _lineAssembler.Reset();
            _lastLogSize = _logStream.Length;
        }
        catch (Exception ex)
        {
            LogService.Info($"Could not open Game.log '{path}': {ex.Message}");
            CloseLogFile();
        }
    }

    /// <summary>
    /// Rebuilds the session state from the last <see cref="SessionBacklogBytes"/> of the log without raising
    /// helmet or other live events, then reports it with <see cref="GameLogSessionEvent.Recovered"/>.
    /// </summary>
    private void RecoverSession(Stream stream)
    {
        GameLogSessionSnapshot snapshot;
        try
        {
            var lines = ReadBacklogLines(stream, SessionBacklogBytes);
            lock (_sessionLock)
            {
                _session.Recover(lines);
                snapshot = _session.Snapshot(GameLogSessionEvent.Recovered);
            }
        }
        catch (Exception ex)
        {
            LogService.Info($"Game.log session scan failed: {ex.Message}");
            lock (_sessionLock)
            {
                _session.Reset();
                snapshot = _session.Snapshot(GameLogSessionEvent.Recovered);
            }
        }
        LogService.Info($"Game.log session recovered: shard='{snapshot.Shard}', inWorld={snapshot.InWorld}, ended={snapshot.SessionEnded}");
        GameLogSessionChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// Reads the complete lines of the last <paramref name="maxBytes"/> of <paramref name="stream"/>. When the scan
    /// starts in the middle of the file, the first (partial) line is dropped. The stream position is left at the
    /// end of what was read. Lines are produced lazily so the backlog is never held in memory at once.
    /// </summary>
    internal static IEnumerable<string> ReadBacklogLines(Stream stream, long maxBytes)
    {
        long length = stream.Length;
        long start = Math.Max(0, length - maxBytes);
        stream.Seek(start, SeekOrigin.Begin);

        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 65536, leaveOpen: true);
        bool skipFirst = start > 0;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (skipFirst)
            {
                skipFirst = false;
                continue;
            }
            yield return line;
        }
    }

    /// <summary>Forgets the session when the game exits; reports LeftWorld when the player was in the world.</summary>
    private void ResetSession()
    {
        GameLogSessionSnapshot? snapshot = null;
        lock (_sessionLock)
        {
            bool wasInWorld = _session.InWorld;
            bool hadState = wasInWorld || _session.Shard.Length > 0 || _session.SessionEnded;
            _session.Reset();
            if (hadState)
            {
                snapshot = _session.Snapshot(wasInWorld ? GameLogSessionEvent.LeftWorld : GameLogSessionEvent.ShardChanged);
            }
        }
        if (snapshot != null)
        {
            GameLogSessionChanged?.Invoke(snapshot);
        }
    }

    private void CloseLogFile()
    {
        _logReader?.Dispose();
        _logReader = null;
        _logStream?.Dispose();
        _logStream = null;
        _lineAssembler.Reset();
    }

    private void ReadLogChanges()
    {
        if (_logStream == null || _logReader == null) return;
        try
        {
            long currentSize = _logStream.Length;
            if (currentSize < _lastLogSize)
            {
                // File was recreated or truncated: restart from the beginning and drop any partial line.
                _logStream.Seek(0, SeekOrigin.Begin);
                _logReader.DiscardBufferedData();
                _lineAssembler.Reset();
                _lastLogSize = 0;
            }

            int read;
            while ((read = _logReader.Read(_readBuffer, 0, _readBuffer.Length)) > 0)
            {
                // A line still being written by the game stays buffered until its '\n' arrives.
                foreach (var line in _lineAssembler.Append(_readBuffer.AsSpan(0, read)))
                {
                    ProcessLogLine(line);
                }
            }

            _lastLogSize = _logStream.Position;
        }
        catch (Exception ex)
        {
            LogService.Info($"Game.log read failed: {ex.Message}");
        }
    }

    private void ProcessLogLine(string line)
    {
        // 0. Session state (shard, join, leave)
        GameLogSessionSnapshot? session = null;
        lock (_sessionLock)
        {
            var kind = _session.ProcessLine(line);
            if (kind != GameLogSessionEvent.None)
            {
                session = _session.Snapshot(kind);
            }
        }
        if (session != null)
        {
            LogService.Info($"Game.log session event {session.Kind}: shard='{session.Shard}'");
            GameLogSessionChanged?.Invoke(session);
            return;
        }

        // 1. Check for position log line (GRTPR)
        // Star Citizen 4.9 and earlier only: 4.10 no longer writes player coordinates to Game.log.
        // Parsed with the OCR parser so zone names are normalized the same way for both sources.
        if (PosRegex.IsMatch(line))
        {
            var positions = OcrService.ParseOverlayLines(line);
            if (positions.Count > 0)
            {
                PositionReceived?.Invoke(positions[0]);
                return;
            }
        }

        // 2. Check for helmet attachment log line
        var match = HelmetRegex.Match(line);
        if (match.Success)
        {
            string att = match.Groups["att"].Value.ToLower();
            if (att.Contains("helmet"))
            {
                string port = match.Groups["port"].Value;
                if (!att.StartsWith("fp_visor") && !port.ToLower().Contains("visor"))
                {
                    bool helmetOn = (port == "Armor_Helmet");
                    HelmetStateChanged?.Invoke(helmetOn);
                    return;
                }
            }
        }

        // 3. Check for G-Force warning/blackout/redout/level
        if (line.Contains("g-force", StringComparison.OrdinalIgnoreCase) || line.Contains("gforce", StringComparison.OrdinalIgnoreCase))
        {
            var gMatch = GForceRegex.Match(line);
            if (gMatch.Success && double.TryParse(gMatch.Groups["gval"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double gVal))
            {
                double intensity = Math.Clamp((gVal - 3.0) / 6.0, 0.0, 1.0);
                GForceReceived?.Invoke(intensity);
            }
            else if (line.Contains("blackout", StringComparison.OrdinalIgnoreCase) || line.Contains("redout", StringComparison.OrdinalIgnoreCase) || line.Contains("severe", StringComparison.OrdinalIgnoreCase) || line.Contains("critical", StringComparison.OrdinalIgnoreCase))
            {
                GForceReceived?.Invoke(1.0);
            }
            else if (line.Contains("warning", StringComparison.OrdinalIgnoreCase))
            {
                GForceReceived?.Invoke(0.5);
            }
            else if (line.Contains("normal", StringComparison.OrdinalIgnoreCase) || line.Contains("recovery", StringComparison.OrdinalIgnoreCase))
            {
                GForceReceived?.Invoke(0.0);
            }
        }

        // 4. Check for Stamina / Exertion / Panting
        if (line.Contains("stamina", StringComparison.OrdinalIgnoreCase) || line.Contains("exertion", StringComparison.OrdinalIgnoreCase) || line.Contains("exhausted", StringComparison.OrdinalIgnoreCase))
        {
            var sMatch = StaminaRegex.Match(line);
            if (sMatch.Success && double.TryParse(sMatch.Groups["val"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double val))
            {
                if (val > 1.0) val /= 100.0; // Assume percentage if > 1.0
                double exertion = Math.Clamp(1.0 - val, 0.0, 1.0);
                ExertionReceived?.Invoke(exertion);
            }
            else if (line.Contains("depleted", StringComparison.OrdinalIgnoreCase) || line.Contains("exhausted", StringComparison.OrdinalIgnoreCase))
            {
                ExertionReceived?.Invoke(1.0);
            }
            else if (line.Contains("low", StringComparison.OrdinalIgnoreCase) || line.Contains("warning", StringComparison.OrdinalIgnoreCase))
            {
                ExertionReceived?.Invoke(0.5);
            }
            else if (line.Contains("normal", StringComparison.OrdinalIgnoreCase) || line.Contains("recovered", StringComparison.OrdinalIgnoreCase))
            {
                ExertionReceived?.Invoke(0.0);
            }
        }

        // 5. Check for Intercom Degradation events
        if (ShieldHitRegex.IsMatch(line))
        {
            _shieldHitEndTime = DateTime.UtcNow.AddSeconds(2.5);
            UpdateIntercomState();
        }
        else if (PowerOfflineRegex.IsMatch(line))
        {
            _isPowerOffline = true;
            UpdateIntercomState();
        }
        else if (PowerOnlineRegex.IsMatch(line))
        {
            _isPowerOffline = false;
            UpdateIntercomState();
        }
        else if (QuantumStartRegex.IsMatch(line))
        {
            _isQuantumActive = true;
            UpdateIntercomState();
        }
        else if (QuantumEndRegex.IsMatch(line))
        {
            _isQuantumActive = false;
            UpdateIntercomState();
        }

        // 6. Check for Chat message
        var chatMatch = ChatRegex.Match(line);
        if (chatMatch.Success)
        {
            string sender = chatMatch.Groups["sender"].Value.Trim();
            string msg = chatMatch.Groups["message"].Value.Trim();
            ChatReceived?.Invoke(sender, msg);
        }
    }

    public IntercomDegradationState GetCurrentIntercomState()
    {
        if (DateTime.UtcNow < _shieldHitEndTime)
        {
            return IntercomDegradationState.ShieldHit;
        }
        if (_isPowerOffline)
        {
            return IntercomDegradationState.CriticalPower;
        }
        if (_isQuantumActive)
        {
            return IntercomDegradationState.QuantumTravel;
        }
        return IntercomDegradationState.Normal;
    }

    private void UpdateIntercomState()
    {
        var newState = GetCurrentIntercomState();
        if (newState != _lastIntercomState)
        {
            _lastIntercomState = newState;
            IntercomStateChanged?.Invoke(newState);
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try
        {
            // Let the background loop leave ReadLogChanges before the reader is disposed.
            _watcherTask?.Wait(TimeSpan.FromSeconds(2));
        }
        catch { }
        CloseLogFile();
        _gameProcess?.Dispose();
    }
}
