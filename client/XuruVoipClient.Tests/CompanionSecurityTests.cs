using Xunit;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

[Collection(NetworkTestCollection.Name)]
public class CompanionSecurityTests
{
    private const string Token = "test-token-0123456789abcdefghijklmnopqrstuv";

    // ---------- Host / Origin ----------

    [Theory]
    [InlineData("localhost")]
    [InlineData("LocalHost")]
    [InlineData("localhost:8891")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1:8891")]
    [InlineData("[::1]")]
    [InlineData("[::1]:8891")]
    [InlineData("192.168.1.10")]
    [InlineData("192.168.1.10:8891")]
    public void IsValidHost_ShouldAcceptLocalhostAndIpLiterals(string host)
    {
        Assert.True(CompanionSecurity.IsValidHost(host));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("evil.example")]
    [InlineData("evil.example:8891")]
    [InlineData("localhost.evil.example")]
    [InlineData("127.0.0.1.evil.example")]
    [InlineData("127.0.0.1:0")]
    [InlineData("127.0.0.1:65536")]
    [InlineData("127.0.0.1:")]
    [InlineData("127.0.0.1:88a")]
    [InlineData("127.1")]
    [InlineData("0x7f.0.0.1")]
    [InlineData("256.0.0.1")]
    [InlineData("1.2.3.4.5")]
    [InlineData("::1")]
    [InlineData("[::1")]
    [InlineData("[::1]x")]
    [InlineData("[evil.example]")]
    [InlineData("[127.0.0.1]")]
    public void IsValidHost_ShouldRejectNamesAndMalformedValues(string? host)
    {
        Assert.False(CompanionSecurity.IsValidHost(host));
    }

    [Theory]
    [InlineData(null, "localhost:8891", true)]
    [InlineData("http://localhost:8891", "localhost:8891", true)]
    [InlineData("http://192.168.1.10:8891", "192.168.1.10:8891", true)]
    [InlineData("http://[::1]:8891", "[::1]:8891", true)]
    [InlineData("https://localhost:8891", "localhost:8891", false)]
    [InlineData("http://localhost:9999", "localhost:8891", false)]
    [InlineData("http://evil.example", "localhost:8891", false)]
    [InlineData("null", "localhost:8891", false)]
    [InlineData("", "localhost:8891", false)]
    public void IsValidOrigin_ShouldRequireSameHostWhenPresent(string? origin, string host, bool expected)
    {
        Assert.Equal(expected, CompanionSecurity.IsValidOrigin(origin, host));
    }

    // ---------- Authentication ----------

    [Theory]
    [InlineData("streamdeck", null, true, true)]
    [InlineData("streamdeck", "wrong", true, true)]
    [InlineData(null, null, true, false)]
    [InlineData("", null, true, false)]
    [InlineData("  ", Token, true, false)]
    [InlineData("dashboard", Token, false, true)]
    [InlineData("dashboard", null, false, false)]
    [InlineData("dashboard", "", false, false)]
    [InlineData("dashboard", "wrong", false, false)]
    [InlineData(null, Token, false, false)]
    public void IsAuthorized_ShouldRequireClientHeaderAndTokenForNetworkCallers(string? client, string? token, bool loopback, bool expected)
    {
        Assert.Equal(expected, CompanionSecurity.IsAuthorized(client, token, Token, loopback));
    }

    [Fact]
    public void IsAuthorized_ShouldRejectNetworkCallerWhenNoTokenConfigured()
    {
        Assert.False(CompanionSecurity.IsAuthorized("dashboard", "", "", false));
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.5.6.7", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("192.168.1.10", false)]
    [InlineData("::ffff:192.168.1.10", false)]
    [InlineData("fe80::1", false)]
    public void IsLoopbackEndPoint_ShouldDetectSameMachineCallers(string address, bool expected)
    {
        Assert.Equal(expected, CompanionSecurity.IsLoopbackEndPoint(new IPEndPoint(IPAddress.Parse(address), 50000)));
    }

    [Fact]
    public void IsLoopbackEndPoint_ShouldRejectNull()
    {
        Assert.False(CompanionSecurity.IsLoopbackEndPoint(null));
    }

    [Theory]
    [InlineData("application/json", true)]
    [InlineData("Application/JSON", true)]
    [InlineData("application/json; charset=utf-8", true)]
    [InlineData("application/json;charset=UTF-8", true)]
    [InlineData("application/json; charset=\"utf-8\"", true)]
    [InlineData("application/json; charset=iso-8859-1", false)]
    [InlineData("text/plain", false)]
    [InlineData("application/x-www-form-urlencoded", false)]
    [InlineData("multipart/form-data", false)]
    [InlineData("application/jsonx", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsJsonContentType_ShouldOnlyAcceptJson(string? contentType, bool expected)
    {
        Assert.Equal(expected, CompanionSecurity.IsJsonContentType(contentType));
    }

    // ---------- Clamping ----------

    [Theory]
    [InlineData(50.0, 50.0)]
    [InlineData(-10.0, 0.0)]
    [InlineData(250.0, 100.0)]
    public void TryClampVolume_ShouldClampToValidRange(double input, double expected)
    {
        Assert.True(CompanionSecurity.TryClampVolume(input, out double clamped));
        Assert.Equal(expected, clamped);
    }

    [Theory]
    [InlineData(-30.0, -30.0)]
    [InlineData(-500.0, -60.0)]
    [InlineData(12.0, 0.0)]
    public void TryClampNoiseGateThreshold_ShouldClampToSliderRange(double input, double expected)
    {
        Assert.True(CompanionSecurity.TryClampNoiseGateThreshold(input, out double clamped));
        Assert.Equal(expected, clamped);
    }

    [Theory]
    [InlineData(0.5, 0.5)]
    [InlineData(-1.0, 0.0)]
    [InlineData(9.0, 1.0)]
    public void TryClampExertion_ShouldClampToUnitRange(double input, double expected)
    {
        Assert.True(CompanionSecurity.TryClampExertion(input, out double clamped));
        Assert.Equal(expected, clamped);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void TryClamp_ShouldRejectNonFiniteNumbers(double input)
    {
        Assert.False(CompanionSecurity.TryClampVolume(input, out _));
        Assert.False(CompanionSecurity.TryClampNoiseGateThreshold(input, out _));
        Assert.False(CompanionSecurity.TryClampExertion(input, out _));
    }

    // ---------- Token and configuration ----------

    [Fact]
    public void GenerateToken_ShouldBe256BitBase64UrlWithoutPadding()
    {
        string token = CompanionSecurity.GenerateToken();
        Assert.Matches(new Regex("^[A-Za-z0-9_-]{43}$"), token);

        string base64 = token.Replace('-', '+').Replace('_', '/') + "=";
        Assert.Equal(32, Convert.FromBase64String(base64).Length);

        Assert.NotEqual(token, CompanionSecurity.GenerateToken());
    }

    [Fact]
    public void TokensEqual_ShouldCompareExactly()
    {
        Assert.True(CompanionSecurity.TokensEqual("abc", "abc"));
        Assert.False(CompanionSecurity.TokensEqual("abc", "abd"));
        Assert.False(CompanionSecurity.TokensEqual("abc", "abcd"));
        Assert.False(CompanionSecurity.TokensEqual(null, "abc"));
        Assert.False(CompanionSecurity.TokensEqual("", ""));
    }

    [Fact]
    public void AppConfig_CompanionDefaults_ShouldBeLocalOnly()
    {
        var config = new AppConfig();
        Assert.False(config.CompanionAllowLan);
        Assert.Equal("", config.CompanionToken);
        Assert.Equal(8891, config.CompanionAppPort);
    }

    [Fact]
    public void ConfigService_Load_ShouldGenerateAndPersistCompanionToken()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
        string originalPath = ConfigService.ConfigPath;
        ConfigService.ConfigPath = tempFile;
        try
        {
            File.WriteAllText(tempFile, "{\"Username\": \"TestPlayer\"}");

            var first = new ConfigService();
            first.Load();
            string token = first.Config.CompanionToken;
            Assert.Matches(new Regex("^[A-Za-z0-9_-]{43}$"), token);
            Assert.False(first.Config.CompanionAllowLan);

            using (var doc = JsonDocument.Parse(File.ReadAllText(tempFile)))
            {
                // The token is persisted encrypted with DPAPI, never in clear text.
                string stored = doc.RootElement.GetProperty("CompanionToken").GetString() ?? "";
                Assert.StartsWith(ConfigService.ProtectedPrefix, stored);
                Assert.True(ConfigService.TryUnprotectSecret(stored, out string decrypted));
                Assert.Equal(token, decrypted);
            }

            var second = new ConfigService();
            second.Load();
            Assert.Equal(token, second.Config.CompanionToken);
        }
        finally
        {
            ConfigService.ConfigPath = originalPath;
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    // ---------- Request validation ----------

    private static CompanionRequest MakeRequest(string method, string path, bool loopback, params (string Name, string Value)[] headers)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers) dict[name] = value;
        return new CompanionRequest(method, path, dict, "") { IsLoopbackCaller = loopback };
    }

    [Fact]
    public void Validate_ShouldAllowDashboardPageWithoutClientHeader()
    {
        Assert.Null(CompanionHttpServer.Validate(MakeRequest("GET", "/", false, ("Host", "192.168.1.10:8891")), Token));
    }

    [Fact]
    public void Validate_ShouldRejectBadHostEvenForDashboardPage()
    {
        var response = CompanionHttpServer.Validate(MakeRequest("GET", "/", true, ("Host", "evil.example:8891")), Token);
        Assert.Equal(403, response?.StatusCode);
    }

    [Fact]
    public void Validate_ShouldRejectMissingHost()
    {
        var response = CompanionHttpServer.Validate(MakeRequest("GET", "/api/status", true, ("X-XuruVoip-Client", "streamdeck")), Token);
        Assert.Equal(403, response?.StatusCode);
    }

    [Fact]
    public void Validate_ShouldRejectCrossOrigin()
    {
        var response = CompanionHttpServer.Validate(MakeRequest("POST", "/api/action", true,
            ("Host", "127.0.0.1:8891"), ("Origin", "http://evil.example"),
            ("X-XuruVoip-Client", "streamdeck"), ("Content-Type", "application/json")), Token);
        Assert.Equal(403, response?.StatusCode);
    }

    [Fact]
    public void Validate_LoopbackCaller_ShouldOnlyNeedClientHeader()
    {
        Assert.Null(CompanionHttpServer.Validate(MakeRequest("GET", "/api/status", true,
            ("Host", "127.0.0.1:8891"), ("X-XuruVoip-Client", "streamdeck")), Token));

        var missing = CompanionHttpServer.Validate(MakeRequest("GET", "/api/status", true, ("Host", "127.0.0.1:8891")), Token);
        Assert.Equal(401, missing?.StatusCode);
    }

    [Fact]
    public void Validate_NetworkCaller_ShouldNeedClientHeaderAndToken()
    {
        var noToken = CompanionHttpServer.Validate(MakeRequest("GET", "/api/status", false,
            ("Host", "192.168.1.10:8891"), ("X-XuruVoip-Client", "dashboard")), Token);
        Assert.Equal(401, noToken?.StatusCode);

        var wrongToken = CompanionHttpServer.Validate(MakeRequest("GET", "/api/status", false,
            ("Host", "192.168.1.10:8891"), ("X-XuruVoip-Client", "dashboard"), ("X-XuruVoip-Token", "wrong")), Token);
        Assert.Equal(401, wrongToken?.StatusCode);

        var tokenOnly = CompanionHttpServer.Validate(MakeRequest("GET", "/api/status", false,
            ("Host", "192.168.1.10:8891"), ("X-XuruVoip-Token", Token)), Token);
        Assert.Equal(401, tokenOnly?.StatusCode);

        Assert.Null(CompanionHttpServer.Validate(MakeRequest("GET", "/api/status", false,
            ("Host", "192.168.1.10:8891"), ("X-XuruVoip-Client", "dashboard"), ("X-XuruVoip-Token", Token)), Token));
    }

    [Fact]
    public void Validate_ShouldRejectOptionsWith405()
    {
        var response = CompanionHttpServer.Validate(MakeRequest("OPTIONS", "/api/action", true,
            ("Host", "localhost:8891"), ("Origin", "http://localhost:8891")), Token);
        Assert.Equal(405, response?.StatusCode);
    }

    [Fact]
    public void Validate_ShouldRequireJsonContentTypeOnPost()
    {
        var response = CompanionHttpServer.Validate(MakeRequest("POST", "/api/action", true,
            ("Host", "localhost:8891"), ("X-XuruVoip-Client", "streamdeck"), ("Content-Type", "text/plain")), Token);
        Assert.Equal(415, response?.StatusCode);

        var missing = CompanionHttpServer.Validate(MakeRequest("POST", "/api/action", true,
            ("Host", "localhost:8891"), ("X-XuruVoip-Client", "streamdeck")), Token);
        Assert.Equal(415, missing?.StatusCode);
    }

    [Fact]
    public void Validate_ShouldRejectUnknownRouteAndWrongMethod()
    {
        Assert.Equal(404, CompanionHttpServer.Validate(MakeRequest("GET", "/api/other", true,
            ("Host", "localhost"), ("X-XuruVoip-Client", "streamdeck")), Token)?.StatusCode);
        var wrong = CompanionHttpServer.Validate(MakeRequest("GET", "/api/action", true,
            ("Host", "localhost"), ("X-XuruVoip-Client", "streamdeck")), Token);
        Assert.Equal(405, wrong?.StatusCode);
        Assert.Equal("POST", wrong?.Allow);
    }

    // ---------- Request parsing ----------

    /// <summary>Stream that returns at most one byte per read, to split multi-byte UTF-8 sequences.</summary>
    private sealed class OneByteStream : MemoryStream
    {
        public OneByteStream(byte[] data) : base(data) { }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer.Slice(0, Math.Min(1, buffer.Length)), cancellationToken);
    }

    [Fact]
    public async Task ReadRequestAsync_ShouldDecodeUtf8BodySplitAcrossReads()
    {
        string body = "{\"action\":\"set_channel\",\"channel\":\"Équipe 日本\"}";
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        byte[] head = Encoding.ASCII.GetBytes(
            $"POST /api/action?x=1 HTTP/1.1\r\nHost: localhost\r\nContent-Type: application/json\r\nContent-Length: {bodyBytes.Length}\r\n\r\n");
        byte[] all = new byte[head.Length + bodyBytes.Length];
        head.CopyTo(all, 0);
        bodyBytes.CopyTo(all, head.Length);

        var outcome = await CompanionHttpServer.ReadRequestAsync(new OneByteStream(all), CancellationToken.None);

        Assert.NotNull(outcome.Request);
        Assert.Equal("POST", outcome.Request!.Method);
        Assert.Equal("/api/action", outcome.Request.Path);
        Assert.Equal("localhost", outcome.Request.GetHeader("host"));
        Assert.Equal(body, outcome.Request.Body);
    }

    [Fact]
    public async Task ReadRequestAsync_ShouldReturn431ForLargeHeaders()
    {
        string request = "GET / HTTP/1.1\r\nHost: localhost\r\nX-Pad: " + new string('a', 9000) + "\r\n\r\n";
        var outcome = await CompanionHttpServer.ReadRequestAsync(new MemoryStream(Encoding.ASCII.GetBytes(request)), CancellationToken.None);
        Assert.Null(outcome.Request);
        Assert.Equal(431, outcome.Error?.StatusCode);
    }

    [Fact]
    public async Task ReadRequestAsync_ShouldReturn413ForLargeBody()
    {
        string request = "POST /api/action HTTP/1.1\r\nHost: localhost\r\nContent-Length: 16385\r\n\r\n";
        var outcome = await CompanionHttpServer.ReadRequestAsync(new MemoryStream(Encoding.ASCII.GetBytes(request)), CancellationToken.None);
        Assert.Equal(413, outcome.Error?.StatusCode);
    }

    [Theory]
    [InlineData("GET / HTTP/1.1\r\nHost: a\r\nHost: b\r\n\r\n")]
    [InlineData("GET / HTTP/1.1\r\nHost: localhost\r\nContent-Length: -1\r\n\r\n")]
    [InlineData("GET / HTTP/1.1\r\nHost: localhost\r\nTransfer-Encoding: chunked\r\n\r\n")]
    [InlineData("GET /\r\nHost: localhost\r\n\r\n")]
    [InlineData("GET / HTTP/1.1\r\nBadHeader\r\n\r\n")]
    public async Task ReadRequestAsync_ShouldReturn400ForMalformedRequests(string request)
    {
        var outcome = await CompanionHttpServer.ReadRequestAsync(new MemoryStream(Encoding.ASCII.GetBytes(request)), CancellationToken.None);
        Assert.Equal(400, outcome.Error?.StatusCode);
    }

    [Fact]
    public async Task ReadRequestAsync_ShouldReportClosedConnectionForTruncatedBody()
    {
        string request = "POST /api/action HTTP/1.1\r\nHost: localhost\r\nContent-Length: 50\r\n\r\n{\"action\":";
        var outcome = await CompanionHttpServer.ReadRequestAsync(new MemoryStream(Encoding.ASCII.GetBytes(request)), CancellationToken.None);
        Assert.Null(outcome.Request);
        Assert.Null(outcome.Error);
    }

    // ---------- Server over real sockets ----------

    private static CompanionHttpServer StartServer(int maxConnections = CompanionHttpServer.DefaultMaxConnections)
    {
        var server = new CompanionHttpServer(
            request => Task.FromResult(request.Path == "/"
                ? CompanionResponse.Html("<html></html>")
                : CompanionResponse.Json(200, "{\"status\":\"ok\"}")),
            () => Token,
            maxConnections);
        server.Start(IPAddress.Loopback, 0);
        return server;
    }

    private static async Task<string> SendRawAsync(int port, string request, int readTimeoutMs = 5000)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var stream = client.GetStream();
        byte[] bytes = Encoding.UTF8.GetBytes(request);
        await stream.WriteAsync(bytes);
        return await ReadToEndAsync(stream, readTimeoutMs);
    }

    private static async Task<string> ReadToEndAsync(NetworkStream stream, int timeoutMs)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        var ms = new MemoryStream();
        byte[] buffer = new byte[4096];
        try
        {
            while (true)
            {
                int read = await stream.ReadAsync(buffer, cts.Token);
                if (read == 0) break;
                ms.Write(buffer, 0, read);
            }
        }
        catch (IOException)
        {
            // Connection reset after the response
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    [Fact]
    public async Task Server_Options_ShouldReturn405WithoutCorsHeaders()
    {
        using var server = StartServer();
        string response = await SendRawAsync(server.Port,
            "OPTIONS /api/action HTTP/1.1\r\nHost: localhost\r\nOrigin: http://localhost\r\nAccess-Control-Request-Method: POST\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 405", response);
        Assert.DoesNotContain("Access-Control-", response, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Server_Responses_ShouldNeverContainCorsHeaders()
    {
        using var server = StartServer();
        string response = await SendRawAsync(server.Port,
            "GET /api/status HTTP/1.1\r\nHost: 127.0.0.1\r\nX-XuruVoip-Client: streamdeck\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", response);
        Assert.DoesNotContain("Access-Control-", response, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Server_PostWithoutJsonContentType_ShouldReturn415()
    {
        using var server = StartServer();
        string body = "{\"action\":\"toggle_helmet\"}";
        string response = await SendRawAsync(server.Port,
            $"POST /api/action HTTP/1.1\r\nHost: 127.0.0.1\r\nX-XuruVoip-Client: streamdeck\r\nContent-Type: text/plain\r\nContent-Length: {body.Length}\r\n\r\n{body}");
        Assert.StartsWith("HTTP/1.1 415", response);
        Assert.Contains("\"error\"", response);
    }

    [Fact]
    public async Task Server_LargeBody_ShouldReturn413()
    {
        using var server = StartServer();
        string response = await SendRawAsync(server.Port,
            "POST /api/action HTTP/1.1\r\nHost: 127.0.0.1\r\nX-XuruVoip-Client: streamdeck\r\nContent-Type: application/json\r\nContent-Length: 20000\r\n\r\n" + new string('a', 20000));
        Assert.StartsWith("HTTP/1.1 413", response);
    }

    [Fact]
    public async Task Server_LargeHeaders_ShouldReturn431()
    {
        using var server = StartServer();
        string response = await SendRawAsync(server.Port,
            "GET / HTTP/1.1\r\nHost: 127.0.0.1\r\nX-Pad: " + new string('a', 9000) + "\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 431", response);
    }

    [Fact]
    public async Task Server_SlowRequest_ShouldBeClosedWithoutResponse()
    {
        using var server = StartServer();
        server.RequestTimeout = TimeSpan.FromMilliseconds(300);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: 127.0.0.1\r\n"));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        string response = await ReadToEndAsync(stream, 4000);
        watch.Stop();

        Assert.Equal("", response);
        Assert.True(watch.ElapsedMilliseconds < 3500, $"Connection was not closed in time ({watch.ElapsedMilliseconds} ms)");
    }

    [Fact]
    public async Task Server_TooManyConnections_ShouldReturn503()
    {
        using var server = StartServer(maxConnections: 1);
        server.RequestTimeout = TimeSpan.FromSeconds(3);

        using var holder = new TcpClient();
        await holder.ConnectAsync(IPAddress.Loopback, server.Port);
        await holder.GetStream().WriteAsync(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n"));
        await Task.Delay(200);

        string response = await SendRawAsync(server.Port, "GET / HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 503", response);
    }

    [Fact]
    public async Task Server_NetworkCaller_ShouldRequireToken()
    {
        using var server = StartServer();
        server.CallerIsLoopback = _ => false;

        string denied = await SendRawAsync(server.Port,
            "GET /api/status HTTP/1.1\r\nHost: 192.168.1.10:8891\r\nX-XuruVoip-Client: dashboard\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 401", denied);

        string allowed = await SendRawAsync(server.Port,
            $"GET /api/status HTTP/1.1\r\nHost: 192.168.1.10:8891\r\nX-XuruVoip-Client: dashboard\r\nX-XuruVoip-Token: {Token}\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", allowed);

        string page = await SendRawAsync(server.Port, "GET / HTTP/1.1\r\nHost: 192.168.1.10:8891\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", page);
    }

    [Fact]
    public async Task Server_DnsRebindingHost_ShouldReturn403()
    {
        using var server = StartServer();
        string response = await SendRawAsync(server.Port,
            "GET /api/status HTTP/1.1\r\nHost: evil.example:8891\r\nX-XuruVoip-Client: streamdeck\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 403", response);
    }

    [Fact]
    public void Server_StartOnBusyPort_ShouldThrowAndAllowRetry()
    {
        var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        int port = ((IPEndPoint)blocker.LocalEndpoint).Port;
        try
        {
            using var second = new CompanionHttpServer(_ => Task.FromResult(CompanionResponse.Json(200, "{}")), () => Token);
            Assert.ThrowsAny<SocketException>(() => second.Start(IPAddress.Loopback, port));
            Assert.False(second.IsRunning);

            blocker.Stop();
            second.Start(IPAddress.Loopback, port);
            Assert.True(second.IsRunning);
            Assert.Equal(port, second.Port);
        }
        finally
        {
            blocker.Stop();
        }
    }
}
