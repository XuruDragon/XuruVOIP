using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace XuruVoipClient.Services;

public class ProximityMetadata
{
    public bool SpatialEnabled { get; set; }
    public float Distance { get; set; }
    public float MaxRange { get; set; }
    public float SpeakerX { get; set; }
    public float SpeakerY { get; set; }
    public float SpeakerZ { get; set; }
}

/// <summary>
/// Manages the UDP connection to the audio server (port 8889), protocol v2 (see doc/protocol.md section 2).
/// Sends Register (0x10) once per second as handshake and keepalive, sends audio frames (0x01),
/// and receives relayed audio (0x02) whose sender sid is resolved through <see cref="Sessions"/>.
/// </summary>
public class AudioUdpService : IAsyncDisposable
{
    private UdpClient? _udpClient;
    private CancellationTokenSource? _cts;
    private Task? _receiveTask;
    private Task? _registrationTask;
    private TaskCompletionSource<bool>? _connectTcs;
    private IPEndPoint? _serverEndpoint;
    private ushort _sid;
    private string _audioTicket = "";
    private volatile bool _isAuthenticated = false;
    private int _sequenceNumber = 0;

    /// <summary>
    /// Fired when an audio packet is received: (senderName, audioType, opusData, metadata, sequenceNumber)
    /// </summary>
    public event Action<string, byte, byte[], ProximityMetadata?, ushort>? AudioPacketReceived;
    public event Action? Connected;
    public event Action<string>? Disconnected;

    /// <summary>
    /// Fired when the server rejects the Register packet (0x12). The UDP channel is already stopped.
    /// Reasons 1 and 3 require a new ticket (reconnect the position channel); reason 2 is a version error.
    /// </summary>
    public event Action<RegisterReject>? RegisterRejected;

    /// <summary>Session ID to player name map used to resolve relayed audio senders.</summary>
    public PlayerSessionMap Sessions { get; set; } = new();

    /// <summary>Last register reject received during the current connection attempt or session.</summary>
    public RegisterReject? LastReject { get; private set; }

    public bool IsConnected => _udpClient != null && _isAuthenticated;

    /// <summary>Registered server endpoint. Datagrams from any other endpoint are dropped.</summary>
    internal IPEndPoint? ServerEndpoint
    {
        get => _serverEndpoint;
        set => _serverEndpoint = value;
    }

    public async Task<bool> ConnectAsync(string serverAddress, int audioPort, ushort sid, string audioTicket)
    {
        LogService.Info($"Initiating UDP connection to Audio Server with sid {sid}...");
        Disconnect();

        _sid = sid;
        _audioTicket = audioTicket;
        LastReject = null;
        _cts = new CancellationTokenSource();
        _connectTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            string host = serverAddress.Trim();
            if (host.Contains("://"))
            {
                host = new Uri(host).Host;
            }

            IPAddress[] addresses = await Dns.GetHostAddressesAsync(host, _cts.Token);
            if (addresses.Length == 0)
            {
                throw new Exception($"Could not resolve host: {host}");
            }

            // Prefer IPv4 for local/LAN gaming setups if available
            IPAddress? targetAddress = null;
            foreach (var addr in addresses)
            {
                if (addr.AddressFamily == AddressFamily.InterNetwork)
                {
                    targetAddress = addr;
                    break;
                }
            }
            targetAddress ??= addresses[0];

            _serverEndpoint = new IPEndPoint(targetAddress, audioPort);
            LogService.Info($"Audio Server resolved to: {_serverEndpoint}");

            // Create UdpClient bound to ephemeral local port (port 0)
            _udpClient = new UdpClient(0, targetAddress.AddressFamily);

            // Start receive loop
            _receiveTask = ReceiveLoopAsync(_cts.Token);

            // Start periodic registration loop
            _registrationTask = RegistrationLoopAsync(_cts.Token);

            // Wait for handshake completion with 5-second timeout
            using var delayCts = new CancellationTokenSource(5000);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, delayCts.Token);
            var connectTcs = _connectTcs;

            // Handle cancellation or timeout
            using var registration = linkedCts.Token.Register(() => connectTcs.TrySetResult(false));

