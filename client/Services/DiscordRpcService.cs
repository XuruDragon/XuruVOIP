using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;

namespace XuruVoipClient.Services;

/// <summary>
/// A zero-dependency Discord Rich Presence (RPC) client using Windows named pipes.
/// </summary>
public class DiscordRpcService : IDisposable
{
    private const string ClientId = "1380922880024227911";
    private const string PipeName = "discord-ipc-0";

    /// <summary>Discord IPC opcodes.</summary>
    private const int OpHandshake = 0;
    private const int OpFrame = 1;
    private const int OpClose = 2;

    private const int MaxFrameLength = 65536;

    private NamedPipeClientStream? _pipeStream;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _lock = new();
    /// <summary>Guards <see cref="_pipeStream"/>: every write and every disposal of the pipe happens under this lock.</summary>
    private readonly object _pipeLock = new();
    private volatile bool _isConnected;
    private long _startTimestamp;
    private bool _enabled = true;
    private bool _disposed;

    private string? _currentState;
    private string? _currentDetails;

    public bool Enabled
    {
        get
        {
            lock (_lock) return _enabled;
        }
        set
        {
            lock (_lock)
            {
                if (_enabled == value) return;
                _enabled = value;
            }
            if (!value)
            {
                ClosePipe(null);
            }
        }
    }

    public void Start()
    {
        _startTimestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var token = _cts.Token;
        Task.Run(() => ConnectionLoop(token));
    }

    public void UpdatePresence(string? details, string? state)
    {
        lock (_lock)
        {
            _currentDetails = details;
            _currentState = state;
            if (!_enabled) return;
        }

        if (_isConnected)
        {
            SendPresence();
        }
    }

    private bool IsPipeConnected()
    {
        lock (_pipeLock)
        {
            return _isConnected && _pipeStream != null && _pipeStream.IsConnected;
        }
    }

    private async Task ConnectionLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                bool isEnabled;
                lock (_lock)
                {
                    isEnabled = _enabled;
                }

                if (isEnabled)
                {
                    if (!IsPipeConnected())
                    {
                        await TryConnectAsync(token);
                    }
                }
                else
                {
                    ClosePipe(null);
                }

