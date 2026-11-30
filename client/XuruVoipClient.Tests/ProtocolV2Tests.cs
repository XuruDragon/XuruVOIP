using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class UdpProtocolTests
{
    private static PlayerSessionMap MapWith(ushort sid, string name)
    {
        var map = new PlayerSessionMap();
        map.Set(sid, name);
        return map;
    }

    /// <summary>Builds a relayed audio packet as the server sends it (protocol v2, little-endian).</summary>
    private static byte[] BuildRelay(ushort seq, byte audioType, ushort sid, string? inlineName = null,
        bool? spatial = null, float distance = 0, float maxRange = 0, float x = 0, float y = 0, float z = 0,
        byte[]? opus = null)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms); // BinaryWriter is little-endian
        w.Write((byte)0x02);
        w.Write(seq);
        w.Write(audioType);
        w.Write(sid);
        if (sid == 0)
        {
            byte[] nameBytes = Encoding.UTF8.GetBytes(inlineName ?? "");
            w.Write((byte)nameBytes.Length);
            w.Write(nameBytes);
        }
        if (audioType == 0x00)
        {
            w.Write((byte)(spatial == true ? 1 : 0));
            w.Write(distance);
            w.Write(maxRange);
            if (spatial == true)
            {
                w.Write(x);
                w.Write(y);
                w.Write(z);
            }
        }
        if (opus != null) w.Write(opus);
        w.Flush();
        return ms.ToArray();
    }

    [Fact]
    public void BuildRegister_ShouldMatchSpecLayout()
    {
        byte[] packet = UdpProtocol.BuildRegister(2, 0x1234, "abcdefghijklmnopqrstuvwxyz012345");

        Assert.Equal(36, packet.Length);
        Assert.Equal(0x10, packet[0]);
        Assert.Equal(2, packet[1]);
        Assert.Equal(0x34, packet[2]); // sid low byte first
        Assert.Equal(0x12, packet[3]);
        Assert.Equal("abcdefghijklmnopqrstuvwxyz012345", Encoding.ASCII.GetString(packet, 4, 32));
    }

    [Fact]
    public void BuildRegister_ShortTicket_ShouldBeZeroPadded()
    {
        byte[] packet = UdpProtocol.BuildRegister(2, 1, "abc");
        Assert.Equal(36, packet.Length);
        Assert.Equal((byte)'a', packet[4]);
        Assert.Equal(0, packet[7]);
        Assert.Equal(0, packet[35]);
    }

    [Fact]
    public void BuildAudio_ShouldMatchSpecLayout()
    {
        byte[] packet = UdpProtocol.BuildAudio(0xABCD, 0x03, new byte[] { 9, 8, 7 });

        Assert.Equal(new byte[] { 0x01, 0xCD, 0xAB, 0x03, 9, 8, 7 }, packet);
    }

    [Fact]
    public void BuildAudio_EmptyPayload_ShouldMarkEndOfTransmission()
    {
        byte[] packet = UdpProtocol.BuildAudio(1, 0x00, ReadOnlySpan<byte>.Empty);
        Assert.Equal(4, packet.Length);
    }

    [Fact]
    public void Ping_ShouldEchoPayloadAndMatchOnlyIdenticalPong()
    {
        byte[] payload = AudioUdpService.BuildPingPayload(5, 0x0102030405060708);
        Assert.Equal(9, payload.Length);
        Assert.Equal(5, payload[0]);
        Assert.Equal(0x0102030405060708, BinaryPrimitives.ReadInt64LittleEndian(payload.AsSpan(1)));

        byte[] ping = UdpProtocol.BuildPing(payload);
        Assert.Equal(0x20, ping[0]);
        Assert.Equal(10, ping.Length);

        byte[] pong = (byte[])ping.Clone();
        pong[0] = 0x21;
        Assert.True(UdpProtocol.IsPongFor(pong, payload));

        // Ping echoed with the wrong type, or a stale pong of another sequence, must not match
        Assert.False(UdpProtocol.IsPongFor(ping, payload));
        byte[] stale = (byte[])pong.Clone();
        stale[1] = 4;
        Assert.False(UdpProtocol.IsPongFor(stale, payload));
    }

    [Fact]
    public void BuildPing_PayloadOver64Bytes_ShouldThrow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UdpProtocol.BuildPing(new byte[65]));
        Assert.Equal(65, UdpProtocol.BuildPing(new byte[64]).Length);
    }

    [Fact]
    public void ParseRelay_ProximitySpatial_ShouldReadAllFields()
    {
        var map = MapWith(7, "Alice");
        byte[] data = BuildRelay(300, 0x00, 7, spatial: true, distance: 12.5f, maxRange: 50f, x: 1f, y: -2f, z: 3.5f, opus: new byte[] { 1, 2, 3 });

        Assert.True(UdpProtocol.TryParseRelayedAudio(data, map, out var p));
        Assert.Equal(300, p!.Sequence);
        Assert.Equal(0x00, p.AudioType);
        Assert.Equal(7, p.Sid);
        Assert.Equal("Alice", p.SenderName);
        Assert.NotNull(p.Metadata);
        Assert.True(p.Metadata!.SpatialEnabled);
        Assert.Equal(12.5f, p.Metadata.Distance);
        Assert.Equal(50f, p.Metadata.MaxRange);
        Assert.Equal(1f, p.Metadata.SpeakerX);
        Assert.Equal(-2f, p.Metadata.SpeakerY);
        Assert.Equal(3.5f, p.Metadata.SpeakerZ);
        Assert.Equal(new byte[] { 1, 2, 3 }, p.Opus);
    }

    [Fact]
    public void ParseRelay_ProximityNonSpatial_ShouldNotReadPosition()
    {
        var map = MapWith(7, "Alice");
        byte[] data = BuildRelay(1, 0x00, 7, spatial: false, distance: 4f, maxRange: 20f, opus: new byte[] { 0xAA });

        Assert.True(UdpProtocol.TryParseRelayedAudio(data, map, out var p));
        Assert.False(p!.Metadata!.SpatialEnabled);
        Assert.Equal(4f, p.Metadata.Distance);
        Assert.Equal(20f, p.Metadata.MaxRange);
        Assert.Equal(new byte[] { 0xAA }, p.Opus);
    }

    [Fact]
    public void ParseRelay_Radio_ShouldHaveNoMetadata()
    {
        var map = MapWith(9, "Bob");
        byte[] data = BuildRelay(2, 0x01, 9, opus: new byte[] { 5, 6 });

        Assert.True(UdpProtocol.TryParseRelayedAudio(data, map, out var p));
        Assert.Equal("Bob", p!.SenderName);
        Assert.Equal(0x01, p.AudioType);
        Assert.Null(p.Metadata);
        Assert.Equal(new byte[] { 5, 6 }, p.Opus);
    }

    [Fact]
    public void ParseRelay_EmptyPayload_ShouldBeAccepted()
    {
        var map = MapWith(9, "Bob");
        Assert.True(UdpProtocol.TryParseRelayedAudio(BuildRelay(2, 0x01, 9), map, out var p));
        Assert.Empty(p!.Opus);
    }

    [Fact]
    public void ParseRelay_SidZero_ShouldUseInlineName()
    {
        var map = new PlayerSessionMap();
        byte[] data = BuildRelay(3, 0x00, 0, inlineName: "Discord_Bridge", spatial: false, distance: 1f, maxRange: 10f, opus: new byte[] { 1 });

        Assert.True(UdpProtocol.TryParseRelayedAudio(data, map, out var p));
        Assert.Equal(0, p!.Sid);
        Assert.Equal("Discord_Bridge", p.SenderName);
        Assert.Equal(new byte[] { 1 }, p.Opus);
    }

    [Fact]
    public void ParseRelay_SidZeroRadio_ShouldUseInlineName()
    {
        byte[] data = BuildRelay(3, 0x01, 0, inlineName: "Ext", opus: new byte[] { 4 });
        Assert.True(UdpProtocol.TryParseRelayedAudio(data, new PlayerSessionMap(), out var p));
        Assert.Equal("Ext", p!.SenderName);
        Assert.Equal(new byte[] { 4 }, p.Opus);
    }

    [Fact]
    public void ParseRelay_SidZeroEmptyName_ShouldBeDropped()
    {
        byte[] data = BuildRelay(3, 0x01, 0, inlineName: "");
        Assert.False(UdpProtocol.TryParseRelayedAudio(data, new PlayerSessionMap(), out _));
    }

    [Fact]
    public void ParseRelay_UnknownSid_ShouldBeDropped()
    {
        var map = MapWith(7, "Alice");
        byte[] data = BuildRelay(1, 0x01, 8, opus: new byte[] { 1 });
        Assert.False(UdpProtocol.TryParseRelayedAudio(data, map, out var p));
        Assert.Null(p);
    }

    [Theory]
    [InlineData(float.NaN, 10f, 0f)]
    [InlineData(1f, float.PositiveInfinity, 0f)]
    [InlineData(1f, 10f, float.NegativeInfinity)]
    [InlineData(1f, 10f, float.NaN)]
    public void ParseRelay_NonFiniteFloat_ShouldBeDropped(float distance, float maxRange, float x)
    {
        var map = MapWith(7, "Alice");
        byte[] data = BuildRelay(1, 0x00, 7, spatial: true, distance: distance, maxRange: maxRange, x: x, opus: new byte[] { 1 });
        Assert.False(UdpProtocol.TryParseRelayedAudio(data, map, out _));
    }

    [Fact]
    public void ParseRelay_Truncated_ShouldBeDropped()
    {
        var map = MapWith(7, "Alice");
        byte[] full = BuildRelay(1, 0x00, 7, spatial: true, distance: 1f, maxRange: 2f, x: 1f, y: 1f, z: 1f);
        for (int len = 0; len < full.Length; len++)
        {
            Assert.False(UdpProtocol.TryParseRelayedAudio(full.AsSpan(0, len), map, out _));
        }
        Assert.True(UdpProtocol.TryParseRelayedAudio(full, map, out _));
    }

    [Fact]
    public void ParseRelay_WrongType_ShouldBeDropped()
    {
        var map = MapWith(7, "Alice");
        byte[] data = BuildRelay(1, 0x01, 7, opus: new byte[] { 1 });
        data[0] = 0x01;
        Assert.False(UdpProtocol.TryParseRelayedAudio(data, map, out _));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ParseRegisterReject_ShouldReadReasonAndRange(byte reason)
    {
        Assert.True(UdpProtocol.TryParseRegisterReject(new byte[] { 0x12, reason, 2, 3 }, out var reject));
        Assert.Equal(reason, reject.Reason);
        Assert.Equal(2, reject.MinProtocol);
        Assert.Equal(3, reject.MaxProtocol);
    }

    [Fact]
    public void ParseRegisterReject_Truncated_ShouldFail()
    {
        Assert.False(UdpProtocol.TryParseRegisterReject(new byte[] { 0x12, 1, 2 }, out _));
        Assert.False(UdpProtocol.TryParseRegisterReject(new byte[] { 0x11, 1, 2, 2 }, out _));
    }

    [Fact]
    public void RegisterAck_ShouldBeRecognized()
    {
        Assert.True(UdpProtocol.IsRegisterAck(new byte[] { 0x11 }));
        Assert.False(UdpProtocol.IsRegisterAck(new byte[] { 0xFE }));
    }

    [Fact]
    public void IsSameEndpoint_ShouldCompareAddressAndPort()
    {
        var server = new IPEndPoint(IPAddress.Parse("192.168.1.10"), 8889);

        Assert.True(UdpProtocol.IsSameEndpoint(new IPEndPoint(IPAddress.Parse("192.168.1.10"), 8889), server));
        Assert.False(UdpProtocol.IsSameEndpoint(new IPEndPoint(IPAddress.Parse("192.168.1.10"), 8890), server));
        Assert.False(UdpProtocol.IsSameEndpoint(new IPEndPoint(IPAddress.Parse("192.168.1.11"), 8889), server));
        Assert.False(UdpProtocol.IsSameEndpoint(null, server));
    }

    [Fact]
    public void IsSameEndpoint_ShouldTreatIpv4MappedIpv6AsIpv4()
    {
        var server = new IPEndPoint(IPAddress.Parse("192.168.1.10"), 8889);
        var mapped = new IPEndPoint(IPAddress.Parse("::ffff:192.168.1.10"), 8889);

        Assert.True(UdpProtocol.IsSameEndpoint(mapped, server));
        Assert.True(UdpProtocol.IsSameEndpoint(server, mapped));
        Assert.False(UdpProtocol.IsSameEndpoint(new IPEndPoint(IPAddress.Parse("::ffff:192.168.1.11"), 8889), server));
    }
}

