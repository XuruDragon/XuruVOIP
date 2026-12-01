using Xunit;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

/// <summary>
/// The companion dashboard is an embedded resource (Resources\Companion\dashboard.html)
/// served unchanged on "/".
/// </summary>
[Collection(NetworkTestCollection.Name)]
public class CompanionDashboardTests
{
    // SHA-256 of the page with CRLF normalized to LF: the checked-out file follows the
    // repository line ending settings, as the former C# raw string literal did.
    private const string NormalizedSha256 = "d007d1d0dddae561d269f36b14ac82857b5f085c86fce057b7ef4340e2a44138";

    private static byte[] ReadResourceBytes()
    {
        using var stream = typeof(CompanionAppService).Assembly.GetManifestResourceStream(CompanionAppService.DashboardResourceName);
        Assert.NotNull(stream);
        using var ms = new MemoryStream();
        stream!.CopyTo(ms);
        return ms.ToArray();
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n");

    [Fact]
    public void DashboardResource_ShouldMatchTheSnapshot()
    {
        string html = CompanionAppService.DashboardHtml;

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.EndsWith("</html>", html);
        Assert.Contains("<title>XuruVOIP Companion</title>", html);
        Assert.Contains("id=\"auth-error\"", html);
        Assert.Contains("id=\"tab-controls\"", html);
        Assert.Contains("id=\"tab-map\"", html);
        Assert.Contains("id=\"lbl-username\"", html);
        Assert.Contains("const headers = Object.assign({ 'X-XuruVoip-Client': 'dashboard' }, extra || {});", html);
        Assert.Contains("headers['X-XuruVoip-Token'] = companionToken;", html);
        Assert.Contains("function handleAuthStatus(res) {", html);

        string normalized = Normalize(html);
        Assert.DoesNotContain("\r", normalized);
        byte[] hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized));
        Assert.Equal(NormalizedSha256, Convert.ToHexString(hash).ToLowerInvariant());
    }

    [Fact]
    public void DashboardHtml_ShouldBeTheResourceBytesWithoutBom()
    {
        byte[] raw = ReadResourceBytes();
        Assert.False(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF);
        Assert.Equal(raw, System.Text.Encoding.UTF8.GetBytes(CompanionAppService.DashboardHtml));
        Assert.Same(CompanionAppService.DashboardHtml, CompanionAppService.DashboardHtml);
    }

    [Fact]
    public async Task RootRoute_ShouldServeTheDashboardResource()
    {
        var service = new CompanionAppService(null!);
        var handler = (Func<CompanionRequest, Task<CompanionResponse>>)Delegate.CreateDelegate(
            typeof(Func<CompanionRequest, Task<CompanionResponse>>), service, "HandleRequestAsync");
        using var server = new CompanionHttpServer(handler, () => "test-token-0123456789abcdefghijklmnopqrstuv");
        server.Start(IPAddress.Loopback, 0);

        using var client = new HttpClient();
        using var response = await client.GetAsync($"http://127.0.0.1:{server.Port}/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));
        Assert.Contains("no-referrer", response.Headers.GetValues("Referrer-Policy"));
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(ReadResourceBytes(), await response.Content.ReadAsByteArrayAsync());
    }
}
