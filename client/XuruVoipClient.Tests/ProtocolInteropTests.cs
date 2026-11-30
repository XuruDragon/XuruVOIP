using Xunit;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

/// <summary>
/// End-to-end checks against a running Go server. Skipped unless XURUVOIP_E2E_SERVER is set
/// to "host:positionPort:audioPort" and XURUVOIP_E2E_TOKEN to the server password.
/// </summary>
public class ProtocolInteropTests
{
    private static (string host, int posPort, int audioPort, string token)? GetTarget()
    {
        var target = Environment.GetEnvironmentVariable("XURUVOIP_E2E_SERVER");
        var token = Environment.GetEnvironmentVariable("XURUVOIP_E2E_TOKEN");
        if (string.IsNullOrEmpty(target) || token == null) return null;
        var parts = target.Split(':');
        return (parts[0], int.Parse(parts[1]), int.Parse(parts[2]), token);
    }

    private static AppConfig MakeConfig((string host, int posPort, int audioPort, string token) t, string name) => new()
    {
        ServerAddress = t.host,
        PositionPort = t.posPort,
        AudioPort = t.audioPort,
        ServerPassword = t.token,
        UserPassword = "interop-password",
        Username = name,
        Hwid = Guid.NewGuid().ToString(),
        Language = "en"
    };

    [Fact]
    public async Task TwoClients_ShouldJoinRegisterAndRelayRadioAudio()
    {
        var target = GetTarget();
        if (target == null) return;
        var t = target.Value;

        await using var alicePos = new PositionWebSocketService();
        await using var bobPos = new PositionWebSocketService();
        await using var aliceUdp = new AudioUdpService { Sessions = alicePos.Sessions };
        await using var bobUdp = new AudioUdpService { Sessions = bobPos.Sessions };

        Assert.True(await alicePos.ConnectAsync(MakeConfig(t, "Interop_Alice")), alicePos.WelcomeErrorReason);
        Assert.True(await bobPos.ConnectAsync(MakeConfig(t, "Interop_Bob")), bobPos.WelcomeErrorReason);
        Assert.NotEqual(0, alicePos.MySid);
        Assert.NotEqual(alicePos.MySid, bobPos.MySid);

        Assert.True(await aliceUdp.ConnectAsync(t.host, t.audioPort, alicePos.MySid, alicePos.AudioTicket!));
        Assert.True(await bobUdp.ConnectAsync(t.host, t.audioPort, bobPos.MySid, bobPos.AudioTicket!));

        // Both players tune to the same radio channel, as the client does after welcome
        await alicePos.SetChannelAsync("General");
        await bobPos.SetChannelAsync("General");

        // Let the server apply the channel changes and Bob's session map learn Alice's sid
        await Task.Delay(300);

        var received = new TaskCompletionSource<(string name, byte type, byte[] opus)>(TaskCreationOptions.RunContinuationsAsynchronously);
        bobUdp.AudioPacketReceived += (name, type, opus, _, _) => received.TrySetResult((name, type, opus));

        var payload = new byte[] { 0xF8, 0xFF, 0xFE };
        for (int i = 0; i < 5 && !received.Task.IsCompleted; i++)
        {
            await aliceUdp.SendAudioFrameAsync(0x01, payload);
            await Task.WhenAny(received.Task, Task.Delay(200));
        }

        Assert.True(received.Task.IsCompleted, "Bob did not receive Alice's radio frame");
        var (senderName, audioType, opus) = await received.Task;
        Assert.Equal("Interop_Alice", senderName);
        Assert.Equal(0x01, audioType);
        Assert.Equal(payload, opus);
    }

    [Fact]
    public async Task Ping_ShouldBeAnsweredOnBothPorts()
    {
        var target = GetTarget();
        if (target == null) return;
        var t = target.Value;

        var (_, _, lossAudio) = await AudioUdpService.PingUdpPortAsync(t.host, t.audioPort, 5, 500);
        var (_, _, lossPos) = await AudioUdpService.PingUdpPortAsync(t.host, t.posPort, 5, 500);

        Assert.True(lossAudio < 50, $"Audio port ping loss {lossAudio}%");
        Assert.True(lossPos < 50, $"Position port ping loss {lossPos}%");
    }
}