public class AudioUdpServiceDatagramTests
{
    private static readonly IPEndPoint Server = new(IPAddress.Loopback, 8889);

    private static (AudioUdpService Service, List<(string Name, byte Type, byte[] Opus)> Received) CreateService()
    {
        var service = new AudioUdpService { ServerEndpoint = Server };
        service.Sessions.Set(7, "Alice");
        var received = new List<(string, byte, byte[])>();
        service.AudioPacketReceived += (name, type, opus, _, _) => received.Add((name, type, opus));
        return (service, received);
    }

    private static byte[] RadioRelay(ushort sid) =>
        new byte[] { 0x02, 0x01, 0x00, 0x01, (byte)(sid & 0xFF), (byte)(sid >> 8), 0xAA };

    [Fact]
    public void HandleDatagram_FromServer_ShouldRaiseAudioWithResolvedName()
    {
        var (service, received) = CreateService();

        service.HandleDatagram(RadioRelay(7), new IPEndPoint(IPAddress.Loopback, 8889));

        Assert.Single(received);
        Assert.Equal("Alice", received[0].Name);
        Assert.Equal(0x01, received[0].Type);
        Assert.Equal(new byte[] { 0xAA }, received[0].Opus);
    }

    [Fact]
    public void HandleDatagram_FromOtherEndpoint_ShouldBeDropped()
    {
        var (service, received) = CreateService();

        service.HandleDatagram(RadioRelay(7), new IPEndPoint(IPAddress.Loopback, 9999));
        service.HandleDatagram(RadioRelay(7), new IPEndPoint(IPAddress.Parse("10.0.0.1"), 8889));

        Assert.Empty(received);
    }

