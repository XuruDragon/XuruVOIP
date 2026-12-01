using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using XuruVoipClient.ViewModels;
using XuruVoipClient.Models;
using System.Windows;
using System.Windows.Threading;

namespace XuruVoipClient.Services;

/// <summary>Outcome of a companion action.</summary>
internal enum CompanionActionResult
{
    Ok,
    UnknownAction,
    InvalidParameter
}

public class CompanionAppService : IDisposable
{
    private static readonly TimeSpan StatusSnapshotTimeout = TimeSpan.FromSeconds(2);

    private readonly MainViewModel _viewModel;
    private CompanionHttpServer? _server;

    /// <summary>Port the server is bound to; 0 when it is not running.</summary>
    public int ActivePort { get; private set; }

    /// <summary>Whether the running server listens on all interfaces.</summary>
    public bool ActiveAllowLan { get; private set; }

    public bool IsRunning => _server != null;

    public CompanionAppService(MainViewModel viewModel)
    {
        _viewModel = viewModel;
    }

    /// <summary>
    /// Returns true when the server must be (re)started to match the configuration:
    /// it is not running (for example after a failed bind), or the port or LAN access changed.
    /// </summary>
    public bool NeedsRestart(AppConfig config)
    {
        return _server == null
               || ActivePort != CompanionSecurity.NormalizePort(config.CompanionAppPort)
               || ActiveAllowLan != config.CompanionAllowLan;
    }

    /// <summary>Starts the server. Returns false when the bind fails; calling Start again retries.</summary>
    public bool Start()
    {
        if (_server != null) return true;

        var cfg = _viewModel.Config.Config;
        int port = CompanionSecurity.NormalizePort(cfg.CompanionAppPort);
        bool allowLan = cfg.CompanionAllowLan;

        var server = new CompanionHttpServer(HandleRequestAsync, () => _viewModel.Config.Config.CompanionToken);
        try
        {
            server.Start(allowLan ? IPAddress.Any : IPAddress.Loopback, port);
        }
        catch (Exception ex)
        {
            server.Dispose();
            LogService.Error($"Failed to start Companion HTTP API Server on port {port}", ex);
            return false;
        }

        _server = server;
        ActivePort = port;
        ActiveAllowLan = allowLan;

        if (allowLan)
        {
            string localIp = GetLocalIPAddress();
            LogService.Info($"Companion HTTP API Server started on http://127.0.0.1:{port}/ and http://{localIp}:{port}/ (local network access enabled)");
        }
        else
        {
            LogService.Info($"Companion HTTP API Server started on http://127.0.0.1:{port}/ (local machine only)");
        }
        return true;
    }

    public void Stop()
    {
        var server = _server;
        if (server == null) return;
        _server = null;
        ActivePort = 0;
        server.Stop();
        LogService.Info("Companion HTTP API Server stopped.");
    }

