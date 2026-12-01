using System;
using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class JitterBufferRobustnessTests
{
    private sealed class FakeClock
    {
        public long NowMs { get; set; } = 1000;
        public long Read() => NowMs;
    }

    private static AudioPacket Packet(ushort seq, int payloadLength = 1) =>
        new() { SequenceNumber = seq, OpusData = new byte[payloadLength] };

    [Fact]
    public void LatePacket_AfterItsSlotWasPlayed_IsDiscarded()
    {
        var clock = new FakeClock();
        var buffer = new JitterBuffer(clock.Read);
        buffer.Enqueue(Packet(10));
        buffer.Enqueue(Packet(11));
        buffer.Enqueue(Packet(12));

        Assert.Equal(10, buffer.Dequeue(out _)!.SequenceNumber);
        Assert.Equal(11, buffer.Dequeue(out _)!.SequenceNumber);

        // A duplicate or late copy of an already played packet arrives
        buffer.Enqueue(Packet(9));
        buffer.Enqueue(Packet(10));

        Assert.Equal(1, buffer.Count);
        Assert.Equal(2, buffer.DroppedStalePackets);
        Assert.Equal(12, buffer.Dequeue(out _)!.SequenceNumber);
    }

    [Fact]
    public void LatePacket_AfterItsSlotWasConcealed_IsDiscarded()
    {
        var clock = new FakeClock();
        var buffer = new JitterBuffer(clock.Read);
        buffer.Enqueue(Packet(10));
        buffer.Enqueue(Packet(12));
        buffer.Enqueue(Packet(13));

        Assert.Equal(10, buffer.Dequeue(out _)!.SequenceNumber);
        Assert.Null(buffer.Dequeue(out bool plc));
        Assert.True(plc);

        // Packet 11 arrives after PLC replaced it: playing it now would rewind the stream
        buffer.Enqueue(Packet(11));

        Assert.Equal(12, buffer.Dequeue(out _)!.SequenceNumber);
        Assert.Equal(13, buffer.Dequeue(out _)!.SequenceNumber);
    }

    [Fact]
    public void StalePacket_LeftAfterUnderflow_IsNotReplayedLater()
    {
        var clock = new FakeClock();
        var buffer = new JitterBuffer(clock.Read);
        buffer.Enqueue(Packet(1));
        buffer.Enqueue(Packet(2));
        buffer.Enqueue(Packet(3));
        for (int i = 0; i < 3; i++) Assert.NotNull(buffer.Dequeue(out _));

        // Underflow, then an old packet and new ones arrive
        Assert.Null(buffer.Dequeue(out _));
        buffer.Enqueue(Packet(2));
        buffer.Enqueue(Packet(4));
        buffer.Enqueue(Packet(5));
        buffer.Enqueue(Packet(6));

        Assert.Equal(4, buffer.Dequeue(out _)!.SequenceNumber);
    }

    [Fact]
    public void StaleDetection_HandlesSequenceWraparound()
    {
        var clock = new FakeClock();
        var buffer = new JitterBuffer(clock.Read);
        buffer.Enqueue(Packet(65534));
        buffer.Enqueue(Packet(65535));
        buffer.Enqueue(Packet(0));
        buffer.Enqueue(Packet(1));

        Assert.Equal(65534, buffer.Dequeue(out _)!.SequenceNumber);
        Assert.Equal(65535, buffer.Dequeue(out _)!.SequenceNumber);
        Assert.Equal(0, buffer.Dequeue(out _)!.SequenceNumber);

        // 65535 is older than 0 across the wrap
        buffer.Enqueue(Packet(65535));
        Assert.Equal(1, buffer.Dequeue(out _)!.SequenceNumber);
        Assert.Equal(1, buffer.DroppedStalePackets);
    }

    [Fact]
    public void Plc_IsCappedThenSkipsToNextBufferedPacket()
    {
        var clock = new FakeClock();
        var buffer = new JitterBuffer(clock.Read);
        buffer.Enqueue(Packet(100));
        buffer.Enqueue(Packet(101));
        buffer.Enqueue(Packet(102));
        Assert.Equal(100, buffer.Dequeue(out _)!.SequenceNumber);
        Assert.Equal(101, buffer.Dequeue(out _)!.SequenceNumber);
        Assert.Equal(102, buffer.Dequeue(out _)!.SequenceNumber);

        // Large gap: the next packets are far ahead of the expected sequence number
        buffer.Enqueue(Packet(103 + 500));
        buffer.Enqueue(Packet(103 + 501));
        buffer.Enqueue(Packet(103 + 502));

        // After the underflow the stream restarts at the oldest buffered packet, no PLC
        var first = buffer.Dequeue(out bool plc0);
        Assert.Equal(603, first!.SequenceNumber);
        Assert.False(plc0);

        // Now create a gap inside a running stream
        buffer.Enqueue(Packet(700));
        Assert.Equal(604, buffer.Dequeue(out _)!.SequenceNumber);
        Assert.Equal(605, buffer.Dequeue(out _)!.SequenceNumber);

        // Gap between 605 and 700: concealment is limited to MaxConsecutivePlcFrames
        int plcFrames = 0;
        AudioPacket? next = null;
        for (int i = 0; i < 50 && next == null; i++)
        {
            next = buffer.Dequeue(out bool plc);
            if (plc) plcFrames++;
        }

        Assert.NotNull(next);
        Assert.Equal(700, next!.SequenceNumber);
        Assert.Equal(JitterBuffer.MaxConsecutivePlcFrames, plcFrames);
    }

    [Fact]
    public void ShortBurst_StartsPlayingAfterBoundedWait()
    {
        var clock = new FakeClock();
        var buffer = new JitterBuffer(clock.Read);
        buffer.Enqueue(Packet(50));

        Assert.Null(buffer.Dequeue(out bool plc));
        Assert.False(plc);

        clock.NowMs += JitterBuffer.MaxBufferingWaitMs;
        var packet = buffer.Dequeue(out plc);
        Assert.NotNull(packet);
        Assert.Equal(50, packet!.SequenceNumber);
        Assert.False(plc);
    }

    [Fact]
    public void ShortBurst_StartsImmediatelyWhenEndOfTransmissionIsBuffered()
    {
        var clock = new FakeClock();
        var buffer = new JitterBuffer(clock.Read);
        buffer.Enqueue(Packet(50));
        buffer.Enqueue(Packet(51, payloadLength: 0));

        var packet = buffer.Dequeue(out _);
        Assert.NotNull(packet);
        Assert.Equal(50, packet!.SequenceNumber);

        var end = buffer.Dequeue(out _);
        Assert.NotNull(end);
        Assert.Empty(end!.OpusData);
    }

    [Fact]
    public void StreamState_IsForgottenAfterIdlePeriod()
    {
        var clock = new FakeClock();
        var buffer = new JitterBuffer(clock.Read);
        buffer.Enqueue(Packet(1000));
        buffer.Enqueue(Packet(1001));
        buffer.Enqueue(Packet(1002));
        for (int i = 0; i < 3; i++) Assert.NotNull(buffer.Dequeue(out _));

        // The sender restarts with lower sequence numbers after a pause
        clock.NowMs += JitterBuffer.StreamIdleResetMs + 1;
        buffer.Enqueue(Packet(5));
        buffer.Enqueue(Packet(6));
        buffer.Enqueue(Packet(7));

        Assert.Equal(0, buffer.DroppedStalePackets);
        Assert.Equal(5, buffer.Dequeue(out _)!.SequenceNumber);
    }

    [Fact]
    public void LongRunOfStalePackets_IsTreatedAsSequenceRestart()
    {
        var clock = new FakeClock();
        var buffer = new JitterBuffer(clock.Read);
        buffer.Enqueue(Packet(30000));
        buffer.Enqueue(Packet(30001));
        buffer.Enqueue(Packet(30002));
        for (int i = 0; i < 3; i++) Assert.NotNull(buffer.Dequeue(out _));

        // Sender restarted without any pause: every packet looks older than the last played one
        for (int i = 0; i < JitterBuffer.StaleRestartThreshold; i++)
        {
            clock.NowMs += 20;
            buffer.Enqueue(Packet((ushort)(10 + i)));
        }

        Assert.Equal(JitterBuffer.StaleRestartThreshold - 1, buffer.DroppedStalePackets);
        Assert.Equal(1, buffer.Count);
    }
}