    [Fact]
    public void HandleDatagram_FromIpv4MappedServer_ShouldBeAccepted()
    {
        var (service, received) = CreateService();
        service.HandleDatagram(RadioRelay(7), new IPEndPoint(IPAddress.Parse("::ffff:127.0.0.1"), 8889));
        Assert.Single(received);
    }

    [Fact]
    public void HandleDatagram_UnknownSid_ShouldBeDropped()
    {
        var (service, received) = CreateService();
        service.HandleDatagram(RadioRelay(8), Server);
        Assert.Empty(received);
    }

    [Fact]
    public void HandleDatagram_UnknownType_ShouldBeIgnored()
    {
        var (service, received) = CreateService();
        service.HandleDatagram(new byte[] { 0xFE }, Server);
        service.HandleDatagram(new byte[] { 0x7F, 1, 2, 3 }, Server);
        Assert.Empty(received);
        Assert.Null(service.LastReject);
    }

    [Fact]
    public void HandleDatagram_RejectFromServer_ShouldRecordReject()
    {
        var (service, _) = CreateService();
        service.HandleDatagram(new byte[] { 0x12, 3, 2, 2 }, Server);
        Assert.Equal(new RegisterReject(3, 2, 2), service.LastReject);
    }

    [Fact]
    public void HandleDatagram_RejectFromOtherEndpoint_ShouldBeIgnored()
    {
        var (service, _) = CreateService();
        service.HandleDatagram(new byte[] { 0x12, 1, 2, 2 }, new IPEndPoint(IPAddress.Loopback, 1234));
        Assert.Null(service.LastReject);
    }
}

