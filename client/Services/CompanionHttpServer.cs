using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace XuruVoipClient.Services;

/// <summary>A fully received Companion API request.</summary>
public sealed class CompanionRequest
{
    private readonly Dictionary<string, string> _headers;

    public CompanionRequest(string method, string path, Dictionary<string, string> headers, string body)
    {
        Method = method;
        Path = path;
        _headers = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        Body = body;
    }

    public string Method { get; }
    public string Path { get; }
    public string Body { get; }

    /// <summary>True when the caller connected from the same machine.</summary>
    public bool IsLoopbackCaller { get; set; }

    public IReadOnlyDictionary<string, string> Headers => _headers;

    public string? GetHeader(string name) => _headers.TryGetValue(name, out var value) ? value : null;
}

/// <summary>A Companion API response.</summary>
public sealed class CompanionResponse
{
    public CompanionResponse(int statusCode, string contentType, byte[] body)
    {
        StatusCode = statusCode;
        ContentType = contentType;
        Body = body;
    }

    public int StatusCode { get; }
    public string ContentType { get; }
    public byte[] Body { get; }

    /// <summary>Value of the Allow header, sent with 405 responses.</summary>
    public string? Allow { get; init; }

    public static CompanionResponse Json(int statusCode, string json) =>
        new(statusCode, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));

    public static CompanionResponse Html(string html) =>
        new(200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));

    public static CompanionResponse Error(int statusCode, string message) =>
        Json(statusCode, System.Text.Json.JsonSerializer.Serialize(new { error = message }));
}

/// <summary>
/// Minimal HTTP/1.1 server for the Companion API. Each connection carries a single request.
/// Applies the request validation rules of doc/protocol.md section 4.2 before calling the handler.
/// </summary>
public sealed class CompanionHttpServer : IDisposable
{
    public const int MaxHeaderBytes = 8 * 1024;
    public const int MaxBodyBytes = 16 * 1024;
    public const int DefaultMaxConnections = 16;

    private const int MaxDrainBytes = 64 * 1024;
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromMilliseconds(500);

