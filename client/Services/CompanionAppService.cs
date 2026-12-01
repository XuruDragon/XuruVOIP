using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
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
                return CompanionResponse.Html(HtmlDashboard);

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

    private const string HtmlDashboard = """
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <title>XuruVOIP Companion</title>
    <link href="https://fonts.googleapis.com/css2?family=Outfit:wght@400;600;800&display=swap" rel="stylesheet">
    <style>
        :root {
            --bg-color: #0b0c10;
            --card-bg: rgba(26, 26, 36, 0.45);
            --border-color: rgba(255, 255, 255, 0.08);
            --primary: #00f2fe;
            --primary-rgb: 0, 242, 254;
            --primary-glow: rgba(0, 242, 254, 0.4);
            --accent: #4facfe;
            --danger: #ff4e6a;
            --danger-glow: rgba(255, 78, 106, 0.4);
            --text-color: #c5c6c7;
            --text-title: #ffffff;
            --green: #3ddb85;
            --green-glow: rgba(61, 219, 133, 0.4);
            --bg-glow-1: rgba(0, 242, 254, 0.08);
            --bg-glow-2: rgba(79, 172, 254, 0.08);
        }
        body.oled-theme {
            --bg-color: #000000;
            --card-bg: #000000;
            --border-color: #222222;
            --bg-glow-1: transparent;
            --bg-glow-2: transparent;
            background-image: none !important;
        }
        body.oled-theme .container {
            box-shadow: none !important;
            border-color: #222222 !important;
        }
        * {
            box-sizing: border-box;
            margin: 0;
            padding: 0;
            font-family: 'Outfit', sans-serif;
            -webkit-tap-highlight-color: transparent;
        }
        body {
            background-color: var(--bg-color);
            background-image: 
                radial-gradient(at 10% 20%, var(--bg-glow-1) 0px, transparent 50%),
                radial-gradient(at 90% 80%, var(--bg-glow-2) 0px, transparent 50%);
            color: var(--text-color);
            min-height: 100vh;
            display: flex;
            flex-direction: column;
            align-items: center;
            justify-content: center;
            padding: 20px;
        }
        .container {
            width: 100%;
            max-width: 480px;
            background: var(--card-bg);
            backdrop-filter: blur(20px);
            -webkit-backdrop-filter: blur(20px);
            border: 1px solid var(--border-color);
            border-radius: 24px;
            padding: 24px;
            box-shadow: 0 20px 40px rgba(0, 0, 0, 0.5);
        }
        h1 {
            color: var(--text-title);
            font-weight: 800;
            font-size: 24px;
            text-align: center;
            margin-bottom: 20px;
            letter-spacing: 1px;
            text-transform: uppercase;
            background: linear-gradient(135deg, var(--primary), var(--accent));
            -webkit-background-clip: text;
            -webkit-text-fill-color: transparent;
        }
        
        /* Tabs navigation */
        .tabs {
            display: flex;
            background: rgba(255, 255, 255, 0.03);
            border-radius: 14px;
            padding: 4px;
            margin-bottom: 20px;
            border: 1px solid rgba(255, 255, 255, 0.05);
            gap: 4px;
        }
        .tab {
            flex: 1;
            text-align: center;
            padding: 10px;
            font-size: 14px;
            font-weight: 600;
            cursor: pointer;
            border-radius: 10px;
            color: var(--text-color);
            transition: all 0.2s ease;
            display: flex;
            align-items: center;
            justify-content: center;
            gap: 6px;
        }
        .tab.active {
            background: rgba(0, 242, 254, 0.12);
            color: var(--primary);
            box-shadow: 0 0 15px rgba(0, 242, 254, 0.1);
        }
        .tab-view {
            display: none;
        }
        .tab-view.active {
            display: block;
        }

        .status-header {
            display: flex;
            justify-content: space-between;
            align-items: center;
            padding: 12px 16px;
            background: rgba(255, 255, 255, 0.03);
            border-radius: 12px;
            margin-bottom: 24px;
            border: 1px solid rgba(255, 255, 255, 0.03);
        }
        .user-info {
            display: flex;
            flex-direction: column;
        }
        .user-name {
            color: var(--text-title);
            font-weight: 600;
            font-size: 16px;
        }
        .connection-dot {
            width: 10px;
            height: 10px;
            border-radius: 50%;
            background-color: var(--danger);
            box-shadow: 0 0 10px var(--danger-glow);
            transition: all 0.3s ease;
        }
        .connection-dot.connected {
            background-color: var(--green);
            box-shadow: 0 0 10px var(--green-glow);
        }
        .section-title {
            font-size: 12px;
            font-weight: 800;
            color: rgba(255, 255, 255, 0.4);
            text-transform: uppercase;
            letter-spacing: 1.5px;
            margin-bottom: 12px;
        }
        .grid-toggles {
            display: grid;
            grid-template-columns: repeat(2, 1fr);
            gap: 16px;
            margin-bottom: 24px;
        }
        .btn {
            background: rgba(255, 255, 255, 0.04);
            border: 1px solid var(--border-color);
            border-radius: 16px;
            padding: 16px;
            color: var(--text-color);
            font-size: 14px;
            font-weight: 600;
            cursor: pointer;
            display: flex;
            flex-direction: column;
            align-items: center;
            justify-content: center;
            gap: 8px;
            transition: all 0.25s cubic-bezier(0.4, 0, 0.2, 1);
        }
        .btn:hover {
            background: rgba(255, 255, 255, 0.08);
            transform: translateY(-2px);
        }
        .btn:active {
            transform: translateY(0);
        }
        .btn.active {
            background: rgba(0, 242, 254, 0.1);
            border-color: var(--primary);
            color: var(--primary);
            box-shadow: 0 0 15px rgba(0, 242, 254, 0.15);
        }
        .btn.muted {
            background: rgba(255, 78, 106, 0.1);
            border-color: var(--danger);
            color: var(--danger);
            box-shadow: 0 0 15px rgba(255, 78, 106, 0.15);
        }
        .icon {
            font-size: 20px;
        }
        .controls-list {
            display: flex;
            flex-direction: column;
            gap: 16px;
            margin-bottom: 24px;
        }
        .control-row {
            display: flex;
            flex-direction: column;
            gap: 8px;
        }
        select {
            width: 100%;
            background: rgba(255, 255, 255, 0.04);
            border: 1px solid var(--border-color);
            border-radius: 12px;
            padding: 12px;
            color: var(--text-title);
            font-size: 14px;
            font-weight: 600;
            outline: none;
            cursor: pointer;
            appearance: none;
            background-image: url("data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg' width='10' height='6' fill='none'><path stroke='white' stroke-width='1.5' d='M1 1l4 4 4-4'/></svg>");
            background-repeat: no-repeat;
            background-position: right 16px center;
        }
        select:focus {
            border-color: var(--primary);
            background-color: rgba(26, 26, 36, 0.95);
        }
        .speakers-card {
            background: rgba(255, 255, 255, 0.02);
            border: 1px solid var(--border-color);
            border-radius: 16px;
            padding: 16px;
            min-height: 80px;
        }
        .speaker-item {
            display: flex;
            align-items: center;
            gap: 8px;
            font-size: 14px;
            color: var(--text-title);
            padding: 6px 0;
            border-bottom: 1px solid rgba(255, 255, 255, 0.04);
        }
        .speaker-item:last-child {
            border-bottom: none;
        }
        .speaker-dot {
            width: 8px;
            height: 8px;
            border-radius: 50%;
            background-color: var(--green);
            box-shadow: 0 0 8px var(--green-glow);
            animation: pulse 1.5s infinite;
        }
        .no-speakers {
            font-size: 14px;
            color: rgba(255, 255, 255, 0.2);
            text-align: center;
            padding-top: 14px;
        }

        /* Tactical Map elements */
        .map-container {
            display: flex;
            flex-direction: column;
            align-items: center;
            gap: 16px;
        }
        .canvas-container {
            position: relative;
            width: 100%;
            aspect-ratio: 1;
            background: rgba(5, 7, 12, 0.8);
            border-radius: 20px;
            border: 1px solid rgba(0, 242, 254, 0.15);
            box-shadow: inset 0 0 25px rgba(0, 242, 254, 0.05), 0 10px 30px rgba(0, 0, 0, 0.4);
            overflow: hidden;
        }
        #radar-canvas, #network-canvas {
            width: 100%;
            height: 100%;
            display: block;
        }
        .map-controls {
            width: 100%;
            display: flex;
            flex-direction: column;
            gap: 16px;
            background: rgba(255, 255, 255, 0.02);
            border: 1px solid var(--border-color);
            border-radius: 16px;
            padding: 16px;
        }
        .map-toggle-group {
            display: flex;
            gap: 8px;
            margin-top: 4px;
        }
        .map-toggle-btn {
            flex: 1;
            background: rgba(255, 255, 255, 0.03);
            border: 1px solid var(--border-color);
            padding: 10px;
            font-size: 11px;
            font-weight: 700;
            color: var(--text-color);
            border-radius: 10px;
            cursor: pointer;
            transition: all 0.2s ease;
            letter-spacing: 0.5px;
        }
        .map-toggle-btn.active {
            background: rgba(0, 242, 254, 0.1);
            border-color: var(--primary);
            color: var(--primary);
            box-shadow: 0 0 10px rgba(0, 242, 254, 0.1);
        }

        @keyframes pulse {
            0% { transform: scale(1); opacity: 1; }
            50% { transform: scale(1.2); opacity: 0.5; }
            100% { transform: scale(1); opacity: 1; }
        }
    </style>
</head>
<body>
    <div class="container">
        <div style="display: flex; justify-content: space-between; align-items: center; margin-bottom: 20px;">
            <h1 style="margin-bottom: 0;">XuruVOIP Companion</h1>
            <button id="btn-oled-toggle" onclick="toggleOledMode()" style="background: transparent; border: 1px solid var(--border-color); border-radius: 8px; padding: 4px 8px; font-size: 11px; font-weight: 600; color: var(--text-color); cursor: pointer; display: flex; align-items: center; gap: 4px;">
                🌙 OLED
            </button>
        </div>

        <div id="auth-error" role="alert" style="display: none; margin-bottom: 20px; padding: 14px 16px; border-radius: 12px; border: 1px solid var(--danger); background: rgba(255, 78, 106, 0.12); color: var(--text-title); font-size: 14px; line-height: 1.4;">
            <strong style="color: var(--danger);">Access denied.</strong>
            This device is not authorized. Scan the QR code again from the XuruVoip settings (Companion section) to reconnect.
        </div>

        <!-- Tab Navigation -->
        <div class="tabs" id="tab-container">
            <div class="tab active" id="tab-controls" onclick="switchTab('controls')">🎛️ Controls</div>
            <div class="tab" id="tab-hud" onclick="switchTab('hud')">📺 HUD</div>
            <div class="tab" id="tab-map" onclick="switchTab('map')">🗺️ Map</div>
            <div class="tab" id="tab-network" onclick="switchTab('network')">📡 Network</div>
        </div>
        
        <div class="status-header">
            <div class="user-info">
                <span class="user-name" id="lbl-username">Player</span>
                <span class="section-title" style="margin-bottom:0; font-size:10px;" id="lbl-channel">General</span>
            </div>
            <div class="connection-dot" id="dot-connection"></div>
        </div>

        <!-- VIEW 1: CONTROLS -->
        <div id="view-controls" class="tab-view active">
            <div class="section-title">Microphone Control</div>
            <div class="grid-toggles">
                <button class="btn" id="btn-mute-prox" onclick="postAction('toggle_proximity_mute')">
                    <span class="icon">🎙️</span>
                    <span>Proximity</span>
                </button>
                <button class="btn" id="btn-mute-radio" onclick="postAction('toggle_radio_mute')">
                    <span class="icon">📻</span>
                    <span>Radio</span>
                </button>
            </div>

            <div class="section-title">Audio Mixer</div>
            <div class="controls-list" style="margin-bottom: 24px;">
                <div class="control-row">
                    <label style="font-size:12px; color:rgba(255,255,255,0.6); display:flex; justify-content:space-between; margin-bottom:4px;">
                        <span>Proximity Volume:</span>
                        <span id="val-vol-prox" style="color:var(--primary); font-weight:600;">100%</span>
                    </label>
                    <input type="range" id="slide-vol-prox" min="0" max="100" step="5" value="100" style="width:100%; accent-color:var(--primary); cursor:pointer;" oninput="changeVolume('proximity', this.value)" onchange="changeVolume('proximity', this.value)"/>
                </div>
                <div class="control-row">
                    <label style="font-size:12px; color:rgba(255,255,255,0.6); display:flex; justify-content:space-between; margin-bottom:4px;">
                        <span>Radio Volume:</span>
                        <span id="val-vol-radio" style="color:var(--primary); font-weight:600;">100%</span>
                    </label>
                    <input type="range" id="slide-vol-radio" min="0" max="100" step="5" value="100" style="width:100%; accent-color:var(--primary); cursor:pointer;" oninput="changeVolume('radio', this.value)" onchange="changeVolume('radio', this.value)"/>
                </div>
                <div class="control-row">
                    <label style="font-size:12px; color:rgba(255,255,255,0.6); display:flex; justify-content:space-between; margin-bottom:4px;">
                        <span>Profile Volume:</span>
                        <span id="val-vol-profile" style="color:var(--primary); font-weight:600;">100%</span>
                    </label>
                    <input type="range" id="slide-vol-profile" min="0" max="100" step="5" value="100" style="width:100%; accent-color:var(--primary); cursor:pointer;" oninput="changeVolume('profile', this.value)" onchange="changeVolume('profile', this.value)"/>
                </div>
            </div>

            <div class="section-title">Hardware & Systems</div>
            <div class="grid-toggles">
                <button class="btn" id="btn-helmet" onclick="postAction('toggle_helmet')">
                    <span class="icon">🪖</span>
                    <span>Visor Down</span>
                </button>
                <button class="btn" id="btn-mute-audio-prox" onclick="postAction('toggle_audio_proximity_mute')">
                    <span class="icon">🔊</span>
                    <span>Hear Prox</span>
                </button>
            </div>

            <div class="section-title">Acoustics & Voice Extras</div>
            <div class="grid-toggles">
                <button class="btn" id="btn-noise-gate" onclick="postAction('toggle_noise_gate')">
                    <span class="icon">🚪</span>
                    <span>Noise Gate</span>
                </button>
                <button class="btn" id="btn-ptt-latch" onclick="postAction('toggle_ptt_latch')">
                    <span class="icon">🔒</span>
                    <span>PTT Latch</span>
                </button>
            </div>
            <div class="grid-toggles">
                <button class="btn" id="btn-tts" onclick="postAction('toggle_tts')">
                    <span class="icon">🗣️</span>
                    <span>TTS Relay</span>
                </button>
                <button class="btn" id="btn-wake-word" onclick="postAction('toggle_wake_word')">
                    <span class="icon">🎙️</span>
                    <span>Wake Word</span>
                </button>
            </div>
            <div class="controls-list" style="margin-bottom: 24px;">
                <div class="control-row">
                    <label style="font-size:12px; color:rgba(255,255,255,0.6); display:flex; justify-content:space-between; margin-bottom:4px;">
                        <span>Noise Gate Threshold:</span>
                        <span id="val-noise-gate" style="color:var(--primary); font-weight:600;">-45 dB</span>
                    </label>
                    <input type="range" id="slide-noise-gate" min="-60" max="0" step="1" value="-45" style="width:100%; accent-color:var(--primary); cursor:pointer;" oninput="changeNoiseGateThreshold(this.value)" onchange="changeNoiseGateThreshold(this.value)"/>
                </div>
                <div class="control-row">
                    <div class="section-title">Hail Ringtone Profile</div>
                    <select id="sel-hail-profile" onchange="postAction('set_hail_ringtone_profile', { profile: this.value })">
                        <option value="Aegis">Aegis (Milspec Ringtone)</option>
                        <option value="Anvil">Anvil (Industrial Ringtone)</option>
                        <option value="Drake">Drake (Gritty Ringtone)</option>
                        <option value="RSI">RSI (Pioneer Ringtone)</option>
                        <option value="Origin">Origin (Luxury Ringtone)</option>
                    </select>
                </div>
            </div>

            <div class="controls-list">
                <div class="control-row">
                    <div class="section-title">Active Radio Channel</div>
                    <select id="sel-channel" onchange="postAction('set_channel', { channel: this.value })">
                        <option value="">General</option>
                    </select>
                </div>
                <div class="control-row">
                    <div class="section-title">Voice Changer profile</div>
                    <select id="sel-voice" onchange="postAction('set_voice_changer', { type: this.value })">
                        <option value="None">None</option>
                        <option value="Alien">Alien</option>
                        <option value="Cyborg">Cyborg</option>
                        <option value="Robotic">Robotic</option>
                        <option value="PitchShift">PitchShift</option>
                    </select>
                </div>
                <div class="control-row" style="margin-top:12px;">
                    <div class="section-title">Radio Transmit Chime</div>
                    <select id="sel-chime" onchange="postAction('set_chime_type', { type: this.value })">
                        <option value="Military">Military</option>
                        <option value="Industrial">Industrial</option>
                        <option value="Alien">Alien</option>
                        <option value="Vintage">Vintage</option>
                    </select>
                </div>

                <div class="control-row" style="margin-top:12px;">
                    <div class="section-title">Immersive Distortion</div>
                    <button class="btn" id="btn-exertion-dist" onclick="postAction('toggle_exertion_distortion')" style="width:100%; margin-bottom:12px; flex-direction:row; padding:12px;">
                        <span class="icon">🎚️</span>
                        <span>Enable Exertion & G-Force</span>
                    </button>
                    <div style="font-size:11px; color:rgba(255,255,255,0.5); margin:-6px 0 12px 0;">Star Citizen 4.10 no longer writes G-force or stamina to Game.log: only the manual values below drive this effect.</div>
                    <div style="display:flex; flex-direction:column; gap:12px;">
                        <div>
                            <label style="font-size:12px; color:rgba(255,255,255,0.6); display:flex; justify-content:space-between; margin-bottom:4px;">
                                <span>Mock G-Force:</span>
                                <span id="val-gforce" style="color:var(--primary); font-weight:600;">0.0G</span>
                            </label>
                            <input type="range" id="slide-gforce" min="0" max="1" step="0.05" value="0" style="width:100%; accent-color:var(--primary); cursor:pointer;" oninput="updateMockExertion()"/>
                        </div>
                        <div>
                            <label style="font-size:12px; color:rgba(255,255,255,0.6); display:flex; justify-content:space-between; margin-bottom:4px;">
                                <span>Mock Exertion:</span>
                                <span id="val-exertion" style="color:var(--primary); font-weight:600;">0.0</span>
                            </label>
                            <input type="range" id="slide-exertion" min="0" max="1" step="0.05" value="0" style="width:100%; accent-color:var(--primary); cursor:pointer;" oninput="updateMockExertion()"/>
                        </div>
                    </div>
                </div>
                <div class="control-row" style="margin-top:12px;">
                    <div class="section-title">Tactical Radio Relay</div>
                    <button class="btn" id="btn-repeater-mode" onclick="postAction('toggle_repeater')" style="width:100%; flex-direction:row; padding:12px;">
                        <span class="icon">📡</span>
                        <span>Beacon Mode (Repeater)</span>
                    </button>
                </div>
                <div class="control-row" style="margin-top:12px;">
                    <div class="section-title">Ship Public Address (PA)</div>
                    <button class="btn" id="btn-pa" style="width:100%; height:80px; font-size:18px; font-weight:800; text-transform:uppercase; letter-spacing:1px; background: rgba(0, 242, 254, 0.04); border-color: rgba(0, 242, 254, 0.2);" 
                            onmousedown="postAction('start_pa')" onmouseup="postAction('stop_pa')" 
                            ontouchstart="postAction('start_pa')" ontouchend="postAction('stop_pa')">
                        📢 PA Broadcast
                    </button>
                </div>
            </div>

            <div class="section-title">Active Speakers</div>
            <div class="speakers-card" id="list-speakers">
                <div class="no-speakers">No active transmissions</div>
            </div>
        </div>

        <!-- VIEW 3: HUD CUSTOMIZER -->
        <div id="view-hud" class="tab-view">
            <div class="section-title">HUD Layout & Customization</div>
            <div class="controls-list">
                <div class="control-row">
                    <div class="section-title">HUD &amp; App Theme</div>
                    <select id="sel-hud-theme" onchange="postAction('set_hud_theme', { theme: this.value })">
                        <option value="Aegis">Aegis (Milspec Green)</option>
                        <option value="Anvil">Anvil (Crimson Red)</option>
                        <option value="Drake">Drake (Amber/Rust)</option>
                        <option value="RSI">RSI (Pioneer Cobalt Blue)</option>
                        <option value="Origin">Origin (Luxury Ice Blue)</option>
                    </select>
                </div>
                <div class="control-row" style="margin-top:12px;">
                    <div class="section-title">HUD Position</div>
                    <select id="sel-hud-position" onchange="postAction('set_hud_position', { position: this.value })">
                        <option value="TopLeft">Top Left</option>
                        <option value="TopCenter">Top Center</option>
                        <option value="TopRight">Top Right</option>
                        <option value="BottomLeft">Bottom Left</option>
                        <option value="BottomCenter">Bottom Center</option>
                        <option value="BottomRight">Bottom Right</option>
                    </select>
                </div>
            </div>
            
            <div class="section-title" style="margin-top:20px;">Visibility Toggles</div>
            <div class="grid-toggles">
                <button class="btn" id="btn-hud-radar" onclick="postAction('toggle_hud_radar')">
                    <span class="icon">📡</span>
                    <span>Show Radar</span>
                </button>
                <button class="btn" id="btn-hud-speakers" onclick="postAction('toggle_hud_speakers')">
                    <span class="icon">🔊</span>
                    <span>Speakers List</span>
                </button>
            </div>
            <div class="grid-toggles">
                <button class="btn" id="btn-hud-channel" onclick="postAction('toggle_hud_channel')" style="grid-column: span 2;">
                    <span class="icon">📺</span>
                    <span>Show Connection Header</span>
                </button>
            </div>
        </div>

        <!-- VIEW 2: TACTICAL MAP -->
        <div id="view-map" class="tab-view">
            <div class="map-container">
                <div class="canvas-container">
                    <canvas id="radar-canvas"></canvas>
                </div>
                
                <div class="map-controls">
                    <div class="control-row">
                        <label style="font-size:12px; color:rgba(255,255,255,0.6); display:flex; justify-content:space-between; margin-bottom:4px;">
                            <span>Radar Range:</span>
                            <span id="val-range" style="color:var(--primary); font-weight:600;">100m</span>
                        </label>
                        <input type="range" id="slide-range" min="10" max="1000" step="10" value="100" style="width:100%; accent-color:var(--primary); cursor:pointer;" oninput="updateRange(this.value)"/>
                    </div>
                    
                    <div class="control-row">
                        <span class="section-title">MFD Orientation</span>
                        <div class="map-toggle-group">
                            <button id="btn-orient-heading" class="map-toggle-btn active" onclick="setOrientation('heading')">HEADING-UP</button>
                            <button id="btn-orient-north" class="map-toggle-btn" onclick="setOrientation('north')">NORTH-UP</button>
                        </div>
                    </div>
                </div>
            </div>
        </div>

        <!-- VIEW 4: NETWORK/RSSI DIAGNOSTICS -->
        <div id="view-network" class="tab-view">
            <div class="section-title">Network Diagnostics & RSSI</div>
            <div style="background: rgba(255, 255, 255, 0.02); border: 1px solid var(--border-color); border-radius: 16px; padding: 16px; margin-bottom: 16px; font-size: 14px;">
                <div style="display:flex; justify-content:space-between; margin-bottom: 8px;">
                    <span>Latency:</span> <span id="lbl-latency" style="color:var(--primary); font-weight:bold;">--</span>
                </div>
                <div style="display:flex; justify-content:space-between; margin-bottom: 8px;">
                    <span>Jitter:</span> <span id="lbl-jitter" style="color:var(--primary); font-weight:bold;">--</span>
                </div>
                <div style="display:flex; justify-content:space-between; margin-bottom: 8px;">
                    <span>Packet Loss:</span> <span id="lbl-packetloss" style="color:var(--danger); font-weight:bold;">--</span>
                </div>
                <div style="display:flex; justify-content:space-between;">
                    <span>Link Quality (RSSI):</span> <span id="lbl-rssi-pct" style="color:var(--green); font-weight:bold;">0%</span>
                </div>
            </div>
            <div style="margin-bottom: 16px;">
                <button id="btn-run-diagnostics" class="btn" style="width: 100%; display: flex; justify-content: center; align-items: center; padding: 12px; font-weight: bold; background: rgba(0, 242, 254, 0.05); border-color: rgba(0, 242, 254, 0.2);" onclick="runDiagnostics()">Run Network Diagnostics</button>
            </div>
            <div class="canvas-container" style="height: 180px; aspect-ratio: auto;">
                <canvas id="network-canvas"></canvas>
            </div>
        </div>
    </div>

    <script>
        // Companion API authentication: the token arrives in the URL fragment (#token=...) from the QR code,
        // is kept in local storage and sent as a header. The fragment is never sent to the server.
        const TOKEN_STORAGE_KEY = 'xuruvoip.companionToken';
        let companionToken = '';

        (function initCompanionToken() {
            const match = /(?:^#|&)token=([^&]*)/.exec(window.location.hash || '');
            if (match) {
                try {
                    companionToken = decodeURIComponent(match[1]);
                } catch (e) {
                    companionToken = match[1];
                }
                try {
                    localStorage.setItem(TOKEN_STORAGE_KEY, companionToken);
                } catch (e) {
                    // Storage unavailable: the token is kept for this page only
                }
                try {
                    history.replaceState(null, '', window.location.pathname + window.location.search);
                } catch (e) {
                    // Ignore
                }
            } else {
                try {
                    companionToken = localStorage.getItem(TOKEN_STORAGE_KEY) || '';
                } catch (e) {
                    companionToken = '';
                }
            }
        })();

        function apiHeaders(extra) {
            const headers = Object.assign({ 'X-XuruVoip-Client': 'dashboard' }, extra || {});
            if (companionToken) {
                headers['X-XuruVoip-Token'] = companionToken;
            }
            return headers;
        }

        // Shows the access banner on 401. Returns true when the request was rejected for authentication.
        function handleAuthStatus(res) {
            const banner = document.getElementById('auth-error');
            const denied = res.status === 401;
            if (banner) {
                banner.style.display = denied ? 'block' : 'none';
            }
            return denied;
        }

        let isDraggingGForce = false;
        let isDiagnosticsActive = false;
        let isDraggingExertion = false;
        let isDraggingVolProx = false;
        let isDraggingVolRadio = false;
        let isDraggingVolProfile = false;
        let isDraggingNoiseGate = false;

        // Tactical Map state
        let currentRange = 100;
        let mapOrientation = 'heading';
        let localPos = null;
        let heading = { x: 0, y: 1 };
        let remotePositions = {};
        let activeSpeakers = [];
        let networkHistory = [];

        function applyThemeColors(theme) {
            let primary = '#00e676';
            let primaryRgb = '0, 230, 118';
            let primaryGlow = 'rgba(0, 230, 118, 0.4)';
            let accent = '#008e3c';
            let glow1 = 'rgba(0, 230, 118, 0.08)';
            let glow2 = 'rgba(0, 142, 60, 0.08)';
            let bgColor = '#0a0f0d';
            let cardBg = 'rgba(18, 26, 21, 0.45)';

            switch (theme) {
                case 'Anvil':
                    primary = '#ff1744';
                    primaryRgb = '255, 23, 68';
                    primaryGlow = 'rgba(255, 23, 68, 0.4)';
                    accent = '#b7001e';
                    glow1 = 'rgba(255, 23, 68, 0.08)';
                    glow2 = 'rgba(183, 0, 30, 0.08)';
                    bgColor = '#100c0d';
                    cardBg = 'rgba(27, 19, 21, 0.45)';
                    break;
                case 'Drake':
                    primary = '#ff7300';
                    primaryRgb = '255, 115, 0';
                    primaryGlow = 'rgba(255, 115, 0, 0.4)';
                    accent = '#c24100';
                    glow1 = 'rgba(255, 115, 0, 0.08)';
                    glow2 = 'rgba(194, 65, 0, 0.08)';
                    bgColor = '#0f0d0c';
                    cardBg = 'rgba(26, 21, 19, 0.45)';
                    break;
                case 'RSI':
                    primary = '#0066ff';
                    primaryRgb = '0, 102, 255';
                    primaryGlow = 'rgba(0, 102, 255, 0.4)';
                    accent = '#0033b3';
                    glow1 = 'rgba(0, 102, 255, 0.08)';
                    glow2 = 'rgba(0, 51, 179, 0.08)';
                    bgColor = '#070b12';
                    cardBg = 'rgba(15, 20, 32, 0.45)';
                    break;
                case 'Origin':
                    primary = '#00e5ff';
                    primaryRgb = '0, 229, 255';
                    primaryGlow = 'rgba(0, 229, 255, 0.4)';
                    accent = '#007b99';
                    glow1 = 'rgba(0, 229, 255, 0.08)';
                    glow2 = 'rgba(0, 123, 153, 0.08)';
                    bgColor = '#090e10';
                    cardBg = 'rgba(17, 26, 30, 0.45)';
                    break;
                default: // Aegis / Default
                    primary = '#00e676';
                    primaryRgb = '0, 230, 118';
                    primaryGlow = 'rgba(0, 230, 118, 0.4)';
                    accent = '#008e3c';
                    glow1 = 'rgba(0, 230, 118, 0.08)';
                    glow2 = 'rgba(0, 142, 60, 0.08)';
                    bgColor = '#0a0f0d';
                    cardBg = 'rgba(18, 26, 21, 0.45)';
                    break;
            }

            const root = document.documentElement;
            root.style.setProperty('--primary', primary);
            root.style.setProperty('--primary-rgb', primaryRgb);
            root.style.setProperty('--primary-glow', primaryGlow);
            root.style.setProperty('--accent', accent);
            root.style.setProperty('--bg-glow-1', glow1);
            root.style.setProperty('--bg-glow-2', glow2);
            root.style.setProperty('--bg-color', bgColor);
            root.style.setProperty('--card-bg', cardBg);
        }

        function switchTab(tabId) {
            document.querySelectorAll('.tab').forEach(t => t.classList.remove('active'));
            document.querySelectorAll('.tab-view').forEach(v => v.classList.remove('active'));
            
            const tab = document.getElementById('tab-' + tabId);
            const view = document.getElementById('view-' + tabId);
            if (tab && view) {
                tab.classList.add('active');
                view.classList.add('active');
            }
        }

        function updateRange(val) {
            currentRange = parseInt(val);
            document.getElementById('val-range').textContent = val + 'm';
        }

        function setOrientation(mode) {
            mapOrientation = mode;
            document.getElementById('btn-orient-heading').classList.toggle('active', mode === 'heading');
            document.getElementById('btn-orient-north').classList.toggle('active', mode === 'north');
        }

        async function fetchStatus() {
            try {
                const res = await fetch('/api/status', { headers: apiHeaders(), cache: 'no-store' });
                if (handleAuthStatus(res)) return;
                if (!res.ok) return;
                const data = await res.json();
                
                // Update username and connection dot
                document.getElementById('lbl-username').textContent = data.username || 'Offline';
                document.getElementById('lbl-channel').textContent = data.activeChannel ? `Radio: ${data.activeChannel}` : 'Proximity Only';
                
                const dot = document.getElementById('dot-connection');
                if (data.posConnected && data.audioConnected) {
                    dot.className = 'connection-dot connected';
                } else {
                    dot.className = 'connection-dot';
                }

                // Update toggle buttons
                setButtonState('btn-mute-prox', data.micProximityMuted, true);
                setButtonState('btn-mute-radio', data.micRadioMuted, true);
                setButtonState('btn-mute-audio-prox', data.audioProximityMuted, true);
                setButtonState('btn-helmet', data.isHelmetOn, false);

                // Update Acoustics & Voice Extras buttons
                setButtonState('btn-noise-gate', data.enableNoiseGate, false);
                setButtonState('btn-ptt-latch', data.enablePttLatch, false);
                setButtonState('btn-tts', data.enableTts, false);
                setButtonState('btn-wake-word', data.enableWakeWord, false);

                const selHail = document.getElementById('sel-hail-profile');
                if (selHail) selHail.value = data.hailRingtoneProfile || 'Aegis';

                if (!isDraggingNoiseGate) {
                    document.getElementById('slide-noise-gate').value = data.noiseGateThreshold;
                    document.getElementById('val-noise-gate').textContent = data.noiseGateThreshold + ' dB';
                }

                // Update Active Channel Dropdown
                const selChan = document.getElementById('sel-channel');
                selChan.innerHTML = '';
                if (data.availableChannels && data.availableChannels.length > 0) {
                    data.availableChannels.forEach(ch => {
                        const opt = document.createElement('option');
                        opt.value = ch;
                        opt.textContent = ch;
                        selChan.appendChild(opt);
                    });
                    selChan.value = data.activeChannel;
                } else {
                    const opt = document.createElement('option');
                    opt.value = '';
                    opt.textContent = 'Proximity Only';
                    selChan.appendChild(opt);
                }

                // Update Voice Changer Profile
                const selVoice = document.getElementById('sel-voice');
                selVoice.value = data.voiceChangerType || 'None';

                // Update Radio Transmit Chime
                const selChime = document.getElementById('sel-chime');
                if (selChime) selChime.value = data.pttChimeType || 'Military';

                // Update HUD Theme & Position
                const selTheme = document.getElementById('sel-hud-theme');
                if (selTheme) selTheme.value = data.hudTheme || 'Aegis';
                applyThemeColors(data.hudTheme || 'Aegis');

                const selPos = document.getElementById('sel-hud-position');
                if (selPos) selPos.value = data.overlayPosition || 'TopLeft';

                // Update HUD Toggles
                setButtonState('btn-hud-radar', data.hudShowRadar, false);
                setButtonState('btn-hud-speakers', data.hudShowActiveSpeakers, false);
                setButtonState('btn-hud-channel', data.hudShowChannel, false);

                // Update voice distortion
                const btnEx = document.getElementById('btn-exertion-dist');
                if (data.enableExertionDistortion) {
                    btnEx.classList.add('active');
                } else {
                    btnEx.classList.remove('active');
                }

                // Update repeater mode
                const btnRep = document.getElementById('btn-repeater-mode');
                if (btnRep) {
                    if (data.isRadioRepeater) {
                        btnRep.classList.add('active');
                    } else {
                        btnRep.classList.remove('active');
                    }
                    if (data.enableRadioRepeaters) {
                        btnRep.parentElement.style.display = 'block';
                    } else {
                        btnRep.parentElement.style.display = 'none';
                    }
                }

                // Update PA button
                const btnPa = document.getElementById('btn-pa');
                if (btnPa) {
                    if (data.enableShipPa) {
                        btnPa.parentElement.style.display = 'block';
                    } else {
                        btnPa.parentElement.style.display = 'none';
                    }
                }
                
                // If not actively dragging, update mock sliders from status
                if (!isDraggingGForce) {
                    document.getElementById('slide-gforce').value = data.gforce;
                    document.getElementById('val-gforce').textContent = (data.gforce * 9.0).toFixed(1) + 'G';
                }
                if (!isDraggingExertion) {
                    document.getElementById('slide-exertion').value = data.exertion;
                    document.getElementById('val-exertion').textContent = data.exertion.toFixed(2);
                }
                if (!isDraggingVolProx) {
                    document.getElementById('slide-vol-prox').value = data.proximityVolume;
                    document.getElementById('val-vol-prox').textContent = data.proximityVolume + '%';
                }
                if (!isDraggingVolRadio) {
                    document.getElementById('slide-vol-radio').value = data.radioVolume;
                    document.getElementById('val-vol-radio').textContent = data.radioVolume + '%';
                }
                if (!isDraggingVolProfile) {
                    document.getElementById('slide-vol-profile').value = data.profileVolume;
                    document.getElementById('val-vol-profile').textContent = data.profileVolume + '%';
                }

                // Update Active Speakers
                const list = document.getElementById('list-speakers');
                list.innerHTML = '';
                if (data.activeSpeakers && data.activeSpeakers.length > 0) {
                    data.activeSpeakers.forEach(spk => {
                        const item = document.createElement('div');
                        item.className = 'speaker-item';
                        // Player names come from other clients: never inject them as HTML
                        const dot = document.createElement('span');
                        dot.className = 'speaker-dot';
                        const name = document.createElement('span');
                        name.textContent = spk;
                        item.append(dot, name);
                        list.appendChild(item);
                    });
                } else {
                    list.innerHTML = '<div class="no-speakers">No active transmissions</div>';
                }

                // Update tab bar visibility and map data
                const tabContainer = document.getElementById('tab-container');
                tabContainer.style.display = 'flex';
                document.getElementById('tab-map').style.display = data.enableCompanionMap ? 'flex' : 'none';
                if (!data.enableCompanionMap && document.getElementById('tab-map').classList.contains('active')) {
                    switchTab('controls');
                }

                localPos = data.localPos;
                heading = data.heading || { x: 0, y: 1 };
                remotePositions = data.remotePositions || {};
                activeSpeakers = data.activeSpeakers || [];

                // Network statistics history
                let lat = data.latency && data.latency !== '--' ? parseInt(data.latency) : 0;
                let jit = data.jitter && data.jitter !== '--' ? parseInt(data.jitter) : 0;
                let loss = data.packetLoss && data.packetLoss !== '--' ? parseFloat(data.packetLoss) : 0;
                let rssi = 0;
                if (data.posConnected && data.audioConnected) {
                    rssi = 100 - (lat * 0.3) - (jit * 1.5) - (loss * 8);
                    rssi = Math.max(0, Math.min(100, Math.round(rssi)));
                }

                isDiagnosticsActive = data.isDiagnosticsRunning;
                const btnDiag = document.getElementById('btn-run-diagnostics');
                if (btnDiag) {
                    if (isDiagnosticsActive) {
                        btnDiag.disabled = true;
                        btnDiag.textContent = 'Running Diagnostics...';
                    } else {
                        btnDiag.disabled = false;
                        btnDiag.textContent = 'Run Network Diagnostics';
                    }
                }

                const lblLat = document.getElementById('lbl-latency');
                if (lblLat) lblLat.textContent = data.latency;
                const lblJit = document.getElementById('lbl-jitter');
                if (lblJit) lblJit.textContent = data.jitter;
                const lblLoss = document.getElementById('lbl-packetloss');
                if (lblLoss) lblLoss.textContent = data.packetLoss;
                const lblRssi = document.getElementById('lbl-rssi-pct');
                if (lblRssi) lblRssi.textContent = rssi + '%';

                networkHistory.push({ lat, jit, loss, rssi });
                if (networkHistory.length > 50) networkHistory.shift();

            } catch (err) {
                console.error(err);
            }
        }

        function setButtonState(id, isMutedOrActive, isMuteBtn) {
            const btn = document.getElementById(id);
            if (btn) {
                if (isMuteBtn) {
                    if (isMutedOrActive) {
                        btn.classList.add('muted');
                        btn.classList.remove('active');
                    } else {
                        btn.classList.add('active');
                        btn.classList.remove('muted');
                    }
                } else {
                    if (isMutedOrActive) {
                        btn.classList.add('active');
                    } else {
                        btn.classList.remove('active');
                    }
                }
            }
        }

        async function postAction(action, params = {}) {
            try {
                const res = await fetch('/api/action', {
                    method: 'POST',
                    headers: apiHeaders({ 'Content-Type': 'application/json' }),
                    body: JSON.stringify({ action, ...params })
                });
                if (handleAuthStatus(res)) return;
                setTimeout(fetchStatus, 50);
            } catch (err) {
                console.error(err);
            }
        }

        function updateMockExertion() {
            const gf = parseFloat(document.getElementById('slide-gforce').value);
            const ex = parseFloat(document.getElementById('slide-exertion').value);
            document.getElementById('val-gforce').textContent = (gf * 9.0).toFixed(1) + 'G';
            document.getElementById('val-exertion').textContent = ex.toFixed(2);
            postAction('set_exertion', { gforce: gf, exertion: ex });
        }

        function changeVolume(channel, val) {
            document.getElementById('val-vol-' + channel).textContent = val + '%';
            postAction('set_volume', { channel: channel, volume: parseFloat(val) });
        }

        function changeNoiseGateThreshold(val) {
            document.getElementById('val-noise-gate').textContent = val + ' dB';
            postAction('set_noise_gate_threshold', { threshold: parseFloat(val) });
        }

        function runDiagnostics() {
            isDiagnosticsActive = true;
            const btn = document.getElementById('btn-run-diagnostics');
            if (btn) {
                btn.disabled = true;
                btn.textContent = 'Running Diagnostics...';
            }
            postAction('run_diagnostics', {});
        }

        function drawNetwork() {
            const canvas = document.getElementById('network-canvas');
            if (!canvas) return;
            const ctx = canvas.getContext('2d');
            const dpr = window.devicePixelRatio || 1;
            const rect = canvas.getBoundingClientRect();
            canvas.width = rect.width * dpr;
            canvas.height = rect.height * dpr;
            ctx.scale(dpr, dpr);

            const w = rect.width;
            const h = rect.height;
            ctx.clearRect(0, 0, w, h);

            if (networkHistory.length === 0) {
                ctx.fillStyle = 'rgba(255,255,255,0.2)';
                ctx.font = '12px Outfit';
                ctx.textAlign = 'center';
                ctx.textBaseline = 'middle';
                ctx.fillText('Waiting for connection...', w / 2, h / 2);
                return;
            }

            const primaryRgb = getComputedStyle(document.documentElement).getPropertyValue('--primary-rgb').trim() || '0, 242, 254';

            // Draw grid lines
            ctx.strokeStyle = 'rgba(' + primaryRgb + ', 0.05)';
            ctx.lineWidth = 1;
            for (let y = 0.25; y <= 0.75; y += 0.25) {
                ctx.beginPath();
                ctx.moveTo(0, h * y);
                ctx.lineTo(w, h * y);
                ctx.stroke();
            }

            // Draw RSSI gradient line
            ctx.beginPath();
            const step = w / 49;
            for (let i = 0; i < networkHistory.length; i++) {
                const x = i * step;
                const y = h - 15 - (networkHistory[i].rssi / 100) * (h - 30);
                if (i === 0) ctx.moveTo(x, y);
                else ctx.lineTo(x, y);
            }
            ctx.strokeStyle = 'var(--primary)';
            ctx.lineWidth = 2;
            ctx.stroke();

            // Fill under RSSI line
            ctx.lineTo((networkHistory.length - 1) * step, h);
            ctx.lineTo(0, h);
            ctx.closePath();
            const grad = ctx.createLinearGradient(0, 0, 0, h);
            grad.addColorStop(0, 'rgba(' + primaryRgb + ', 0.15)');
            grad.addColorStop(1, 'rgba(' + primaryRgb + ', 0)');
            ctx.fillStyle = grad;
            ctx.fill();

            // Draw Latency as a thin dotted red line on the same graph
            ctx.beginPath();
            ctx.setLineDash([2, 4]);
            for (let i = 0; i < networkHistory.length; i++) {
                const x = i * step;
                const y = h - 15 - (Math.min(150, networkHistory[i].lat) / 150) * (h - 30);
                if (i === 0) ctx.moveTo(x, y);
                else ctx.lineTo(x, y);
            }
            ctx.strokeStyle = 'var(--danger)';
            ctx.lineWidth = 1;
            ctx.stroke();
            ctx.setLineDash([]); // Reset dash

            // Draw scrolling scan lines when diagnostics are active
            if (isDiagnosticsActive) {
                ctx.strokeStyle = 'rgba(' + primaryRgb + ', 0.2)';
                ctx.lineWidth = 1.5;
                const offset = (Date.now() / 15) % w;
                
                // Draw a sweeping vertical scanline
                ctx.beginPath();
                ctx.moveTo(offset, 0);
                ctx.lineTo(offset, h);
                ctx.stroke();

                // Draw secondary scanline
                ctx.strokeStyle = 'rgba(' + primaryRgb + ', 0.1)';
                ctx.beginPath();
                ctx.moveTo((offset + w / 2) % w, 0);
                ctx.lineTo((offset + w / 2) % w, h);
                ctx.stroke();
            }
        }

        // Radar Canvas drawing loop
        function initRadar() {
            const canvas = document.getElementById('radar-canvas');
            if (!canvas) return;
            const ctx = canvas.getContext('2d');
            
            function draw() {
                // Draw Network Graph as well
                drawNetwork();

                const dpr = window.devicePixelRatio || 1;
                const rect = canvas.getBoundingClientRect();
                canvas.width = rect.width * dpr;
                canvas.height = rect.height * dpr;
                ctx.scale(dpr, dpr);

                const width = rect.width;
                const height = rect.height;
                const cx = width / 2;
                const cy = height / 2;
                const radius = Math.min(width, height) / 2 - 20;

                const primaryRgb = getComputedStyle(document.documentElement).getPropertyValue('--primary-rgb').trim() || '0, 242, 254';

                ctx.clearRect(0, 0, width, height);

                // 1. Draw static background grid (rings)
                ctx.strokeStyle = 'rgba(' + primaryRgb + ', 0.08)';
                ctx.lineWidth = 1;
                for (let r = 0.25; r <= 1.00; r += 0.25) {
                    ctx.beginPath();
                    ctx.arc(cx, cy, radius * r, 0, Math.PI * 2);
                    ctx.stroke();
                    
                    // Draw range label
                    ctx.fillStyle = 'rgba(' + primaryRgb + ', 0.3)';
                    ctx.font = '8px monospace';
                    ctx.textBaseline = 'middle';
                    ctx.textAlign = 'center';
                    ctx.fillText(`${Math.round(currentRange * r)}m`, cx, cy - radius * r + 10);
                }

                // Calculate heading angle
                let theta = Math.atan2(-heading.y, heading.x); // screen angle: North is Y+ (canvas Y-)

                // 2. Rotatable elements
                ctx.save();
                if (mapOrientation === 'heading') {
                    ctx.translate(cx, cy);
                    ctx.rotate(-theta - Math.PI / 2);
                    ctx.translate(-cx, -cy);
                }

                // Draw crosshairs (radial axes)
                ctx.strokeStyle = 'rgba(' + primaryRgb + ', 0.05)';
                ctx.beginPath();
                ctx.moveTo(cx - radius, cy); ctx.lineTo(cx + radius, cy);
                ctx.moveTo(cx, cy - radius); ctx.lineTo(cx, cy + radius);
                ctx.stroke();

                // Draw compass letters
                ctx.fillStyle = 'rgba(' + primaryRgb + ', 0.5)';
                ctx.font = 'bold 10px Outfit';
                ctx.textAlign = 'center';
                ctx.textBaseline = 'middle';
                ctx.fillText('N', cx, cy - radius + 8);
                ctx.fillText('S', cx, cy + radius - 8);
                ctx.fillText('E', cx + radius - 8, cy);
                ctx.fillText('W', cx - radius + 8, cy);

                // Draw remote players
                if (localPos && remotePositions) {
                    const scale = radius / currentRange;
                    Object.keys(remotePositions).forEach(name => {
                        const rp = remotePositions[name];
                        // dx/dy are computed by the client with the server proximity rule
                        const dx = rp.dx;
                        const dy = rp.dy;
                        const dist = Math.sqrt(dx*dx + dy*dy);
                        if (dist > currentRange) return; // out of range

                        // Screen coordinates for remote player
                        const rx = cx + dx * scale;
                        const ry = cy - dy * scale; // negative because game Y+ is North, canvas Y+ is South

                        // Check if speaker is active
                        const isSpeaking = activeSpeakers.includes(name);

                        // Draw speaker waves if speaking
                        if (isSpeaking) {
                            const t = (Date.now() / 400) % 1.0;
                            ctx.strokeStyle = `rgba(61, 219, 133, ${1.0 - t})`;
                            ctx.lineWidth = 1.5;
                            ctx.beginPath();
                            ctx.arc(rx, ry, 6 + t * 12, 0, Math.PI * 2);
                            ctx.stroke();
                        }

                        // Draw contact marker
                        ctx.beginPath();
                        ctx.arc(rx, ry, 4, 0, Math.PI * 2);
                        ctx.fillStyle = isSpeaking ? 'var(--green)' : 'var(--primary)';
                        ctx.fill();
                        ctx.strokeStyle = '#ffffff';
                        ctx.lineWidth = 1;
                        ctx.stroke();

                        // Draw label
                        ctx.fillStyle = '#ffffff';
                        ctx.font = '9px Outfit';
                        ctx.textAlign = 'left';
                        ctx.textBaseline = 'middle';
                        ctx.fillText(`${name} (${Math.round(dist)}m)`, rx + 8, ry);
                    });
                }

                ctx.restore();

                // 3. Draw sweep line (in screen space)
                let sweepAngle = (Date.now() / 2500) % (Math.PI * 2);
                let trailSteps = 20;
                let arcSize = 40 * Math.PI / 180;
                for (let i = 0; i < trailSteps; i++) {
                    let alpha = (i / trailSteps) * 0.08;
                    let angle = sweepAngle - (trailSteps - i) * (arcSize / trailSteps);
                    ctx.beginPath();
                    ctx.moveTo(cx, cy);
                    ctx.arc(cx, cy, radius, angle, angle + (arcSize / trailSteps));
                    ctx.closePath();
                    ctx.fillStyle = `rgba(${primaryRgb}, ${alpha})`;
                    ctx.fill();
                }
                ctx.beginPath();
                ctx.moveTo(cx, cy);
                ctx.lineTo(cx + Math.cos(sweepAngle) * radius, cy + Math.sin(sweepAngle) * radius);
                ctx.strokeStyle = 'rgba(' + primaryRgb + ', 0.25)';
                ctx.lineWidth = 1;
                ctx.stroke();

                // 4. Draw local player at center
                ctx.save();
                ctx.translate(cx, cy);
                if (mapOrientation === 'north') {
                    ctx.rotate(theta + Math.PI / 2);
                }
                ctx.beginPath();
                ctx.moveTo(0, -8);
                ctx.lineTo(-6, 6);
                ctx.lineTo(0, 3);
                ctx.lineTo(6, 6);
                ctx.closePath();
                ctx.fillStyle = 'var(--primary)';
                ctx.fill();
                ctx.strokeStyle = '#ffffff';
                ctx.lineWidth = 1;
                ctx.stroke();
                ctx.restore();

                // 5. HUD Text Overlay (Zone name, Coordinates, etc.)
                ctx.fillStyle = 'rgba(255, 255, 255, 0.4)';
                ctx.font = '9px monospace';
                ctx.textAlign = 'left';
                ctx.textBaseline = 'top';
                if (localPos) {
                    const truncatedZone = localPos.zone ? (localPos.zone.length > 18 ? localPos.zone.substring(0,18) + '...' : localPos.zone) : 'SYSTEM';
                    ctx.fillText(`ZONE: ${truncatedZone.toUpperCase()}`, 15, 20);
                    ctx.fillText(`POS: ${Math.round(localPos.x)}, ${Math.round(localPos.y)}, ${Math.round(localPos.z)}`, 15, 32);
                } else {
                    ctx.fillText('SYS: NO POSITION DATA', 15, 20);
                }
                
                ctx.textAlign = 'right';
                ctx.fillText(`RANGE: ${currentRange}M`, width - 15, 20);
                ctx.fillText(`MODE: ${mapOrientation.toUpperCase()}-UP`, width - 15, 32);

                requestAnimationFrame(draw);
            }
            
            requestAnimationFrame(draw);
        }

        // Add event listeners for dragging
        document.getElementById('slide-gforce').addEventListener('mousedown', () => isDraggingGForce = true);
        document.getElementById('slide-gforce').addEventListener('mouseup', () => { isDraggingGForce = false; updateMockExertion(); });
        document.getElementById('slide-gforce').addEventListener('touchstart', () => isDraggingGForce = true);
        document.getElementById('slide-gforce').addEventListener('touchend', () => { isDraggingGForce = false; updateMockExertion(); });

        document.getElementById('slide-exertion').addEventListener('mousedown', () => isDraggingExertion = true);
        document.getElementById('slide-exertion').addEventListener('mouseup', () => { isDraggingExertion = false; updateMockExertion(); });
        document.getElementById('slide-exertion').addEventListener('touchstart', () => isDraggingExertion = true);
        document.getElementById('slide-exertion').addEventListener('touchend', () => { isDraggingExertion = false; updateMockExertion(); });

        document.getElementById('slide-vol-prox').addEventListener('mousedown', () => isDraggingVolProx = true);
        document.getElementById('slide-vol-prox').addEventListener('mouseup', () => isDraggingVolProx = false);
        document.getElementById('slide-vol-prox').addEventListener('touchstart', () => isDraggingVolProx = true);
        document.getElementById('slide-vol-prox').addEventListener('touchend', () => isDraggingVolProx = false);

        document.getElementById('slide-vol-radio').addEventListener('mousedown', () => isDraggingVolRadio = true);
        document.getElementById('slide-vol-radio').addEventListener('mouseup', () => isDraggingVolRadio = false);
        document.getElementById('slide-vol-radio').addEventListener('touchstart', () => isDraggingVolRadio = true);
        document.getElementById('slide-vol-radio').addEventListener('touchend', () => isDraggingVolRadio = false);

        document.getElementById('slide-vol-profile').addEventListener('mousedown', () => isDraggingVolProfile = true);
        document.getElementById('slide-vol-profile').addEventListener('mouseup', () => isDraggingVolProfile = false);
        document.getElementById('slide-vol-profile').addEventListener('touchstart', () => isDraggingVolProfile = true);
        document.getElementById('slide-vol-profile').addEventListener('touchend', () => isDraggingVolProfile = false);

        document.getElementById('slide-noise-gate').addEventListener('mousedown', () => isDraggingNoiseGate = true);
        document.getElementById('slide-noise-gate').addEventListener('mouseup', () => { isDraggingNoiseGate = false; changeNoiseGateThreshold(document.getElementById('slide-noise-gate').value); });
        document.getElementById('slide-noise-gate').addEventListener('touchstart', () => isDraggingNoiseGate = true);
        document.getElementById('slide-noise-gate').addEventListener('touchend', () => { isDraggingNoiseGate = false; changeNoiseGateThreshold(document.getElementById('slide-noise-gate').value); });

        function toggleOledMode() {
            const active = document.body.classList.toggle('oled-theme');
            try {
                localStorage.setItem('oled-theme', active ? 'true' : 'false');
            } catch (e) {
                // Storage unavailable
            }
            const btn = document.getElementById('btn-oled-toggle');
            if (btn) {
                btn.innerText = active ? '☀️ NORMAL' : '🌙 OLED';
            }
        }

        let oledStored = false;
        try {
            oledStored = localStorage.getItem('oled-theme') === 'true';
        } catch (e) {
            oledStored = false;
        }
        if (oledStored) {
            document.body.classList.add('oled-theme');
            const btn = document.getElementById('btn-oled-toggle');
            if (btn) btn.innerText = '☀️ NORMAL';
        }

        // Poll every 500ms
        setInterval(fetchStatus, 500);
        fetchStatus();
        initRadar();
    </script>
</body>
</html>
""";
}