public class PlayerSessionMapTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void ApplyWelcome_ShouldMapPlayersAndReturnLocalIdentity()
    {
        var map = new PlayerSessionMap();
        map.Set(99, "Stale");

        var (mySid, myName) = map.ApplyWelcome(Parse("""
            {"type":"welcome","protocol":2,"server_version":"1.1.0","my_name":"Alice","my_sid":3,
             "audio_ticket":"t","players":[{"name":"Bob","sid":4},{"name":"Carol","sid":5},{"name":"Alice","sid":3}]}
            """));

        Assert.Equal(3, mySid);
        Assert.Equal("Alice", myName);
        Assert.True(map.TryGetName(4, out var bob));
        Assert.Equal("Bob", bob);
        Assert.True(map.TryGetName(5, out var carol));
        Assert.Equal("Carol", carol);
        Assert.False(map.TryGetName(3, out _)); // local player not mapped
        Assert.False(map.TryGetName(99, out _)); // previous session cleared
        Assert.Equal(2, map.Count);
    }

    [Fact]
    public void ApplyWelcome_WithoutSid_ShouldReturnZero()
    {
        var map = new PlayerSessionMap();
        var (mySid, myName) = map.ApplyWelcome(Parse("""{"type":"welcome","audio_ticket":"t","players":[{"name":"Bob"}]}"""));
        Assert.Equal(0, mySid);
        Assert.Null(myName);
        Assert.Equal(0, map.Count);
    }

    [Fact]
    public void ApplyServerMessage_JoinAndLeave_ShouldUpdateMap()
    {
        var map = new PlayerSessionMap();
        map.ApplyServerMessage(Parse("""{"type":"join","name":"Dave","sid":12,"active_channel":"General"}"""), 3);
        Assert.True(map.TryGetName(12, out var dave));
        Assert.Equal("Dave", dave);

        map.ApplyServerMessage(Parse("""{"type":"leave","name":"Dave"}"""), 3);
        Assert.False(map.TryGetName(12, out _));
    }

    [Fact]
    public void ApplyServerMessage_JoinWithOwnSidOrInvalidSid_ShouldBeIgnored()
    {
        var map = new PlayerSessionMap();
        map.ApplyServerMessage(Parse("""{"type":"join","name":"Me","sid":3}"""), 3);
        map.ApplyServerMessage(Parse("""{"type":"join","name":"Bad","sid":70000}"""), 3);
        map.ApplyServerMessage(Parse("""{"type":"join","name":"Zero","sid":0}"""), 3);
        Assert.Equal(0, map.Count);
    }

    [Fact]
    public void ApplyServerMessage_Rejoin_ShouldReplaceOldSid()
    {
        var map = new PlayerSessionMap();
        map.ApplyServerMessage(Parse("""{"type":"join","name":"Dave","sid":12}"""), 3);
        map.ApplyServerMessage(Parse("""{"type":"join","name":"Dave","sid":13}"""), 3);
        Assert.False(map.TryGetName(12, out _));
        Assert.True(map.TryGetName(13, out _));
    }

    [Fact]
    public void ApplyServerMessage_OtherTypes_ShouldBeIgnored()
    {
        var map = new PlayerSessionMap();
        map.Set(12, "Dave");
        map.ApplyServerMessage(Parse("""{"type":"pos","name":"Dave","sid":12}"""), 3);
        Assert.Equal(1, map.Count);
    }
}

