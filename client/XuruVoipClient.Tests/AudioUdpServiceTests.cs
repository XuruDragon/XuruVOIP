using System;
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Threading.Tasks;
using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class AudioUdpServiceTests
{
    [Fact(Timeout = 5000)]
    public async Task AudioUdpService_ShouldHandshakeAndTransmitCorrectly()
    {
        // GIVEN
        var service = new AudioUdpService();
        var localPort = 19123;
        using var mockServer = new UdpClient(localPort);
        using var cts = new System.Threading.CancellationTokenSource(4000);

        // Connect client to local mock server
        var connectionTask = service.ConnectAsync("127.0.0.1", localPort, 42, "ticket12345678901234567890123456");

        // Server receives registration packet: [0x10] [protocol] [sid u16 LE] [ticket 32]
        var receiveReg = await mockServer.ReceiveAsync(cts.Token);
        byte[] regData = receiveReg.Buffer;
        Assert.Equal(36, regData.Length);
        Assert.Equal(0x10, regData[0]);
        Assert.Equal(Protocol.Version, regData[1]);
        Assert.Equal(42, BinaryPrimitives.ReadUInt16LittleEndian(regData.AsSpan(2, 2)));
        Assert.Equal("ticket12345678901234567890123456", System.Text.Encoding.ASCII.GetString(regData, 4, 32));

        // Server replies with ACK: [0x11]
        await mockServer.SendAsync(new byte[] { 0x11 }, 1, receiveReg.RemoteEndPoint);

        // Client connection should complete successfully
        bool connected = await connectionTask;
        Assert.True(connected);
        Assert.True(service.IsConnected);

        // Send first audio frame: Radio type with 2 dummy bytes
        await service.SendAudioFrameAsync(0x01, new byte[] { 0xAA, 0xBB });
        byte[] data1 = await ReceiveAudioAsync(mockServer, cts.Token);

        Assert.Equal(6, data1.Length); // [Type (1)] [Seq (2)] [AudioType (1)] [Payload (2)]
        Assert.Equal(0x01, data1[0]);
        ushort seq1 = BinaryPrimitives.ReadUInt16LittleEndian(data1.AsSpan(1, 2));
        Assert.Equal(0x01, data1[3]); // Radio type
        Assert.Equal(0xAA, data1[4]);
        Assert.Equal(0xBB, data1[5]);

        // Send second audio frame
        await service.SendAudioFrameAsync(0x01, new byte[] { 0xCC, 0xDD });
        byte[] data2 = await ReceiveAudioAsync(mockServer, cts.Token);

        Assert.Equal(6, data2.Length);
        ushort seq2 = BinaryPrimitives.ReadUInt16LittleEndian(data2.AsSpan(1, 2));
        Assert.Equal(0x01, data2[3]);
        Assert.Equal(0xCC, data2[4]);
        Assert.Equal(0xDD, data2[5]);

        // Sequence numbers must increment sequentially
        Assert.Equal(1, (ushort)(seq2 - seq1));

        // Cleanup
        await service.DisposeAsync();
    }

    [Fact(Timeout = 5000)]
    public async Task AudioUdpService_RegisterReject_ShouldFailHandshakeAndRaiseEvent()
    {
        var service = new AudioUdpService();
        var localPort = 19124;
        using var mockServer = new UdpClient(localPort);
        using var cts = new System.Threading.CancellationTokenSource(4000);

        RegisterReject? raised = null;
        bool disconnectedRaised = false;
        service.RegisterRejected += r => raised = r;
        service.Disconnected += _ => disconnectedRaised = true;

        var connectionTask = service.ConnectAsync("127.0.0.1", localPort, 7, "ticket12345678901234567890123456");
        var receiveReg = await mockServer.ReceiveAsync(cts.Token);
        await mockServer.SendAsync(new byte[] { 0x12, 2, 2, 2 }, 4, receiveReg.RemoteEndPoint);

        Assert.False(await connectionTask);
        Assert.NotNull(raised);
        Assert.Equal(2, raised!.Value.Reason);
        Assert.False(disconnectedRaised);
        Assert.False(service.IsConnected);

        await service.DisposeAsync();
    }

    /// <summary>Skips keepalive Register packets and returns the next audio packet.</summary>
    private static async Task<byte[]> ReceiveAudioAsync(UdpClient server, System.Threading.CancellationToken ct)
    {
        while (true)
        {
            var result = await server.ReceiveAsync(ct);
            if (result.Buffer.Length > 0 && result.Buffer[0] == 0x01) return result.Buffer;
        }
    }
}
