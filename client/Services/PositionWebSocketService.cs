using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using XuruVoipClient.Controllers;
using XuruVoipClient.Models;

namespace XuruVoipClient.Services;

// ─── Protocol types matching server types.go ───────────────────────────────

file record MsgJoin(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("protocol")] int Protocol,
    [property: JsonPropertyName("client_version")] string ClientVersion,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("password")] string Password,
    [property: JsonPropertyName("hwid")] string Hwid,
    [property: JsonPropertyName("language")] string Language);

file record MsgPos(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("pos")] PosPayload Pos,
    [property: JsonPropertyName("ts_capture")] double TsCapture);

file record PosPayload(
    [property: JsonPropertyName("x")] double X,
    [property: JsonPropertyName("y")] double Y,
    [property: JsonPropertyName("z")] double Z,
    [property: JsonPropertyName("zone")] string Zone,
    [property: JsonPropertyName("container_id")] string ContainerID,
    [property: JsonPropertyName("container_name")] string ContainerName,
    // Optional fields: omitted when unknown, ignored by servers that do not know them
    [property: JsonPropertyName("parent_zone"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ParentZone,
    [property: JsonPropertyName("parent_x"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ParentX,
    [property: JsonPropertyName("parent_y"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ParentY,
    [property: JsonPropertyName("parent_z"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ParentZ,
    [property: JsonPropertyName("shard"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Shard);

file record MsgBase([property: JsonPropertyName("type")] string Type);

/// <summary>
/// Manages the WebSocket connection to the position server (port 8888).
/// Handles authentication, audio ticket retrieval and continuous position sending.
/// </summary>
public class PositionWebSocketService : IAsyncDisposable, IPositionSender, IHailSignaling, IRadioChannelSender
{
    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private Task? _receiveTask;
    private Task? _pingTask;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    /// <summary>Maximum time a single send may take before the connection is considered stuck.</summary>
    internal const int SendTimeoutMs = 5000;

    /// <summary>
    /// The server answers each JSON ping (sent every 10 s) with a JSON pong, so a healthy
    /// connection receives at least one message every 10 s. No message for this long means
    /// the connection is dead even if the socket still reports Open.
    /// </summary>
    internal const int ReceiveIdleTimeoutMs = 45000;

    // Environment.TickCount64 of the last message received on the current connection
    private long _lastMessageReceivedMs;
    // 1 once Disconnected was raised for the current connection
    private int _disconnectSignaled;

    public bool IsConnected => _ws?.State == WebSocketState.Open;
    public string? AudioTicket { get; private set; }
    public string? WelcomeError { get; private set; }
    public string? WelcomeErrorReason { get; private set; }
    public bool IsSpatialAudioSupportedByServer { get; private set; }

    /// <summary>Session ID assigned by the server in the last welcome (my_sid). 0 when not connected.</summary>
    public ushort MySid { get; private set; }

    /// <summary>Canonical player name returned by the server in the last welcome (my_name).</summary>
    public string? MyName { get; private set; }

    /// <summary>Set when the last connection was rejected because the server certificate differs from the pinned one.</summary>
    public CertificateMismatch? CertificateMismatch { get; private set; }

    /// <summary>Session ID to player name map shared with the UDP audio channel.</summary>
    public PlayerSessionMap Sessions { get; } = new();

    /// <summary>Raised when a certificate was pinned on first use and the configuration should be saved.</summary>
    public event Action? CertificatePinned;

    public event Action<string>? ServerMessage;  // raw JSON from server
    public event Action? Connected;
    public event Action<string>? Disconnected;
    public event Action<List<string>, string>? WelcomeReceived;

    public async Task<bool> ConnectAsync(AppConfig config)
    {
        LogService.Info($"Initiating connection to Position Server for user '{config.Username}'...");
        Disconnect();
        WelcomeError = null;
        WelcomeErrorReason = null;
        CertificateMismatch = null;
        MySid = 0;
        MyName = null;
        _cts = new CancellationTokenSource();
        _ws = new ClientWebSocket();

        try
        {
            // Build position server URI
            string serverAddr = config.ServerAddress.Trim();
            if (!serverAddr.StartsWith("ws://") && !serverAddr.StartsWith("wss://"))
            {
                serverAddr = "wss://" + serverAddr;
            }
            var baseUri = new Uri(serverAddr);
            var posUri = new UriBuilder(baseUri) { Port = config.PositionPort }.Uri;

            // The server certificate is self-signed: trust on first use, keyed by host:port
            string pinKey = CertificatePinning.GetKey(posUri.Host, posUri.Port);
            config.PinnedCertificates ??= new();
            var pins = config.PinnedCertificates;
            _ws.Options.RemoteCertificateValidationCallback = (sender, cert, chain, errors) =>
                ValidateServerCertificate(pins, pinKey, cert);

            LogService.Info($"Connecting to Position Server endpoint: {posUri}");
            await _ws.ConnectAsync(posUri, _cts.Token);
            LogService.Info("WebSocket connected to Position Server. Sending join authentication frame...");

            // Send join message
            var join = new MsgJoin("join", Protocol.Version, Protocol.ClientVersion, config.Username, config.ServerPassword, config.UserPassword, config.Hwid, config.Language);
            await SendJsonAsync(join);

            // Wait for welcome (with audio_ticket), timeout 5s
            LogService.Info("Awaiting welcome frame and audio ticket...");
            using var timeout = new CancellationTokenSource(5000);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, timeout.Token);

            AudioTicket = await ReceiveTicketAsync(config, linked.Token);

            if (AudioTicket == null)
            {
                WelcomeError ??= ConnectionErrorMapper.NoTicketMessage;
                LogService.Error("Authentication failed: Server did not return an audio ticket.");
                return false;
            }

            LogService.Info("Successfully authenticated with Position Server. Starting loops...");
            Interlocked.Exchange(ref _lastMessageReceivedMs, Environment.TickCount64);
            Interlocked.Exchange(ref _disconnectSignaled, 0);
            Connected?.Invoke();
            _receiveTask = ReceiveLoopAsync(_cts.Token);
            _pingTask = PingLoopAsync(_cts, _cts.Token);
            return true;
        }
        catch (Exception ex)
        {
            WelcomeError = ex.Message;
            LogService.Error("Failed to connect or authenticate with Position Server", ex);
            return false;
        }
    }

    private bool ValidateServerCertificate(IDictionary<string, string> pins, string pinKey, System.Security.Cryptography.X509Certificates.X509Certificate? cert)
    {
        if (cert == null)
        {
            LogService.Error($"No TLS certificate presented by {pinKey}. Rejecting connection.");
            return false;
        }

        string fingerprint = CertificatePinning.ComputeFingerprint(cert.GetRawCertData());
        var result = CertificatePinning.Check(pins, pinKey, fingerprint, out string? expected);
        switch (result)
        {
            case PinCheckResult.FirstUse:
                LogService.Info($"Pinned TLS certificate for {pinKey} on first use: {fingerprint}");
                CertificatePinned?.Invoke();
                return true;
            case PinCheckResult.Match:
                return true;
            default:
                CertificateMismatch = new CertificateMismatch(pinKey, expected ?? "", fingerprint);
                LogService.Error($"TLS certificate for {pinKey} does not match the pinned fingerprint. Expected {expected}, received {fingerprint}. Rejecting connection.");
                return false;
        }
    }

    public async Task SendPositionAsync(PlayerPosition pos)
    {
        if (!IsConnected) return;
        await SendRawJsonAsync(SerializePosition(pos));
    }

    /// <summary>
    /// JSON of the "pos" message. parent_zone/parent_x/parent_y/parent_z are only written when the parent frame
    /// is known, and shard only when it is known.
    /// </summary>
    internal static string SerializePosition(PlayerPosition pos)
    {
        bool hasParent = pos.HasParent;
        var msg = new MsgPos("pos",
            new PosPayload(pos.X, pos.Y, pos.Z, pos.Zone, pos.ContainerID, pos.ContainerName,
                hasParent ? pos.ParentZone : null,
                hasParent ? pos.ParentX : null,
                hasParent ? pos.ParentY : null,
                hasParent ? pos.ParentZ : null,
                string.IsNullOrEmpty(pos.Shard) ? null : pos.Shard),
            pos.TsCapture);
        return JsonSerializer.Serialize(msg);
    }

    /// <summary>
    /// Tells the server that the local position is no longer valid (the player left the game world).
    /// Servers that do not know this message ignore it.
    /// </summary>
    public async Task SendPositionClearAsync()
    {
        if (!IsConnected) return;
        LogService.Info("Sending position_clear (position no longer valid)");
        await SendJsonAsync(new MsgBase("position_clear"));
    }

    public async Task SetChannelAsync(string channel)
    {
        if (!IsConnected) return;
        LogService.Info($"Changing active radio channel to: {channel}");
        await SendJsonAsync(new { type = "set_channel", channel });
    }

    public async Task SetHelmetAsync(bool helmetOn)
    {
        if (!IsConnected) return;
        LogService.Info($"Sending helmet status update: equipped={helmetOn}");
        await SendJsonAsync(new { type = "helmet", helmet_on = helmetOn });
    }

    public async Task SetScOnlineAsync(bool online)
    {
        if (!IsConnected) return;
        LogService.Info($"Sending Star Citizen status update: online={online}");
        await SendJsonAsync(new { type = online ? "sc_online" : "sc_offline" });
    }

    public async Task SendToggleRepeaterAsync(bool active)
    {
        if (!IsConnected) return;
        LogService.Info($"Sending toggle repeater status: active={active}");
        await SendJsonAsync(new { type = "toggle_repeater", active = active });
    }

    public async Task SendProxShortAsync(bool active)
    {
        if (!IsConnected) return;
        LogService.Info($"Sending prox_short update: active={active}");
        await SendJsonAsync(new { type = "prox_short", active = active });
    }

    public async Task SendHailRequestAsync(string target)
    {
        if (!IsConnected) return;
        LogService.Info($"Sending hail request to target: {target}");
        await SendJsonAsync(new { type = "hail_request", target = target });
    }

    public async Task SendHailAcceptAsync()
    {
        if (!IsConnected) return;
        LogService.Info("Sending hail accept message");
        await SendJsonAsync(new { type = "hail_accept" });
    }

    public async Task SendHailDeclineAsync()
    {
        if (!IsConnected) return;
        LogService.Info("Sending hail decline/end message");
        await SendJsonAsync(new { type = "hail_decline" });
    }

    public void Disconnect()
    {
        if (_ws != null)
        {
            LogService.Info("Disconnecting Position Server client...");
        }
        _cts?.Cancel();
        _ws?.Dispose();
        _ws = null;
        AudioTicket = null;
        Sessions.Clear();
    }

    /// <summary>Maximum size of a single message accepted from the Position Server.</summary>
    internal const int MaxMessageBytes = 1024 * 1024;

    /// <summary>
    /// Reads one complete text message, reassembling fragments until EndOfMessage.
    /// Returns null when the server sent a Close frame.
    /// </summary>
    internal static async Task<string?> ReceiveFullMessageAsync(WebSocket ws, byte[] buffer, CancellationToken ct)
    {
        using var message = new System.IO.MemoryStream();
        while (true)
        {
            var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            if (message.Length + result.Count > MaxMessageBytes)
            {
                throw new InvalidOperationException($"Position Server message exceeds {MaxMessageBytes} bytes");
            }
            message.Write(buffer, 0, result.Count);

            if (result.EndOfMessage)
            {
                // Decode once on the full payload so multi-byte UTF-8 characters are never split
                return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            }
        }
    }

    private async Task<string?> ReceiveTicketAsync(AppConfig config, CancellationToken ct)
    {
        var buf = new byte[8192];
        while (!ct.IsCancellationRequested)
        {
            var json = await ReceiveFullMessageAsync(_ws!, buf, ct);
            if (json == null)
            {
                LogService.Info("Received Close frame from Position Server during authentication.");
                return null;
            }

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("type", out var typeEl) &&
                typeEl.GetString() == "welcome")
            {
                var channelsList = new List<string>();
                if (doc.RootElement.TryGetProperty("channels", out var chanEl) && chanEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in chanEl.EnumerateArray())
                    {
                        var s = item.GetString();
                        if (s != null) channelsList.Add(s);
                    }
                }
                string activeChan = "";
                if (doc.RootElement.TryGetProperty("my_active_channel", out var actEl))
                {
                    activeChan = actEl.GetString() ?? "";
                }

                bool spatialSupported = false;
                if (doc.RootElement.TryGetProperty("spatial_audio_supported", out var spatialEl))
                {
                    spatialSupported = spatialEl.GetBoolean();
                }
                IsSpatialAudioSupportedByServer = spatialSupported;

                // Session IDs must be known before the UDP channel starts receiving relayed audio
                var (mySid, myName) = Sessions.ApplyWelcome(doc.RootElement);
                if (mySid == 0)
                {
                    // A v1 server ignores the protocol field and sends no session ID: the UDP channel cannot register
                    WelcomeErrorReason = ConnectionErrorMapper.ReasonServerOutdated;
                    WelcomeError = "Server did not provide a session ID (protocol v1 server).";
                    LogService.Error($"Welcome error: {WelcomeError}");
                    return null;
                }
                MySid = mySid;
                MyName = string.IsNullOrWhiteSpace(myName) ? config.Username : myName;
                if (!string.Equals(MyName, config.Username, StringComparison.Ordinal))
                {
                    LogService.Info($"Server canonical name '{MyName}' differs from configured username '{config.Username}'.");
                }

                WelcomeReceived?.Invoke(channelsList, activeChan);
                ServerMessage?.Invoke(json);

                if (doc.RootElement.TryGetProperty("audio_ticket", out var ticketEl))
                    return ticketEl.GetString();
            }
            else if (doc.RootElement.TryGetProperty("type", out var errType) &&
                     errType.GetString() == "error")
            {
                if (doc.RootElement.TryGetProperty("message", out var msgEl))
                    WelcomeError = msgEl.GetString();
                if (doc.RootElement.TryGetProperty("reason", out var reasonEl))
                    WelcomeErrorReason = reasonEl.GetString();
                LogService.Error($"Welcome error received: {WelcomeError} (reason: {WelcomeErrorReason})");
                return null;
            }
        }
        return null;
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buf = new byte[8192];
        try
        {
            while (!ct.IsCancellationRequested && _ws?.State == WebSocketState.Open)
            {
                var json = await ReceiveFullMessageAsync(_ws, buf, ct);
                if (json == null)
                {
                    LogService.Info("Position Server closed connection via Close frame.");
                    SignalDisconnected("Server closed connection");
                    return;
                }
                Interlocked.Exchange(ref _lastMessageReceivedMs, Environment.TickCount64);
                UpdateSessions(json);
                ServerMessage?.Invoke(json);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested) return;
            LogService.Error("Exception in Position Server ReceiveLoop", ex);
            SignalDisconnected(ex.Message);
        }
    }

    /// <summary>Raises Disconnected at most once per connection.</summary>
    private void SignalDisconnected(string reason)
    {
        if (Interlocked.Exchange(ref _disconnectSignaled, 1) == 0)
        {
            Disconnected?.Invoke(reason);
        }
    }

    /// <summary>True when no message was received for longer than <paramref name="timeoutMs"/>.</summary>
    internal static bool IsReceiveIdle(long lastMessageMs, long nowMs, int timeoutMs) =>
        nowMs - lastMessageMs > timeoutMs;

    private void UpdateSessions(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            Sessions.ApplyServerMessage(doc.RootElement, MySid);
        }
        catch (JsonException ex)
        {
            LogService.Error("Invalid JSON received from Position Server", ex);
        }
    }

    private Task SendJsonAsync<T>(T msg) => SendRawJsonAsync(JsonSerializer.Serialize(msg));

    private async Task SendRawJsonAsync(string json)
    {
        var ws = _ws;
        var connectionCts = _cts;
        if (ws?.State != WebSocketState.Open || connectionCts == null) return;

        CancellationToken connectionToken;
        try
        {
            connectionToken = connectionCts.Token;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        // A send that does not complete within SendTimeoutMs aborts the socket; the receive loop
        // then fails and the normal reconnect path runs
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(connectionToken);
        timeoutCts.CancelAfter(SendTimeoutMs);

        try
        {
            await _sendLock.WaitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            if (!connectionToken.IsCancellationRequested)
            {
                LogService.Error("Timed out waiting to send a JSON message to Position Server");
            }
            return;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            await ws.SendAsync(bytes, WebSocketMessageType.Text, true, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (connectionToken.IsCancellationRequested)
        {
            // Connection is closing
        }
        catch (Exception ex)
        {
            LogService.Error("Error sending JSON message to Position Server", ex);
        }
        finally { _sendLock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_receiveTask != null) await _receiveTask.ConfigureAwait(false);
        if (_pingTask != null) await _pingTask.ConfigureAwait(false);
        _ws?.Dispose();
    }

    private async Task PingLoopAsync(CancellationTokenSource connectionCts, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && IsConnected)
            {
                await Task.Delay(10000, ct); // Ping every 10 seconds

                long last = Interlocked.Read(ref _lastMessageReceivedMs);
                if (IsReceiveIdle(last, Environment.TickCount64, ReceiveIdleTimeoutMs))
                {
                    LogService.Error($"No message from Position Server for more than {ReceiveIdleTimeoutMs / 1000} seconds, connection considered lost.");
                    // Stop the loops of this connection first so the receive loop does not report it again
                    connectionCts.Cancel();
                    SignalDisconnected("Connection timed out");
                    return;
                }

                if (IsConnected)
                {
                    await SendJsonAsync(new MsgBase("ping"));
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Exception in Position Server PingLoop", ex);
        }
    }
}