            bool success = await connectTcs.Task;
            if (success && _isAuthenticated)
            {
                LogService.Info("Successfully authenticated and bound UDP port with Audio Server.");
                Connected?.Invoke();
                return true;
            }

            var reject = LastReject;
            Disconnect();
            if (reject.HasValue)
            {
                LogService.Error($"UDP Audio Server rejected registration (reason {reject.Value.Reason}, accepted protocol {reject.Value.MinProtocol} to {reject.Value.MaxProtocol}).");
                RegisterRejected?.Invoke(reject.Value);
            }
            else
            {
                LogService.Error("Failed to authenticate with UDP Audio Server (handshake timeout).");
                Disconnected?.Invoke("UDP handshake timeout or rejected");
            }
            return false;
        }
        catch (Exception ex)
        {
            LogService.Error("Exception during UDP connection setup", ex);
            Disconnect();
            Disconnected?.Invoke(ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Sends an Opus-encoded audio frame.
    /// Packet format: [0x01] [seq u16 LE] [audio_type u8] [opus payload]
    /// </summary>
    public async Task SendAudioFrameAsync(byte audioType, byte[] opusData)
    {
        var client = _udpClient;
        var endpoint = _serverEndpoint;
        if (client == null || endpoint == null || !_isAuthenticated) return;

        try
        {
            ushort seq = (ushort)(Interlocked.Increment(ref _sequenceNumber) & 0xFFFF);
            byte[] packet = UdpProtocol.BuildAudio(seq, audioType, opusData);
            await client.SendAsync(packet, packet.Length, endpoint);
        }
        catch (Exception ex)
        {
            if (_udpClient == null || client != _udpClient) return; // Ignore if disconnecting/disposed
            LogService.Error("Error sending audio frame over UDP", ex);
        }
    }

    private async Task RegistrationLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await SendRegistrationPacketAsync();
                await Task.Delay(1000, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Error in UDP registration/keep-alive loop", ex);
        }
    }

    private async Task SendRegistrationPacketAsync()
    {
        var client = _udpClient;
        var endpoint = _serverEndpoint;
        if (client == null || endpoint == null) return;

        try
        {
            byte[] packet = UdpProtocol.BuildRegister((byte)Protocol.Version, _sid, _audioTicket);
            await client.SendAsync(packet, packet.Length, endpoint);
        }
        catch (Exception ex)
        {
            if (_udpClient == null || client != _udpClient) return; // Ignore if disconnecting/disposed
            LogService.Error("Failed to send UDP registration/keep-alive packet", ex);
        }
    }

    /// <summary>
    /// Processes one received datagram. Datagrams that do not come from the registered server endpoint,
    /// unknown packet types and malformed packets are dropped.
    /// </summary>
    internal void HandleDatagram(byte[] data, IPEndPoint remote)
    {
        if (data.Length == 0) return;
        if (!UdpProtocol.IsSameEndpoint(remote, _serverEndpoint)) return;

        switch (data[0])
        {
            case UdpProtocol.TypeRegisterAck:
                if (!_isAuthenticated)
                {
                    _isAuthenticated = true;
                    _connectTcs?.TrySetResult(true);
                }
                break;

            case UdpProtocol.TypeRegisterReject:
                if (UdpProtocol.TryParseRegisterReject(data, out var reject))
                {
                    HandleRegisterReject(reject);
                }
                break;

            case UdpProtocol.TypeRelayedAudio:
                if (UdpProtocol.TryParseRelayedAudio(data, Sessions, out var packet) && packet != null)
                {
                    AudioPacketReceived?.Invoke(packet.SenderName, packet.AudioType, packet.Opus, packet.Metadata, packet.Sequence);
                }
                break;
        }
    }

    private void HandleRegisterReject(RegisterReject reject)
    {
        LastReject = reject;
        if (!_isAuthenticated)
        {
            // Handshake in progress: ConnectAsync reports the reject
            _connectTcs?.TrySetResult(false);
            return;
        }

        LogService.Error($"UDP Audio Server rejected keepalive registration (reason {reject.Reason}). Stopping audio channel.");
        Disconnect();
        RegisterRejected?.Invoke(reject);
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var client = _udpClient;
            if (client == null) break;

            try
            {
                var result = await client.ReceiveAsync(ct);
                HandleDatagram(result.Buffer, result.RemoteEndPoint);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested || client != _udpClient)
                {
                    break;
                }

                // If socket was disposed or closed, it might throw ObjectDisposedException or InvalidOperationException
                if (ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                    break;
                }

                LogService.Error("Error in UDP receive loop", ex);
                try
                {
                    await Task.Delay(100, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    public void Disconnect()
    {
        if (_udpClient != null)
        {
            LogService.Info("Disconnecting UDP Audio client...");
        }
        _isAuthenticated = false;
        _connectTcs?.TrySetResult(false);
        _cts?.Cancel();
        _udpClient?.Dispose();
        _udpClient = null;
    }

    public async ValueTask DisposeAsync()
    {
        Disconnect();
        if (_receiveTask != null)
        {
            try { await _receiveTask; } catch { }
        }
        if (_registrationTask != null)
        {
            try { await _registrationTask; } catch { }
        }
    }

    /// <summary>Builds the diagnostics ping payload: [seq u8] [ticks i64 LE] (9 bytes).</summary>
    internal static byte[] BuildPingPayload(byte seq, long ticks)
    {
        var payload = new byte[9];
        payload[0] = seq;
        BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(1), ticks);
        return payload;
    }

    public static async Task<(double rtt, double jitter, double loss)> PingUdpPortAsync(string serverAddress, int port, int pingCount = 10, int timeoutMs = 500)
    {
        try
        {
            string host = serverAddress.Trim();
            if (host.Contains("://"))
            {
                host = new Uri(host).Host;
            }

            IPAddress[] addresses = await Dns.GetHostAddressesAsync(host);
            if (addresses.Length == 0)
            {
                return (0, 0, 100.0);
            }

            IPAddress? targetAddress = null;
            foreach (var addr in addresses)
            {
                if (addr.AddressFamily == AddressFamily.InterNetwork)
                {
                    targetAddress = addr;
                    break;
                }
            }
            targetAddress ??= addresses[0];
            var ep = new IPEndPoint(targetAddress, port);

            using var udp = new UdpClient(targetAddress.AddressFamily);
            udp.Client.SendTimeout = timeoutMs;

            System.Collections.Generic.List<double> rtts = new();
            int lost = 0;

            for (int i = 0; i < pingCount; i++)
            {
                byte[] payload = BuildPingPayload((byte)i, DateTime.UtcNow.Ticks);
                byte[] packet = UdpProtocol.BuildPing(payload);
                bool answered = false;

                // A cancellable receive guarantees that a timed-out read does not stay pending
                // and consume the reply of the next ping.
                using var timeoutCts = new CancellationTokenSource(timeoutMs);
                try
                {
                    long start = Stopwatch.GetTimestamp();
                    await udp.SendAsync(packet, packet.Length, ep);

                    while (!answered)
                    {
                        var result = await udp.ReceiveAsync(timeoutCts.Token);

                        // Late replies to earlier pings and foreign datagrams are skipped
                        if (UdpProtocol.IsSameEndpoint(result.RemoteEndPoint, ep) &&
                            UdpProtocol.IsPongFor(result.Buffer, payload))
                        {
                            rtts.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                            answered = true;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // Timed out
                }
                catch (SocketException)
                {
                    // Port unreachable or network error
                }

                if (!answered)
                {
                    lost++;
                }

                await Task.Delay(20); // Interval between pings
            }

            double avgRtt = 0;
            double jitter = 0;
            double lossPct = (double)lost / pingCount * 100.0;

            if (rtts.Count > 0)
            {
                double sum = 0;
                foreach (var r in rtts) sum += r;
                avgRtt = sum / rtts.Count;

                if (rtts.Count > 1)
                {
                    double jitterSum = 0;
                    for (int i = 0; i < rtts.Count - 1; i++)
                    {
                        jitterSum += Math.Abs(rtts[i + 1] - rtts[i]);
                    }
                    jitter = jitterSum / (rtts.Count - 1);
                }
            }

            return (avgRtt, jitter, lossPct);
        }
        catch (Exception ex)
        {
            LogService.Error($"Diagnostics ping to {serverAddress}:{port} failed", ex);
            return (0, 0, 100.0);
        }
    }
}
