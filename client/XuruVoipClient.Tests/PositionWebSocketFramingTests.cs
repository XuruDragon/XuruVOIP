using System.Net.WebSockets;
using System.Text;
using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class PositionWebSocketFramingTests
{
    /// <summary>Minimal WebSocket that replays a scripted sequence of frames.</summary>
    private sealed class ScriptedWebSocket(IEnumerable<(byte[] data, bool endOfMessage, WebSocketMessageType type)> frames) : WebSocket
    {
        private readonly Queue<(byte[] data, bool endOfMessage, WebSocketMessageType type)> _frames = new(frames);

        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => WebSocketState.Open;
        public override string? SubProtocol => null;

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            var (data, end, type) = _frames.Dequeue();
            if (data.Length > buffer.Count) throw new InvalidOperationException("Test frame larger than receive buffer");
            Array.Copy(data, 0, buffer.Array!, buffer.Offset, data.Length);
            return Task.FromResult(new WebSocketReceiveResult(data.Length, type, end));
        }

        public override void Abort() { }
        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Dispose() { }
        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private static IEnumerable<(byte[], bool, WebSocketMessageType)> Split(byte[] payload, int chunkSize)
    {
        for (int offset = 0; offset < payload.Length; offset += chunkSize)
        {
            int len = Math.Min(chunkSize, payload.Length - offset);
            yield return (payload.AsSpan(offset, len).ToArray(), offset + len >= payload.Length, WebSocketMessageType.Text);
        }
    }

    [Fact]
    public async Task ReceiveFullMessage_ShouldReassembleWelcomeLargerThanBuffer()
    {
        // GIVEN a welcome message well above the old 4096-byte single read
        var players = string.Join(",", Enumerable.Range(0, 200).Select(i => $"{{\"name\":\"Pilot_{i}\",\"x\":{i}.5,\"y\":0,\"z\":0}}"));
        string json = $"{{\"type\":\"welcome\",\"players\":[{players}],\"audio_ticket\":\"abc\"}}";
        var payload = Encoding.UTF8.GetBytes(json);
        Assert.True(payload.Length > 4096);
        var ws = new ScriptedWebSocket(Split(payload, 1000));

        // WHEN
        string? received = await PositionWebSocketService.ReceiveFullMessageAsync(ws, new byte[1000], CancellationToken.None);

        // THEN
        Assert.Equal(json, received);
    }

    [Fact]
    public async Task ReceiveFullMessage_ShouldNotCorruptMultiByteCharactersSplitAcrossFrames()
    {
        // GIVEN a multi-byte character split between two frames
        string json = "{\"type\":\"chat\",\"text\":\"敵対接触\"}";
        var payload = Encoding.UTF8.GetBytes(json);
        int split = Encoding.UTF8.GetByteCount("{\"type\":\"chat\",\"text\":\"") + 1;
        var ws = new ScriptedWebSocket(new[]
        {
            (payload[..split], false, WebSocketMessageType.Text),
            (payload[split..], true, WebSocketMessageType.Text),
        });

        // WHEN
        string? received = await PositionWebSocketService.ReceiveFullMessageAsync(ws, new byte[256], CancellationToken.None);

        // THEN
        Assert.Equal(json, received);
    }

    [Fact]
    public async Task ReceiveFullMessage_ShouldReturnNullOnClose()
    {
        var ws = new ScriptedWebSocket(new[] { (Array.Empty<byte>(), true, WebSocketMessageType.Close) });

        string? received = await PositionWebSocketService.ReceiveFullMessageAsync(ws, new byte[256], CancellationToken.None);

        Assert.Null(received);
    }

    [Fact]
    public async Task ReceiveFullMessage_ShouldRejectOversizedMessages()
    {
        var chunk = new byte[64 * 1024];
        int frames = PositionWebSocketService.MaxMessageBytes / chunk.Length + 2;
        var ws = new ScriptedWebSocket(Enumerable.Range(0, frames).Select(_ => (chunk, false, WebSocketMessageType.Text)));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => PositionWebSocketService.ReceiveFullMessageAsync(ws, new byte[chunk.Length], CancellationToken.None));
    }
}