public class CertificatePinningTests
{
    [Fact]
    public void ComputeFingerprint_ShouldBeUppercaseColonSeparatedSha256()
    {
        string fp = CertificatePinning.ComputeFingerprint(Encoding.ASCII.GetBytes("abc"));
        Assert.Equal("BA:78:16:BF:8F:01:CF:EA:41:41:40:DE:5D:AE:22:23:B0:03:61:A3:96:17:7A:9C:B4:10:FF:61:F2:00:15:AD", fp);
    }

    [Fact]
    public void Check_FirstUse_ShouldPin()
    {
        var pins = new Dictionary<string, string>();
        var result = CertificatePinning.Check(pins, "example.org:8888", "AA:BB", out var expected);

        Assert.Equal(PinCheckResult.FirstUse, result);
        Assert.Null(expected);
        Assert.Equal("AA:BB", pins["example.org:8888"]);
    }

    [Fact]
    public void Check_SameFingerprint_ShouldPass()
    {
        var pins = new Dictionary<string, string> { ["example.org:8888"] = "AA:BB" };
        Assert.Equal(PinCheckResult.Match, CertificatePinning.Check(pins, "example.org:8888", "AA:BB", out _));
        Assert.Equal(PinCheckResult.Match, CertificatePinning.Check(pins, "example.org:8888", "aa:bb", out _));
    }

    [Fact]
    public void Check_DifferentFingerprint_ShouldFailAndKeepPin()
    {
        var pins = new Dictionary<string, string> { ["example.org:8888"] = "AA:BB" };
        var result = CertificatePinning.Check(pins, "example.org:8888", "CC:DD", out var expected);

        Assert.Equal(PinCheckResult.Mismatch, result);
        Assert.Equal("AA:BB", expected);
        Assert.Equal("AA:BB", pins["example.org:8888"]);

        CertificatePinning.Trust(pins, "example.org:8888", "CC:DD");
        Assert.Equal(PinCheckResult.Match, CertificatePinning.Check(pins, "example.org:8888", "CC:DD", out _));
    }

    [Fact]
    public void Pins_ShouldBeKeyedByHostAndPort()
    {
        Assert.Equal("example.org:8888", CertificatePinning.GetKey("Example.ORG", 8888));

        var pins = new Dictionary<string, string> { ["example.org:8888"] = "AA:BB" };
        Assert.Equal(PinCheckResult.FirstUse, CertificatePinning.Check(pins, "example.org:9999", "CC:DD", out _));
    }

