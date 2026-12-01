using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class NetworkRobustnessTests
{
    [Fact(Timeout = 8000)]
    public async Task AudioUdpService_StaleConnectAttempt_DoesNotTearDownNewerConnection()
    {
        var service = new AudioUdpService();
        using var silentServer = new UdpClient(19131);
        using var mockServer = new UdpClient(19132);
        using var cts = new CancellationTokenSource(7000);

        int disconnectedCount = 0;
        service.Disconnected += _ => Interlocked.Increment(ref disconnectedCount);

        // First attempt targets a server that never answers
        var first = service.ConnectAsync("127.0.0.1", 19131, 1, "ticket12345678901234567890123456");
        await silentServer.ReceiveAsync(cts.Token);

        // Second attempt supersedes it and completes the handshake
        var second = service.ConnectAsync("127.0.0.1", 19132, 2, "ticket12345678901234567890123456");
        var reg = await mockServer.ReceiveAsync(cts.Token);
        await mockServer.SendAsync(new byte[] { 0x11 }, 1, reg.RemoteEndPoint);

        Assert.True(await second);
        Assert.False(await first);

        // The failed first attempt must neither disconnect the second one nor report a failure
        Assert.True(service.IsConnected);
        Assert.Equal(0, Volatile.Read(ref disconnectedCount));

        await service.DisposeAsync();
    }

    [Fact]
    public void AudioUdpService_Disconnect_AdvancesGeneration()
    {
        var service = new AudioUdpService();
        int before = service.Generation;
        service.Disconnect();
        Assert.Equal(before + 1, service.Generation);
    }

    [Fact(Timeout = 5000)]
    public async Task DisableUdpConnectionReset_PortUnreachableDoesNotFailReceive()
    {
        if (!OperatingSystem.IsWindows()) return;

        // Find a port with nothing listening
        int closedPort;
        using (var probe = new UdpClient(0))
        {
            closedPort = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
        }

        using var client = new UdpClient(0, AddressFamily.InterNetwork);
        AudioUdpService.DisableUdpConnectionReset(client.Client);

        await client.SendAsync(new byte[] { 0x20 }, 1, new IPEndPoint(IPAddress.Loopback, closedPort));

        using var timeout = new CancellationTokenSource(300);
        // Without SIO_UDP_CONNRESET disabled the ICMP reply surfaces here as SocketException (ConnectionReset)
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await client.ReceiveAsync(timeout.Token));
    }

    [Theory]
    [InlineData(0, 10_000, false)]
    [InlineData(0, 45_000, false)]
    [InlineData(0, 45_001, true)]
    [InlineData(100_000, 120_000, false)]
    public void PositionWebSocket_ReceiveIdleDetection(long last, long now, bool expected)
    {
        Assert.Equal(expected, PositionWebSocketService.IsReceiveIdle(last, now, PositionWebSocketService.ReceiveIdleTimeoutMs));
    }

    [Fact]
    public void PositionWebSocket_IdleTimeout_CoversSeveralPingIntervals()
    {
        // The client pings every 10 s and the server answers each ping with a pong
        Assert.True(PositionWebSocketService.ReceiveIdleTimeoutMs >= 30_000);
        // The server read deadline is 60 s: detect the dead connection before the server does
        Assert.True(PositionWebSocketService.ReceiveIdleTimeoutMs < 60_000);
    }

    [Fact]
    public void AudioPlayback_LocalFeedback_WithoutStart_DoesNotThrow()
    {
        using var service = new AudioPlaybackService();

        service.PlayOutgoingHailFeedback();
        service.PlayIncomingHailFeedback();
        service.PlayHailConnectedFeedback();
        service.PlayHailDisconnectedFeedback();
        service.PlayLocalPttChime(true);
        service.PlayPreviewChime("sine", 400, 800, 10, 50);
        service.SubmitLoopbackFrame(new byte[] { 1, 2, 3 });
        service.ReceiveOpusFrame("Alice", new byte[] { 1 }, 0x00, false, null);

        Assert.Empty(service.GetActiveSpeakers());
    }
}