    private async Task<CompanionResponse> HandleRequestAsync(CompanionRequest request)
    {
        switch (request.Path)
        {
            case "/":
                return CompanionResponse.Html(DashboardHtml);

            case "/api/status":
                try
                {
                    string json = await GetStatusJsonAsync();
                    return CompanionResponse.Json(200, json);
                }
                catch (TimeoutException)
                {
                    return CompanionResponse.Error(503, "Client busy");
                }

            case "/api/action":
                JsonDocument doc;
                try
                {
                    doc = JsonDocument.Parse(request.Body);
                }
                catch (JsonException)
                {
                    return CompanionResponse.Error(400, "Invalid JSON");
                }
                using (doc)
                {
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        return CompanionResponse.Error(400, "Invalid JSON");
                    }
                    string action = GetString(root, "action") ?? "";
                    var result = await ExecuteActionAsync(action, root);
                    switch (result)
                    {
                        case CompanionActionResult.Ok:
                            return CompanionResponse.Json(200, "{\"status\":\"ok\"}");
                        case CompanionActionResult.InvalidParameter:
                            return CompanionResponse.Error(400, "Invalid parameter");
                        default:
                            LogService.Info($"Companion App: unknown action '{action}'");
                            return CompanionResponse.Error(400, "Unknown action");
                    }
                }

            default:
                return CompanionResponse.Error(404, "Not found");
        }
    }

    private bool TryGetUiDispatcher(out Dispatcher dispatcher)
    {
        var app = Application.Current;
        if (app != null && !_viewModel.DisableDispatcherRouting && !app.Dispatcher.CheckAccess())
        {
            dispatcher = app.Dispatcher;
            return true;
        }
        dispatcher = null!;
        return false;
    }

    /// <summary>
    /// Serializes a status snapshot on the UI thread, so view-model state is never read from the thread pool.
    /// Throws TimeoutException when the UI thread does not respond in time.
    /// </summary>
    private async Task<string> GetStatusJsonAsync()
    {
        if (TryGetUiDispatcher(out var dispatcher))
        {
            var op = dispatcher.InvokeAsync(BuildStatusJson);
            return await op.Task.WaitAsync(StatusSnapshotTimeout);
        }
        return BuildStatusJson();
    }

    private string BuildStatusJson()
    {
        var cfg = _viewModel.Config.Config;
        bool mapEnabled = cfg.EnableCompanionMap;

        Dictionary<string, object>? remotePositions = null;
        object? localPos = null;
        object? heading = null;

        if (mapEnabled)
        {
            remotePositions = new Dictionary<string, object>();
            var local = _viewModel.LastSentPos;
            foreach (var kvp in _viewModel.RemotePositions)
            {
                // Offsets follow the server proximity rule; players without a shared frame are left out
                if (local == null || local.IsEmpty ||
                    !ProximityFrame.TryGetOffset(kvp.Value, local, out double dx, out double dy, out double dz))
                {
                    continue;
                }
                remotePositions[kvp.Key] = new
                {
                    x = kvp.Value.X,
                    y = kvp.Value.Y,
                    z = kvp.Value.Z,
                    dx,
                    dy,
                    dz,
                    zone = kvp.Value.Zone,
                    containerId = kvp.Value.ContainerID,
                    containerName = kvp.Value.ContainerName
                };
            }
            heading = new { x = _viewModel.Playback.ListenerHeadingX, y = _viewModel.Playback.ListenerHeadingY };
        }

        var lp = _viewModel.LastSentPos;
        if (lp != null && !lp.IsEmpty)
        {
            localPos = new
            {
                x = lp.X,
                y = lp.Y,
                z = lp.Z,
                zone = lp.Zone,
                containerId = lp.ContainerID,
                containerName = lp.ContainerName
            };
        }

        var status = new
        {
            username = cfg.Username,
            activeChannel = _viewModel.ActiveChannelName,
            availableChannels = _viewModel.AvailableChannels.ToArray(),
            micProximityMuted = _viewModel.MicProximityMuted,
            micRadioMuted = _viewModel.MicRadioMuted,
            micProfileMuted = _viewModel.MicProfileMuted,
            audioProximityMuted = _viewModel.AudioProximityMuted,
            audioRadioMuted = _viewModel.AudioRadioMuted,
            audioProfileMuted = _viewModel.AudioProfileMuted,
            isHelmetOn = _viewModel.IsHelmetOn,
            activeSpeakers = _viewModel.Playback.GetActiveSpeakers(400),
            voiceChangerType = cfg.VoiceChangerType,
            voiceChangerEnabled = cfg.EnableVoiceChanger,
            posConnected = _viewModel.PosConnected,
            audioConnected = _viewModel.AudioConnected,
            gforce = _viewModel.GForce,
            exertion = _viewModel.Exertion,
            enableExertionDistortion = cfg.EnableExertionDistortion,
            isRadioRepeater = cfg.IsRadioRepeater,
            enableRadioRepeaters = cfg.EnableRadioRepeaters,
            enableShipPa = cfg.EnableShipPa,
            isPttPaDown = _viewModel.IsPttPaDown,
            enableCompanionMap = mapEnabled,
            localPos = localPos,
            heading = heading,
            remotePositions = remotePositions,
            enableIntercomDegradation = cfg.EnableIntercomDegradation,
            intercomShieldHitsEnabled = cfg.IntercomShieldHitsEnabled,
            intercomCriticalPowerEnabled = cfg.IntercomCriticalPowerEnabled,
            intercomQuantumTravelEnabled = cfg.IntercomQuantumTravelEnabled,
            intercomState = _viewModel.IntercomState.ToString(),
            voiceCommandsEnabled = cfg.EnableVoiceCommands,
            isListening = _viewModel.IsVoiceListening,
            lastRecognizedCommand = _viewModel.VoiceCommandStatusText,
            hailState = _viewModel.CurrentHailState.ToString(),
            hailPeerName = _viewModel.HailPeerName,
            enableHrtf = cfg.EnableHrtf,
            enableVisorSpectrogram = cfg.EnableVisorSpectrogram,
            enableTranslationSubtitles = cfg.EnableTranslationSubtitles,
            hudTheme = cfg.HudTheme,
            overlayPosition = cfg.OverlayPosition,
            hudShowRadar = cfg.HudShowRadar,
            hudShowActiveSpeakers = cfg.HudShowActiveSpeakers,
            hudShowChannel = cfg.HudShowChannel,
            pttChimeType = cfg.PttChimeType,
            proximityVolume = cfg.ProximityVolume,
            radioVolume = cfg.RadioVolume,
            profileVolume = cfg.ProfileVolume,
            whisperModeActive = _viewModel.WhisperModeActive,
            enableMicLoopback = cfg.EnableMicLoopback,
            isMicClipping = _viewModel.IsMicClipping,
            noiseGateThreshold = cfg.NoiseGateThreshold,
            enablePttLatch = cfg.EnablePttLatch,
            enableTts = cfg.EnableTts,
            hailRingtoneProfile = cfg.HailRingtoneProfile,
            enableWakeWord = cfg.EnableWakeWord,
            latency = _viewModel.Latency,
            jitter = _viewModel.Jitter,
            packetLoss = _viewModel.PacketLoss,
            customChimeWaveform = cfg.CustomChimeWaveform,
            customChimeStartFreq = cfg.CustomChimeStartFreq,
            customChimeEndFreq = cfg.CustomChimeEndFreq,
            customChimeAttackMs = cfg.CustomChimeAttackMs,
            customChimeDecayMs = cfg.CustomChimeDecayMs,
            voiceMacros = cfg.VoiceMacros,
            isDiagnosticsRunning = _viewModel.IsDiagnosticsRunning
        };

        // Serialized here so the snapshot is complete before leaving the UI thread
        return JsonSerializer.Serialize(status);
    }

    /// <summary>Runs an async view-model operation on the UI thread when a dispatcher is available.</summary>
    private Task<T> RunOnUiAsync<T>(Func<Task<T>> operation)
    {
        if (TryGetUiDispatcher(out var dispatcher))
        {
            return dispatcher.InvokeAsync(operation).Task.Unwrap();
        }
        return operation();
    }

    private enum NumberParam
    {
        Missing,
        Invalid,
        Valid
    }

    private static string? GetString(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static NumberParam ReadNumber(JsonElement root, string name, out double value)
    {
        value = 0;
        if (!root.TryGetProperty(name, out var prop))
        {
            return NumberParam.Missing;
        }
        if (prop.ValueKind != JsonValueKind.Number || !prop.TryGetDouble(out value) || !double.IsFinite(value))
        {
            value = 0;
            return NumberParam.Invalid;
        }
        return NumberParam.Valid;
    }

    /// <summary>Executes a companion action on the UI thread.</summary>
    internal Task<CompanionActionResult> ExecuteActionAsync(string action, JsonElement root)
    {
        return RunOnUiAsync(() => ExecuteActionCoreAsync(action, root));
    }

    private async Task<CompanionActionResult> ExecuteActionCoreAsync(string action, JsonElement root)
    {
        var cfg = _viewModel.Config.Config;
        switch (action)
        {
            case "cycle_radio":
                await _viewModel.CycleRadioChannelAsync();
                break;
            case "set_volume":
                {
                    string? channel = GetString(root, "channel");
                    var volState = ReadNumber(root, "volume", out double rawVol);
                    if (volState == NumberParam.Invalid || !CompanionSecurity.TryClampVolume(rawVol, out double vol))
                    {
                        return CompanionActionResult.InvalidParameter;
                    }
                    if (channel != null && volState == NumberParam.Valid)
                    {
                        if (channel == "proximity")
                        {
                            cfg.ProximityVolume = vol;
                        }
                        else if (channel == "radio")
                        {
                            cfg.RadioVolume = vol;
                        }
                        else if (channel == "profile")
                        {
                            cfg.ProfileVolume = vol;
                        }
                        _viewModel.SaveConfig();
                        _viewModel.ApplySettings();
                    }
                }
                break;
            case "toggle_proximity_mute":
                _viewModel.MicProximityMuted = !_viewModel.MicProximityMuted;
                break;
            case "toggle_radio_mute":
                _viewModel.MicRadioMuted = !_viewModel.MicRadioMuted;
                break;
            case "toggle_profile_mute":
                _viewModel.MicProfileMuted = !_viewModel.MicProfileMuted;
                break;
            case "toggle_audio_proximity_mute":
                _viewModel.AudioProximityMuted = !_viewModel.AudioProximityMuted;
                break;
            case "toggle_audio_radio_mute":
                _viewModel.AudioRadioMuted = !_viewModel.AudioRadioMuted;
                break;
            case "toggle_audio_profile_mute":
                _viewModel.AudioProfileMuted = !_viewModel.AudioProfileMuted;
                break;
            case "toggle_helmet":
                _viewModel.ToggleHelmet();
                break;
            case "set_channel":
                {
                    string? ch = GetString(root, "channel");
                    if (ch != null)
                    {
                        await _viewModel.ChangeRadioChannelAsync(ch);
                    }
                }
                break;
            case "set_voice_changer":
                if (root.TryGetProperty("type", out _))
                {
                    string type = GetString(root, "type") ?? "None";
                    cfg.EnableVoiceChanger = (type != "None");
                    cfg.VoiceChangerType = type;
                    _viewModel.SaveConfig();
                }
                break;
            case "set_exertion":
                {
                    var gfState = ReadNumber(root, "gforce", out double gf);
                    var exState = ReadNumber(root, "exertion", out double ex);
                    if (gfState == NumberParam.Invalid || exState == NumberParam.Invalid)
                    {
                        return CompanionActionResult.InvalidParameter;
                    }
                    if (gfState == NumberParam.Valid && CompanionSecurity.TryClampExertion(gf, out double gfClamped))
                    {
                        _viewModel.GForce = gfClamped;
                    }
                    if (exState == NumberParam.Valid && CompanionSecurity.TryClampExertion(ex, out double exClamped))
                    {
                        _viewModel.Exertion = exClamped;
                    }
                }
                break;
            case "toggle_exertion_distortion":
                cfg.EnableExertionDistortion = !cfg.EnableExertionDistortion;
                _viewModel.SaveConfig();
                break;
            case "toggle_repeater":
                cfg.IsRadioRepeater = !cfg.IsRadioRepeater;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "start_pa":
                _viewModel.SetMockPttPaState(true);
                break;
            case "stop_pa":
                _viewModel.SetMockPttPaState(false);
                break;
            case "simulate_intercom_state":
                if (root.TryGetProperty("state", out _))
                {
                    string stStr = GetString(root, "state")?.ToLowerInvariant() ?? "normal";
                    var stateVal = stStr switch
                    {
                        "shield_hit" => IntercomDegradationState.ShieldHit,
                        "critical_power" => IntercomDegradationState.CriticalPower,
                        "quantum" => IntercomDegradationState.QuantumTravel,
                        _ => IntercomDegradationState.Normal
                    };
                    _viewModel.IntercomState = stateVal;
                }
                break;
            case "simulate_voice_command":
                {
                    string? cmd = GetString(root, "command");
                    if (cmd != null)
                    {
                        _viewModel.ProcessVoiceCommand(cmd);
                    }
                }
                break;
            case "hail_initiate":
                _viewModel.InitiateHailCall();
                break;
            case "hail_accept":
                _viewModel.AcceptHailCall();
                break;
            case "hail_decline":
                _viewModel.DeclineHailCall();
                break;
            case "toggle_translation":
                cfg.EnableTranslationSubtitles = !cfg.EnableTranslationSubtitles;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "toggle_hrtf":
                cfg.EnableHrtf = !cfg.EnableHrtf;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "toggle_spectrogram":
                cfg.EnableVisorSpectrogram = !cfg.EnableVisorSpectrogram;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "set_hud_theme":
                if (root.TryGetProperty("theme", out _))
                {
                    cfg.HudTheme = GetString(root, "theme") ?? "Aegis";
                    _viewModel.SaveConfig();
                    _viewModel.ApplySettings();
                }
                break;
            case "toggle_voice_commands":
                cfg.EnableVoiceCommands = !cfg.EnableVoiceCommands;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "cycle_hud_theme":
                {
                    var themes = new[] { "Aegis", "Anvil", "Drake", "RSI", "Origin" };
                    string currentTheme = cfg.HudTheme ?? "RSI";
                    int idx = Array.IndexOf(themes, currentTheme);
                    if (idx == -1) idx = 3; // default RSI
                    idx = (idx + 1) % themes.Length;
                    cfg.HudTheme = themes[idx];
                    _viewModel.SaveConfig();
                    _viewModel.ApplySettings();
                }
                break;
            case "set_hud_position":
                if (root.TryGetProperty("position", out _))
                {
                    cfg.OverlayPosition = GetString(root, "position") ?? "TopLeft";
                    _viewModel.SaveConfig();
                    _viewModel.ApplySettings();
                }
                break;
            case "toggle_hud_radar":
                cfg.HudShowRadar = !cfg.HudShowRadar;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "toggle_hud_speakers":
                cfg.HudShowActiveSpeakers = !cfg.HudShowActiveSpeakers;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "toggle_hud_channel":
                cfg.HudShowChannel = !cfg.HudShowChannel;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "set_chime_type":
                if (root.TryGetProperty("type", out _))
                {
                    cfg.PttChimeType = GetString(root, "type") ?? "Military";
                    _viewModel.SaveConfig();
                    _viewModel.ApplySettings();
                }
                break;
            case "toggle_whisper":
                _viewModel.WhisperModeActive = !_viewModel.WhisperModeActive;
                break;
            case "toggle_loopback":
                cfg.EnableMicLoopback = !cfg.EnableMicLoopback;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "toggle_noise_gate":
                cfg.EnableNoiseGate = !cfg.EnableNoiseGate;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "set_noise_gate_threshold":
                {
                    var thState = ReadNumber(root, "threshold", out double rawTh);
                    if (thState == NumberParam.Invalid || !CompanionSecurity.TryClampNoiseGateThreshold(rawTh, out double th))
                    {
                        return CompanionActionResult.InvalidParameter;
                    }
                    if (thState == NumberParam.Valid)
                    {
                        cfg.NoiseGateThreshold = th;
                        _viewModel.SaveConfig();
                        _viewModel.ApplySettings();
                    }
                }
                break;
            case "toggle_ptt_latch":
                cfg.EnablePttLatch = !cfg.EnablePttLatch;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "toggle_tts":
                cfg.EnableTts = !cfg.EnableTts;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "set_hail_ringtone_profile":
                if (root.TryGetProperty("profile", out _))
                {
                    cfg.HailRingtoneProfile = GetString(root, "profile") ?? "Aegis";
                    _viewModel.SaveConfig();
                    _viewModel.ApplySettings();
                }
                break;
            case "toggle_wake_word":
                cfg.EnableWakeWord = !cfg.EnableWakeWord;
                _viewModel.SaveConfig();
                _viewModel.ApplySettings();
                break;
            case "capture_screenshot":
                _viewModel.CaptureGameScreenshot();
                break;
            case "run_diagnostics":
                await _viewModel.RunNetworkDiagnosticsAsync();
                break;
            default:
                return CompanionActionResult.UnknownAction;
        }
        return CompanionActionResult.Ok;
    }

    public static string GetLocalIPAddress()
    {
        try
        {
            using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
            {
                socket.Connect("8.8.8.8", 65530);
                var endPoint = socket.LocalEndPoint as IPEndPoint;
                return endPoint?.Address.ToString() ?? "127.0.0.1";
            }
        }
        catch
        {
            try
            {
                var host = Dns.GetHostEntry(Dns.GetHostName());
                foreach (var ip in host.AddressList)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork)
                    {
                        return ip.ToString();
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }
    }

    public void Dispose()
    {
        Stop();
    }

    /// <summary>Manifest name of the embedded dashboard page (LogicalName in XuruVoipClient.csproj).</summary>
    internal const string DashboardResourceName = "companion/dashboard.html";

    private static readonly Lazy<string> DashboardHtmlLazy = new(LoadDashboardHtml);

    /// <summary>The companion dashboard page served on "/", read once from Resources\Companion\dashboard.html.</summary>
    internal static string DashboardHtml => DashboardHtmlLazy.Value;

    private static string LoadDashboardHtml()
    {
        using var stream = typeof(CompanionAppService).Assembly.GetManifestResourceStream(DashboardResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{DashboardResourceName}' not found.");
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
        return reader.ReadToEnd();
    }
}