    [Fact]
    public void AppConfig_PinnedCertificates_ShouldRoundTripThroughJson()
    {
        var config = new XuruVoipClient.Models.AppConfig();
        Assert.NotNull(config.PinnedCertificates);
        config.PinnedCertificates["host:8888"] = "AA:BB";

        string json = JsonSerializer.Serialize(config);
        var loaded = JsonSerializer.Deserialize<XuruVoipClient.Models.AppConfig>(json)!;
        Assert.Equal("AA:BB", loaded.PinnedCertificates["host:8888"]);
    }
}

public class ConnectionErrorMapperTests
{
    [Theory]
    [InlineData("unsupported_version", "ErrorUnsupportedVersion")]
    [InlineData("server_outdated", "ErrorServerOutdated")]
    [InlineData("invalid_name", "ErrorInvalidName")]
    [InlineData("invalid_token", "ErrorInvalidToken")]
    [InlineData("invalid_server_password", "ErrorInvalidToken")]
    [InlineData("invalid_password", "ErrorInvalidPassword")]
    [InlineData("player_banned", "ErrorPlayerBanned")]
    [InlineData("server_full", "ErrorServerFull")]
    [InlineData("db_error", "ErrorDbError")]
    [InlineData("something_new", "ErrorUnknown")]
    public void GetResourceKey_ShouldMapReason(string reason, string expectedKey)
    {
        Assert.Equal(expectedKey, ConnectionErrorMapper.GetResourceKey(reason, "server message"));
    }

    [Fact]
    public void GetResourceKey_WithoutReason_ShouldUseMessage()
    {
        Assert.Equal("ErrorNoTicket", ConnectionErrorMapper.GetResourceKey(null, ConnectionErrorMapper.NoTicketMessage));
        Assert.Equal("ErrorUnknown", ConnectionErrorMapper.GetResourceKey(null, "socket error"));
    }

    [Theory]
    [InlineData("unsupported_version", true)]
    [InlineData("server_outdated", true)]
    [InlineData("invalid_name", true)]
    [InlineData("invalid_token", false)]
    [InlineData("server_full", false)]
    [InlineData(null, false)]
    public void IsFatalReason_ShouldOnlyStopOnVersionAndNameErrors(string? reason, bool fatal)
    {
        Assert.Equal(fatal, ConnectionErrorMapper.IsFatalReason(reason));
    }

    [Theory]
    [InlineData(2, 3, 4, "unsupported_version")]
    [InlineData(2, 1, 1, "server_outdated")]
    public void GetVersionReason_ShouldCompareClientWithAcceptedRange(int client, int min, int max, string expected)
    {
        Assert.Equal(expected, ConnectionErrorMapper.GetVersionReason(client, min, max));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("ja")]
    [InlineData("pt-BR")]
    [InlineData("pt-PT")]
    [InlineData("zh")]
    public void LocalizedStrings_ShouldDefineProtocolV2Keys(string language)
    {
        string? dir = AppContext.BaseDirectory;
        string? path = null;
        while (dir != null)
        {
            string candidate = Path.Combine(dir, "Resources", $"Strings.{language}.xaml");
            if (File.Exists(candidate))
            {
                path = candidate;
                break;
            }
            dir = Path.GetDirectoryName(dir);
        }
        Assert.NotNull(path);

        var doc = System.Xml.Linq.XDocument.Load(path!);
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var keys = new HashSet<string>();
        foreach (var el in doc.Root!.Elements())
        {
            var key = el.Attribute(x + "Key")?.Value;
            if (key != null) keys.Add(key);
        }

        foreach (var key in new[]
                 {
                     "ErrorUnsupportedVersion", "ErrorServerOutdated", "ErrorInvalidName", "ErrorCertificateNotTrusted",
                     "TitleUpdateRequired", "UpdateRequiredQuestion", "TitleCertificateChanged", "CertificateChangedMessage",
                     "CertificateExpectedFingerprint", "CertificateActualFingerprint", "CertificateTrustQuestion"
                 })
        {
            Assert.Contains(key, keys);
        }
    }

    [Fact]
    public void Protocol_ShouldBeVersion2WithClientVersion()
    {
        Assert.Equal(2, Protocol.Version);
        Assert.False(string.IsNullOrWhiteSpace(Protocol.ClientVersion));
        Assert.DoesNotContain("+", Protocol.ClientVersion);
    }
}