                await Task.Delay(5000, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogService.Error("Discord RPC connection loop error", ex);
                ClosePipe(null);

                try
                {
                    await Task.Delay(5000, token);
                }
                catch
                {
                    break;
                }
            }
        }
    }

    private async Task TryConnectAsync(CancellationToken token)
    {
        ClosePipe(null);

        // Try to connect to any active Discord IPC pipe index (0 to 9)
        for (int i = 0; i < 10; i++)
        {
            var stream = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await stream.ConnectAsync(500, token); // 500ms timeout per pipe attempt
                lock (_pipeLock)
                {
                    _pipeStream = stream;
                }

                if (!SendHandshake())
                {
                    ClosePipe(stream);
                    continue;
                }

                using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                handshakeCts.CancelAfter(TimeSpan.FromSeconds(5));
                var (opcode, response) = await ReadFrameAsync(stream, handshakeCts.Token);
                if (response != null && response.Length > 0 && opcode != OpClose)
                {
                    _isConnected = true;
                    LogService.Info($"Discord RPC connected on pipe discord-ipc-{i}.");
                    _ = Task.Run(() => ReadLoopAsync(stream, token));
                    SendPresence();
                    return; // Successfully connected and authenticated
                }

                if (response != null && opcode == OpClose)
                {
                    LogService.Error($"Discord RPC handshake rejected: {Truncate(Encoding.UTF8.GetString(response))}");
                }
                ClosePipe(stream);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                ClosePipe(stream);
                stream.Dispose();
                throw;
            }
            catch
            {
                // Discord is usually just not running on this pipe index: clean up and try the next one.
                ClosePipe(stream);
                stream.Dispose();
            }
        }
    }

    /// <summary>
    /// Continuously reads (and discards) Discord replies so the pipe buffer never fills up,
    /// logging error events and closing the connection when the pipe breaks.
    /// </summary>
    private async Task ReadLoopAsync(NamedPipeClientStream stream, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var (opcode, payload) = await ReadFrameAsync(stream, token);
                if (payload == null)
                {
                    break;
                }

                string json = Encoding.UTF8.GetString(payload);
                if (opcode == OpClose)
                {
                    LogService.Info($"Discord RPC closed the connection: {Truncate(json)}");
                    break;
                }

                if (json.Contains("\"evt\":\"ERROR\"", StringComparison.Ordinal))
                {
                    LogService.Error($"Discord RPC returned an error: {Truncate(json)}");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogService.Info($"Discord RPC pipe read stopped: {ex.Message}");
        }
        finally
        {
            ClosePipe(stream);
        }
    }

    private bool SendHandshake()
    {
        var payload = JsonSerializer.Serialize(new
        {
            v = 1,
            client_id = ClientId
        });

        return WriteFrame(OpHandshake, payload);
    }

    private void SendPresence()
    {
        string? details;
        string? state;
        lock (_lock)
        {
            details = _currentDetails;
            state = _currentState;
        }

        var activityPayload = new
        {
            cmd = "SET_ACTIVITY",
            args = new
            {
                pid = Environment.ProcessId,
                activity = new
                {
                    state = state ?? "Idle",
                    details = details ?? "Disconnected",
                    timestamps = new
                    {
                        start = _startTimestamp
                    },
                    assets = new
                    {
                        large_image = "logo",
                        large_text = "XuruVOIP Suite"
                    }
                }
            },
            nonce = Guid.NewGuid().ToString()
        };

        var payload = JsonSerializer.Serialize(activityPayload);
        WriteFrame(OpFrame, payload);
    }

    private bool WriteFrame(int opcode, string json)
    {
        byte[] jsonBytes = Encoding.UTF8.GetBytes(json);
        byte[] frame = new byte[8 + jsonBytes.Length];
        BitConverter.TryWriteBytes(frame.AsSpan(0, 4), opcode);
        BitConverter.TryWriteBytes(frame.AsSpan(4, 4), jsonBytes.Length);
        jsonBytes.CopyTo(frame, 8);

        lock (_pipeLock)
        {
            try
            {
                if (_pipeStream == null || !_pipeStream.IsConnected) return false;

                _pipeStream.Write(frame, 0, frame.Length);
                _pipeStream.Flush();
                return true;
            }
            catch (Exception ex)
            {
                LogService.Info($"Discord RPC write failed: {ex.Message}");
                _isConnected = false;
                _pipeStream?.Dispose();
                _pipeStream = null;
                return false;
            }
        }
    }

    /// <summary>Reads one IPC frame. Returns a null payload when the pipe was closed or the frame is invalid.</summary>
    private static async Task<(int Opcode, byte[]? Payload)> ReadFrameAsync(Stream stream, CancellationToken token)
    {
        byte[] header = new byte[8];
        try
        {
            await stream.ReadExactlyAsync(header, token);
        }
        catch (EndOfStreamException)
        {
            return (0, null);
        }

        int opcode = BitConverter.ToInt32(header, 0);
        int len = BitConverter.ToInt32(header, 4);
        if (len < 0 || len > MaxFrameLength) return (opcode, null);

        byte[] payload = new byte[len];
        try
        {
            await stream.ReadExactlyAsync(payload, token);
        }
        catch (EndOfStreamException)
        {
            return (opcode, null);
        }
        return (opcode, payload);
    }

    /// <summary>Closes the current pipe. When <paramref name="expected"/> is set, only closes it if it is still the active pipe.</summary>
    private void ClosePipe(NamedPipeClientStream? expected)
    {
        lock (_pipeLock)
        {
            if (expected != null && !ReferenceEquals(_pipeStream, expected)) return;
            _isConnected = false;
            _pipeStream?.Dispose();
            _pipeStream = null;
        }
    }

    private static string Truncate(string text) => text.Length <= 300 ? text : text.Substring(0, 300) + "...";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        ClosePipe(null);
        GC.SuppressFinalize(this);
    }
}