    private static readonly HashSet<string> SingletonHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Origin", "Content-Length", "Content-Type", "Transfer-Encoding",
        CompanionSecurity.ClientHeader, CompanionSecurity.TokenHeader
    };

    private readonly Func<CompanionRequest, Task<CompanionResponse>> _handler;
    private readonly Func<string?> _tokenProvider;
    private readonly SemaphoreSlim _slots;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public CompanionHttpServer(Func<CompanionRequest, Task<CompanionResponse>> handler, Func<string?> tokenProvider, int maxConnections = DefaultMaxConnections)
    {
        _handler = handler;
        _tokenProvider = tokenProvider;
        _slots = new SemaphoreSlim(maxConnections, maxConnections);
    }

    /// <summary>Time allowed for the whole request (headers and body) to arrive.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Time allowed to write the response.</summary>
    public TimeSpan WriteTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Decides whether a remote end point is on the same machine. Replaceable for tests.</summary>
    public Func<EndPoint?, bool> CallerIsLoopback { get; set; } = CompanionSecurity.IsLoopbackEndPoint;

    /// <summary>Port actually bound, valid while running.</summary>
    public int Port { get; private set; }

    public bool IsRunning => _listener != null;

    /// <summary>Binds and starts accepting connections. Throws when the bind fails.</summary>
    public void Start(IPAddress address, int port)
    {
        if (_listener != null)
        {
            throw new InvalidOperationException("Server already started.");
        }

        var listener = new TcpListener(address, port);
        listener.Start();

        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var cts = new CancellationTokenSource();
        _cts = cts;
        _ = Task.Run(() => AcceptLoopAsync(listener, cts.Token));
    }

    public void Stop()
    {
        var cts = _cts;
        var listener = _listener;
        _cts = null;
        _listener = null;
        try { cts?.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }
        cts?.Dispose();
    }

    public void Dispose() => Stop();

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) break;
                LogService.Error("Error in Companion API accept loop", ex);
                continue;
            }

            if (_slots.Wait(0))
            {
                _ = Task.Run(() => HandleClientAsync(client, ct));
            }
            else
            {
                _ = Task.Run(() => RejectBusyAsync(client));
            }
        }
    }

    private async Task RejectBusyAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                await WriteResponseAsync(stream, CompanionResponse.Error(503, "Too many connections"), CancellationToken.None);
                await DrainAndCloseAsync(client, stream, halfClose: true);
            }
            catch
            {
                // Client already gone
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverCt)
    {
        try
        {
            using (client)
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                bool isLoopback = CallerIsLoopback(client.Client.RemoteEndPoint);

                ReadOutcome outcome;
                using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt))
                {
                    readCts.CancelAfter(RequestTimeout);
                    try
                    {
                        outcome = await ReadRequestAsync(stream, readCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // Request not received in time, or server stopping: close without answering
                        return;
                    }
                    catch (IOException)
                    {
                        return;
                    }
                }

                if (outcome.Request == null)
                {
                    if (outcome.Error != null)
                    {
                        await WriteResponseAsync(stream, outcome.Error, CancellationToken.None);
                        await DrainAndCloseAsync(client, stream, halfClose: true);
                    }
                    return;
                }

                var request = outcome.Request;
                request.IsLoopbackCaller = isLoopback;

                CompanionResponse response = Validate(request, _tokenProvider()) ?? await InvokeHandlerAsync(request);
                await WriteResponseAsync(stream, response, CancellationToken.None);
                await DrainAndCloseAsync(client, stream, halfClose: false);
            }
        }
        catch (Exception ex) when (ex is IOException || ex is OperationCanceledException || ex is ObjectDisposedException || ex is SocketException)
        {
            // Connection dropped or server stopping
        }
        catch (Exception ex)
        {
            LogService.Error("Error handling companion request", ex);
        }
        finally
        {
            try { _slots.Release(); } catch { }
        }
    }

    private async Task<CompanionResponse> InvokeHandlerAsync(CompanionRequest request)
    {
        try
        {
            return await _handler(request);
        }
        catch (Exception ex)
        {
            LogService.Error("Error processing companion request", ex);
            return CompanionResponse.Error(500, "Internal server error");
        }
    }

    private async Task WriteResponseAsync(Stream stream, CompanionResponse response, CancellationToken ct)
    {
        using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        writeCts.CancelAfter(WriteTimeout);
        byte[] bytes = SerializeResponse(response);
        await stream.WriteAsync(bytes, writeCts.Token);
        await stream.FlushAsync(writeCts.Token);
    }

    /// <summary>
    /// Discards pending input for a short time before the connection is closed, so the client can read the
    /// whole response. With <paramref name="halfClose"/> the send side is shut down first, which tells a client
    /// still sending its request that the (error) response is complete. It is only used for small error
    /// responses: shutting down the send side right after a large write left the end of the response unsent
    /// on Windows loopback until the connection was reset.
    /// </summary>
    private static async Task DrainAndCloseAsync(TcpClient client, Stream stream, bool halfClose)
    {
        try
        {
            if (halfClose)
            {
                client.Client.Shutdown(SocketShutdown.Send);
            }

            // Cancelling a pending socket read aborts the connection on Windows, which discards response bytes
            // still queued for sending. Wait for the read with a deadline instead of cancelling it; the socket
            // is closed normally afterwards, which completes any read left pending.
            var deadline = Task.Delay(DrainTimeout);
            byte[] buffer = new byte[4096];
            int total = 0;
            while (total < MaxDrainBytes)
            {
                var readTask = stream.ReadAsync(buffer, 0, buffer.Length);
                if (await Task.WhenAny(readTask, deadline) != readTask) break;
                int read = await readTask;
                if (read == 0) break;
                total += read;
            }
        }
        catch
        {
            // Best effort
        }
    }

    internal static byte[] SerializeResponse(CompanionResponse response)
    {
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(response.StatusCode.ToString(CultureInfo.InvariantCulture)).Append(' ')
          .Append(ReasonPhrase(response.StatusCode)).Append("\r\n");
        sb.Append("Server: XuruVoip\r\n");
        sb.Append("Content-Type: ").Append(response.ContentType).Append("\r\n");
        sb.Append("Content-Length: ").Append(response.Body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\n");
        sb.Append("Referrer-Policy: no-referrer\r\n");
        if (response.Allow != null)
        {
            sb.Append("Allow: ").Append(response.Allow).Append("\r\n");
        }
        sb.Append("Connection: close\r\n\r\n");

        byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
        byte[] all = new byte[head.Length + response.Body.Length];
        Buffer.BlockCopy(head, 0, all, 0, head.Length);
        Buffer.BlockCopy(response.Body, 0, all, head.Length, response.Body.Length);
        return all;
    }

    private static string ReasonPhrase(int statusCode) => statusCode switch
    {
        200 => "OK",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        413 => "Content Too Large",
        415 => "Unsupported Media Type",
        431 => "Request Header Fields Too Large",
        500 => "Internal Server Error",
        503 => "Service Unavailable",
        _ => "Unknown"
    };

    /// <summary>Allowed method for each route; null when the route does not exist.</summary>
    internal static string? AllowedMethod(string path) => path switch
    {
        "/" => "GET",
        "/api/status" => "GET",
        "/api/action" => "POST",
        _ => null
    };

    /// <summary>
    /// Applies the request validation rules. Returns an error response, or null when the request may
    /// be passed to the handler.
    /// </summary>
    public static CompanionResponse? Validate(CompanionRequest request, string? expectedToken)
    {
        string? host = request.GetHeader("Host");
        if (!CompanionSecurity.IsValidHost(host))
        {
            return CompanionResponse.Error(403, "Forbidden host");
        }
        if (!CompanionSecurity.IsValidOrigin(request.GetHeader("Origin"), host))
        {
            return CompanionResponse.Error(403, "Forbidden origin");
        }
        if (request.Method == "OPTIONS")
        {
            return CompanionResponse.Error(405, "Method not allowed");
        }

        string? allowed = AllowedMethod(request.Path);
        if (allowed == null)
        {
            return CompanionResponse.Error(404, "Not found");
        }
        if (request.Method != allowed)
        {
            return new CompanionResponse(405, "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"error\":\"Method not allowed\"}"))
            {
                Allow = allowed
            };
        }

        if (request.Path.StartsWith("/api/", StringComparison.Ordinal))
        {
            if (!CompanionSecurity.IsAuthorized(
                    request.GetHeader(CompanionSecurity.ClientHeader),
                    request.GetHeader(CompanionSecurity.TokenHeader),
                    expectedToken,
                    request.IsLoopbackCaller))
            {
                return CompanionResponse.Error(401, "Unauthorized");
            }
            if (request.Method == "POST" && !CompanionSecurity.IsJsonContentType(request.GetHeader("Content-Type")))
            {
                return CompanionResponse.Error(415, "Content-Type must be application/json");
            }
        }

        return null;
    }

    internal readonly struct ReadOutcome
    {
        public ReadOutcome(CompanionRequest? request, CompanionResponse? error)
        {
            Request = request;
            Error = error;
        }

        public CompanionRequest? Request { get; }

        /// <summary>Error to send. Both properties are null when the connection closed early.</summary>
        public CompanionResponse? Error { get; }

        public static ReadOutcome Closed => new(null, null);
        public static ReadOutcome Fail(int status, string message) => new(null, CompanionResponse.Error(status, message));
    }

    /// <summary>
    /// Reads one request as raw bytes, then decodes the header block and the body once each.
    /// </summary>
    internal static async Task<ReadOutcome> ReadRequestAsync(Stream stream, CancellationToken ct)
    {
        const int headerCapacity = MaxHeaderBytes + 4;
        byte[] buffer = new byte[headerCapacity];
        int filled = 0;
        int headerEnd = -1;

        while (headerEnd < 0)
        {
            if (filled >= headerCapacity)
            {
                return ReadOutcome.Fail(431, "Request headers too large");
            }
            int read = await stream.ReadAsync(buffer.AsMemory(filled, headerCapacity - filled), ct);
            if (read == 0)
            {
                return ReadOutcome.Closed;
            }
            int searchFrom = Math.Max(0, filled - 3);
            filled += read;
            headerEnd = IndexOfHeaderTerminator(buffer, searchFrom, filled);
        }

        if (headerEnd > MaxHeaderBytes)
        {
            return ReadOutcome.Fail(431, "Request headers too large");
        }

        string headerText = Encoding.Latin1.GetString(buffer, 0, headerEnd);
        string[] lines = headerText.Split("\r\n");

        string[] requestLine = lines[0].Split(' ');
        if (requestLine.Length != 3 || !requestLine[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            return ReadOutcome.Fail(400, "Malformed request line");
        }
        string method = requestLine[0];
        string target = requestLine[1];
        if (method.Length == 0 || !target.StartsWith('/'))
        {
            return ReadOutcome.Fail(400, "Malformed request line");
        }
        int queryIndex = target.IndexOf('?');
        string path = queryIndex >= 0 ? target.Substring(0, queryIndex) : target;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Length == 0 || line[0] == ' ' || line[0] == '\t')
            {
                return ReadOutcome.Fail(400, "Malformed header");
            }
            int colon = line.IndexOf(':');
            if (colon <= 0)
            {
                return ReadOutcome.Fail(400, "Malformed header");
            }
            string name = line.Substring(0, colon);
            if (name.Contains(' ') || name.Contains('\t'))
            {
                return ReadOutcome.Fail(400, "Malformed header");
            }
            string value = line.Substring(colon + 1).Trim(' ', '\t');
            if (headers.TryGetValue(name, out var existing))
            {
                if (SingletonHeaders.Contains(name))
                {
                    return ReadOutcome.Fail(400, "Duplicate header");
                }
                headers[name] = existing + ", " + value;
            }
            else
            {
                headers[name] = value;
            }
        }

        if (headers.ContainsKey("Transfer-Encoding"))
        {
            return ReadOutcome.Fail(400, "Transfer-Encoding is not supported");
        }

        int contentLength = 0;
        if (headers.TryGetValue("Content-Length", out var lengthText))
        {
            if (lengthText.Length == 0 || lengthText.Length > 10)
            {
                return ReadOutcome.Fail(lengthText.Length > 10 && IsDigits(lengthText) ? 413 : 400, "Invalid Content-Length");
            }
            if (!IsDigits(lengthText) || !long.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out long declared))
            {
                return ReadOutcome.Fail(400, "Invalid Content-Length");
            }
            if (declared > MaxBodyBytes)
            {
                return ReadOutcome.Fail(413, "Request body too large");
            }
            contentLength = (int)declared;
        }

        byte[] body = new byte[contentLength];
        int bodyStart = headerEnd + 4;
        int already = Math.Min(filled - bodyStart, contentLength);
        if (already > 0)
        {
            Buffer.BlockCopy(buffer, bodyStart, body, 0, already);
        }
        int received = Math.Max(already, 0);
        while (received < contentLength)
        {
            int read = await stream.ReadAsync(body.AsMemory(received, contentLength - received), ct);
            if (read == 0)
            {
                return ReadOutcome.Closed;
            }
            received += read;
        }

        string bodyText = contentLength > 0 ? Encoding.UTF8.GetString(body) : "";
        return new ReadOutcome(new CompanionRequest(method, path, headers, bodyText), null);
    }

    private static bool IsDigits(string value)
    {
        foreach (char c in value)
        {
            if (c < '0' || c > '9') return false;
        }
        return value.Length > 0;
    }

    private static int IndexOfHeaderTerminator(byte[] buffer, int from, int to)
    {
        for (int i = from; i + 3 < to; i++)
        {
            if (buffer[i] == '\r' && buffer[i + 1] == '\n' && buffer[i + 2] == '\r' && buffer[i + 3] == '\n')
            {
                return i;
            }
        }
        return -1;
    }
}
