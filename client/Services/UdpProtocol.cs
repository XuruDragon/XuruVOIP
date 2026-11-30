using System;
using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace XuruVoipClient.Services;

/// <summary>A relayed audio packet (type 0x02) after parsing and sender resolution.</summary>
public sealed class RelayedAudioPacket
{
    public ushort Sequence { get; init; }
    public byte AudioType { get; init; }
    public ushort Sid { get; init; }
    public string SenderName { get; init; } = "";
    public ProximityMetadata? Metadata { get; init; }
    public byte[] Opus { get; init; } = Array.Empty<byte>();
}

/// <summary>A register reject packet (type 0x12).</summary>
public readonly record struct RegisterReject(byte Reason, byte MinProtocol, byte MaxProtocol);

/// <summary>
/// Pure build and parse functions for the UDP audio channel (protocol v2, little-endian).
/// See doc/protocol.md section 2.
/// </summary>
public static class UdpProtocol
{
    public const byte TypeAudio = 0x01;
    public const byte TypeRelayedAudio = 0x02;
    public const byte TypeRegister = 0x10;
    public const byte TypeRegisterAck = 0x11;
    public const byte TypeRegisterReject = 0x12;
    public const byte TypePing = 0x20;
    public const byte TypePong = 0x21;

    public const byte RejectInvalidTicket = 1;
    public const byte RejectUnsupportedProtocol = 2;
    public const byte RejectBoundElsewhere = 3;

    public const byte AudioTypeProximity = 0x00;

    public const int TicketLength = 32;
    public const int RegisterLength = 1 + 1 + 2 + TicketLength;
    public const int MaxPingPayload = 64;

    /// <summary>[0x10] [protocol u8] [sid u16 LE] [ticket 32 bytes ASCII, zero padded or truncated]</summary>
    public static byte[] BuildRegister(byte protocol, ushort sid, string ticket)
    {
        var packet = new byte[RegisterLength];
        packet[0] = TypeRegister;
        packet[1] = protocol;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2, 2), sid);
        byte[] ticketBytes = Encoding.ASCII.GetBytes(ticket ?? "");
        Buffer.BlockCopy(ticketBytes, 0, packet, 4, Math.Min(ticketBytes.Length, TicketLength));
        return packet;
    }

    /// <summary>[0x01] [seq u16 LE] [audio_type u8] [opus payload]</summary>
    public static byte[] BuildAudio(ushort seq, byte audioType, ReadOnlySpan<byte> opus)
    {
        var packet = new byte[4 + opus.Length];
        packet[0] = TypeAudio;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(1, 2), seq);
        packet[3] = audioType;
        opus.CopyTo(packet.AsSpan(4));
        return packet;
    }

    /// <summary>[0x20] [payload, 0..64 bytes]</summary>
    public static byte[] BuildPing(ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MaxPingPayload)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), $"Ping payload must not exceed {MaxPingPayload} bytes");
        }
        var packet = new byte[1 + payload.Length];
        packet[0] = TypePing;
        payload.CopyTo(packet.AsSpan(1));
        return packet;
    }

    /// <summary>True when <paramref name="data"/> is a pong (0x21) echoing exactly <paramref name="payload"/>.</summary>
    public static bool IsPongFor(ReadOnlySpan<byte> data, ReadOnlySpan<byte> payload) =>
        data.Length == 1 + payload.Length && data[0] == TypePong && data.Slice(1).SequenceEqual(payload);

    public static bool IsRegisterAck(ReadOnlySpan<byte> data) => data.Length >= 1 && data[0] == TypeRegisterAck;

    /// <summary>[0x12] [reason u8] [min_protocol u8] [max_protocol u8]</summary>
    public static bool TryParseRegisterReject(ReadOnlySpan<byte> data, out RegisterReject reject)
    {
        if (data.Length >= 4 && data[0] == TypeRegisterReject)
        {
            reject = new RegisterReject(data[1], data[2], data[3]);
            return true;
        }
        reject = default;
        return false;
    }

    /// <summary>
    /// Parses a relayed audio packet:
    /// [0x02] [seq u16] [audio_type u8] [sid u16] {sid == 0: [name_len u8] [name]}
    /// {audio_type == 0x00: [spatial u8] [distance f32] [max_range f32] {spatial: [x f32] [y f32] [z f32]}} [opus].
    /// Returns false for malformed packets, unknown sids, empty inline names and non-finite floats.
    /// </summary>
    public static bool TryParseRelayedAudio(ReadOnlySpan<byte> data, PlayerSessionMap sessions, out RelayedAudioPacket? packet)
    {
        packet = null;
        if (data.Length < 6 || data[0] != TypeRelayedAudio) return false;

        ushort seq = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(1, 2));
        byte audioType = data[3];
        ushort sid = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(4, 2));
        int offset = 6;

        string senderName;
        if (sid == 0)
        {
            if (data.Length < offset + 1) return false;
            int nameLen = data[offset];
            offset++;
            if (nameLen == 0 || data.Length < offset + nameLen) return false;
            senderName = Encoding.UTF8.GetString(data.Slice(offset, nameLen));
            offset += nameLen;
        }
        else if (!sessions.TryGetName(sid, out senderName))
        {
            return false;
        }

        ProximityMetadata? metadata = null;
        if (audioType == AudioTypeProximity)
        {
            if (data.Length < offset + 9) return false;
            bool spatial = data[offset] != 0;
            float distance = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset + 1, 4));
            float maxRange = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset + 5, 4));
            if (!float.IsFinite(distance) || !float.IsFinite(maxRange)) return false;
            metadata = new ProximityMetadata { SpatialEnabled = spatial, Distance = distance, MaxRange = maxRange };
            offset += 9;

            if (spatial)
            {
                if (data.Length < offset + 12) return false;
                float x = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset, 4));
                float y = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset + 4, 4));
                float z = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset + 8, 4));
                if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return false;
                metadata.SpeakerX = x;
                metadata.SpeakerY = y;
                metadata.SpeakerZ = z;
                offset += 12;
            }
        }

        packet = new RelayedAudioPacket
        {
            Sequence = seq,
            AudioType = audioType,
            Sid = sid,
            SenderName = senderName,
            Metadata = metadata,
            Opus = data.Slice(offset).ToArray()
        };
        return true;
    }

    /// <summary>
    /// True when <paramref name="remote"/> designates the same address and port as <paramref name="expected"/>.
    /// IPv4-mapped IPv6 addresses are compared as IPv4.
    /// </summary>
    public static bool IsSameEndpoint(IPEndPoint? remote, IPEndPoint? expected)
    {
        if (remote == null || expected == null) return false;
        if (remote.Port != expected.Port) return false;
        return Normalize(remote.Address).Equals(Normalize(expected.Address));
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
