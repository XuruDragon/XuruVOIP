using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Concentus;
using Concentus.Enums;
using NAudio.Wave;
using Xunit;
using Xunit.Abstractions;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

/// <summary>
/// Drives the device-pulled playback pipeline deterministically: every Read is what the
/// output device would request, and decoding happens only inside those reads.
/// </summary>
public class PlaybackPullTests
{
    private const int SampleRate = 48000;
    private const int FrameSamples = 960;
    private const int Channels = 2;

    private readonly ITestOutputHelper _output;

    public PlaybackPullTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static byte[][] EncodeTone(int frames, double frequency, double amplitude = 0.3)
    {
        var encoder = OpusCodecFactory.CreateEncoder(SampleRate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
        var packets = new byte[frames][];
        var pcm = new short[FrameSamples];
        var outBuf = new byte[4000];
        for (int f = 0; f < frames; f++)
        {
            for (int i = 0; i < FrameSamples; i++)
            {
                double t = (double)(f * FrameSamples + i) / SampleRate;
                pcm[i] = (short)(Math.Sin(2 * Math.PI * frequency * t) * amplitude * short.MaxValue);
            }
            int len = encoder.Encode(pcm, FrameSamples, outBuf, outBuf.Length);
            packets[f] = outBuf.AsSpan(0, len).ToArray();
        }
        return packets;
    }

    private static AudioPlaybackService NewService()
    {
        // Chimes are disabled: the key-up chime is random noise and would make outputs differ
        return new AudioPlaybackService { EnablePttChimes = false };
    }

    private static void Send(AudioPlaybackService service, string player, byte[] opus, ushort seq)
    {
        service.ReceiveOpusFrame(player, opus, 0x00, false, null, -1.0, "", "", seq);
    }

    private sealed class StreamSource
    {
        public required string Player { get; init; }
        public required byte[][] Packets { get; init; }
        public HashSet<int> Missing { get; init; } = new();
        public int Sent;
    }

    /// <summary>
    /// Reads <paramref name="totalSampleFrames"/> stereo sample frames with the given read sizes
    /// (in samples, as the device passes them). Before each read, packets "arrive" so that each
    /// stream is three frames ahead of the audio consumed so far.
    /// </summary>
    private static float[] Render(
        AudioPlaybackService service,
        PlaybackPullSampleProvider pull,
        int totalSampleFrames,
        int[] readSizes,
        params StreamSource[] streams)
    {
        var result = new float[totalSampleFrames * Channels];
        int written = 0;
        int i = 0;
        while (written < result.Length)
        {
            int count = Math.Min(readSizes[i++ % readSizes.Length], result.Length - written);
            long framesNeeded = (pull.SampleFramesConsumed + count / Channels + FrameSamples - 1) / FrameSamples;
            foreach (var s in streams)
            {
                while (s.Sent < s.Packets.Length && s.Sent < framesNeeded + 3)
                {
                    if (!s.Missing.Contains(s.Sent))
                    {
                        Send(service, s.Player, s.Packets[s.Sent], (ushort)(s.Sent + 1));
                    }
                    s.Sent++;
                }
            }
            int read = pull.Read(result, written, count);
            Assert.Equal(count, read);
            written += read;
        }
        return result;
    }

    private static IDictionary Tracks(AudioPlaybackService service)
    {
        var field = typeof(AudioPlaybackService).GetField("_tracks", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return (IDictionary)field.GetValue(service)!;
    }

    private static T TrackProperty<T>(AudioPlaybackService service, string player, string property)
    {
        var track = Tracks(service)[player]!;
        return (T)track.GetType().GetProperty(property)!.GetValue(track)!;
    }

    private static double Energy(float[] stereo, int startFrame, int frameCount)
    {
        double sum = 0;
        for (int i = startFrame * Channels; i < (startFrame + frameCount) * Channels; i++)
        {
            sum += stereo[i] * stereo[i];
        }
        return sum;
    }

    [Theory]
    [InlineData(new[] { 960 })]
    [InlineData(new[] { 480 })]
    [InlineData(new[] { 1000 })]
    [InlineData(new[] { 4410 })]
    [InlineData(new[] { 2, 1920, 3838, 960, 4410, 1000 })]
    public void Read_AnyReadSize_ProducesTheSameSamplesAsOneFramePerRead(int[] readSizes)
    {
        var packets = EncodeTone(40, 440);
        const int totalFrames = 36 * FrameSamples;

        var referenceService = NewService();
        var referencePull = referenceService.CreatePullPipeline();
        var reference = Render(referenceService, referencePull, totalFrames, new[] { FrameSamples * Channels },
            new StreamSource { Player = "Alice", Packets = packets });

        var service = NewService();
        var pull = service.CreatePullPipeline();
        var actual = Render(service, pull, totalFrames, readSizes,
            new StreamSource { Player = "Alice", Packets = packets });

        Assert.Equal(reference, actual);
        Assert.Equal(36, pull.FramesProduced);
        Assert.Equal(0, pull.PendingSampleFrames);
    }

    [Fact]
    public void Read_ContinuousStream_HasNoGapOrStepAtFrameBoundaries()
    {
        var packets = EncodeTone(30, 440);
        var service = NewService();
        var pull = service.CreatePullPipeline();

        // Odd read size: frame boundaries fall inside reads
        var output = Render(service, pull, 28 * FrameSamples, new[] { 1000 },
            new StreamSource { Player = "Alice", Packets = packets });

        // Skip the first frames (codec warm-up), then every 20 ms slot must carry the tone
        for (int frame = 2; frame < 28; frame++)
        {
            Assert.True(Energy(output, frame * FrameSamples, FrameSamples) > 1.0, $"frame {frame} is silent");
        }

        // No discontinuity where one decoded frame ends and the next starts
        for (int frame = 3; frame < 28; frame++)
        {
            int idx = frame * FrameSamples * Channels; // left channel of the first sample of the frame
            float step = Math.Abs(output[idx] - output[idx - Channels]);
            Assert.True(step < 0.1f, $"step {step} at frame boundary {frame}");
        }
    }

    [Fact]
    public void Read_NoTrackOrEmptyJitterBuffer_ReturnsSilenceOfTheRequestedLength()
    {
        var service = NewService();
        var pull = service.CreatePullPipeline();

        var buffer = new float[4410];
        Array.Fill(buffer, 1f);
        Assert.Equal(4410, pull.Read(buffer, 0, 4410));
        Assert.All(buffer, s => Assert.Equal(0f, s));
        Assert.Equal(3, pull.FramesProduced); // 2205 sample frames need ceil(2205 / 960) frames

        // A track whose stream ended keeps returning silence
        var packets = EncodeTone(5, 440);
        Render(service, pull, 5 * FrameSamples, new[] { 1920 }, new StreamSource { Player = "Alice", Packets = packets });
        Array.Fill(buffer, 1f);
        Assert.Equal(4410, pull.Read(buffer, 0, 4410));
        Assert.Equal(4410, pull.Read(buffer, 0, 4410));
        Assert.All(buffer, s => Assert.Equal(0f, s));
        Assert.Equal(0, TrackProperty<JitterBuffer>(service, "Alice", "Jitter").Count);
    }

    [Fact]
    public void Read_SingleLostPacket_IsConcealedWithoutEndingTheTransmission()
    {
        var packets = EncodeTone(12, 440);
        var service = NewService();
        var pull = service.CreatePullPipeline();
        // Packet index 4 (sequence 5) never arrives
        var stream = new StreamSource { Player = "Alice", Packets = packets, Missing = new HashSet<int> { 4 } };

        var output = Render(service, pull, 5 * FrameSamples, new[] { 1000 }, stream);

        Assert.True(TrackProperty<bool>(service, "Alice", "IsTransmitting"));
        // The concealed slot continues the tone instead of dropping to silence
        Assert.True(Energy(output, 4 * FrameSamples, FrameSamples) > 0.5);

        Render(service, pull, 7 * FrameSamples, new[] { 1000 }, stream);
        Assert.Equal(12, pull.FramesProduced);
        Assert.Equal(0, TrackProperty<JitterBuffer>(service, "Alice", "Jitter").Count);
    }

    [Fact]
    public void Read_LongGap_ConcealsAtMostFourFramesThenSkipsToTheNextPacket()
    {
        var packets = EncodeTone(16, 440);
        var service = NewService();
        var pull = service.CreatePullPipeline();
        for (int i = 0; i < 3; i++) Send(service, "Alice", packets[i], (ushort)(i + 1));
        // Sequences 4 to 9 are lost, 10 to 14 are buffered
        for (int i = 9; i < 14; i++) Send(service, "Alice", packets[i], (ushort)(i + 1));
        var jitter = TrackProperty<JitterBuffer>(service, "Alice", "Jitter");

        var buffer = new float[FrameSamples * Channels];
        for (int f = 0; f < 3 + JitterBuffer.MaxConsecutivePlcFrames; f++)
        {
            pull.Read(buffer, 0, buffer.Length);
        }
        // Three packets played and four frames concealed: sequence 10 is still buffered
        Assert.Equal(5, jitter.Count);
        Assert.True(TrackProperty<bool>(service, "Alice", "IsTransmitting"));

        pull.Read(buffer, 0, buffer.Length);
        // Concealment budget exhausted: the gap is skipped and sequence 10 is played
        Assert.Equal(4, jitter.Count);
    }

    [Fact]
    public void Read_TwoTracks_AreMixedSampleBySample()
    {
        var toneA = EncodeTone(20, 440);
        var toneB = EncodeTone(20, 660, 0.2);
        const int totalFrames = 18 * FrameSamples;
        var sizes = new[] { 4410 };

        var serviceA = NewService();
        var a = Render(serviceA, serviceA.CreatePullPipeline(), totalFrames, sizes, new StreamSource { Player = "A", Packets = toneA });
        var serviceB = NewService();
        var b = Render(serviceB, serviceB.CreatePullPipeline(), totalFrames, sizes, new StreamSource { Player = "B", Packets = toneB });

        var service = NewService();
        var mixed = Render(service, service.CreatePullPipeline(), totalFrames, sizes,
            new StreamSource { Player = "A", Packets = toneA },
            new StreamSource { Player = "B", Packets = toneB });

        Assert.True(Energy(a, 2 * FrameSamples, 16 * FrameSamples) > 1.0 && Energy(b, 2 * FrameSamples, 16 * FrameSamples) > 0.5);
        for (int i = 0; i < mixed.Length; i++)
        {
            Assert.Equal(a[i] + b[i], mixed[i], 5);
        }
    }

    [Fact]
    public void Read_AfterRemovePlayer_TheRemovedTrackNoLongerContributes()
    {
        var toneA = EncodeTone(24, 440);
        var toneB = EncodeTone(24, 660, 0.2);
        var sizes = new[] { 1920 };

        var serviceB = NewService();
        var pullB = serviceB.CreatePullPipeline();
        var bOnly = Render(serviceB, pullB, 20 * FrameSamples, sizes, new StreamSource { Player = "B", Packets = toneB });

        var service = NewService();
        var pull = service.CreatePullPipeline();
        var streamA = new StreamSource { Player = "A", Packets = toneA };
        var streamB = new StreamSource { Player = "B", Packets = toneB };
        Render(service, pull, 10 * FrameSamples, sizes, streamA, streamB);

        service.RemovePlayer("A");
        Assert.False(Tracks(service).Contains("A"));

        // Only B is fed from now on: the output is B alone
        var after = Render(service, pull, 10 * FrameSamples, sizes, streamB);
        for (int i = 0; i < after.Length; i++)
        {
            Assert.Equal(bOnly[10 * FrameSamples * Channels + i], after[i], 5);
        }
    }

    [Fact]
    public void Read_TenSecondsOfAudio_ConsumesExactlyTenSecondsOfFrames()
    {
        const int seconds = 10;
        const int frames = seconds * SampleRate / FrameSamples;
        var packets = EncodeTone(frames, 440);
        var service = NewService();
        var pull = service.CreatePullPipeline();

        // Irregular read sizes, as a device or a resampler could request them
        var random = new Random(1234);
        var sizes = new int[64];
        for (int i = 0; i < sizes.Length; i++) sizes[i] = 2 * random.Next(1, 5000);

        Render(service, pull, seconds * SampleRate, sizes, new StreamSource { Player = "Alice", Packets = packets });

        Assert.Equal(frames, pull.FramesProduced);
        Assert.Equal(seconds * SampleRate, pull.SampleFramesConsumed);
        Assert.Equal(0, pull.PendingSampleFrames);
        // Every packet was played exactly once, none was dropped or concealed
        var jitter = TrackProperty<JitterBuffer>(service, "Alice", "Jitter");
        Assert.Equal(0, jitter.Count);
        Assert.Equal(0, jitter.DroppedStalePackets);
        Assert.True(TrackProperty<bool>(service, "Alice", "IsTransmitting"));
    }

    private sealed class SilenceProvider : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);

        public int Read(float[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            return count;
        }
    }

    [Fact]
    public void Read_ProducedFramesAlwaysCoverTheConsumedAudioWithLessThanOneFrameAhead()
    {
        int produced = 0;
        var pull = new PlaybackPullSampleProvider(new SilenceProvider(), FrameSamples, () => produced++);
        var random = new Random(42);
        var buffer = new float[20000];
        long consumed = 0;

        for (int i = 0; i < 5000; i++)
        {
            int count = 2 * random.Next(1, buffer.Length / 2);
            pull.Read(buffer, 0, count);
            consumed += count / Channels;

            long producedSamples = (long)produced * FrameSamples;
            Assert.True(producedSamples >= consumed);
            Assert.True(producedSamples - consumed < FrameSamples);
        }
        Assert.Equal((consumed + FrameSamples - 1) / FrameSamples, produced);
    }

    [Fact]
    public void Read_IdleTracks_DoesNotAllocate()
    {
        var packets = EncodeTone(6, 440);
        var service = NewService();
        var pull = service.CreatePullPipeline();
        var stream = new StreamSource { Player = "Alice", Packets = packets };
        var streamB = new StreamSource { Player = "Bob", Packets = packets };
        // Play both streams to the end, then warm up the idle path
        Render(service, pull, 20 * FrameSamples, new[] { 1920 }, stream, streamB);

        var buffer = new float[FrameSamples * Channels];
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++)
        {
            pull.Read(buffer, 0, buffer.Length);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // A per-read allocation would cost at least a few dozen bytes on each of the 500 reads. A one-off
        // allocation from a time-based state change (idle reset on a slow, loaded machine) is tolerated.
        Assert.True(allocated < 500 * 16, $"Idle reads allocated {allocated} bytes over 500 reads");
    }

    [Fact]
    public void Read_ActiveTrack_AllocationPerFrameIsBounded()
    {
        var packets = EncodeTone(300, 440);
        var service = NewService();
        var pull = service.CreatePullPipeline();
        var stream = new StreamSource { Player = "Alice", Packets = packets };
        Render(service, pull, 50 * FrameSamples, new[] { 1920 }, stream);

        long before = GC.GetAllocatedBytesForCurrentThread();
        Render(service, pull, 200 * FrameSamples, new[] { 1920 }, stream);
        // Render allocates its result array (one stereo float frame per 20 ms frame): not part of playback
        long renderOutputBytes = 200L * FrameSamples * Channels * sizeof(float);
        long perFrame = (GC.GetAllocatedBytesForCurrentThread() - before - renderOutputBytes) / 200;

        // Baseline: the Concentus decoder allocates internally on every decode
        var decoder = OpusCodecFactory.CreateDecoder(SampleRate, 1);
        var pcm = new short[5760];
        for (int i = 0; i < 50; i++) decoder.Decode(packets[i], pcm, pcm.Length, false);
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 50; i < 250; i++) decoder.Decode(packets[i], pcm, pcm.Length, false);
        long decoderPerFrame = (GC.GetAllocatedBytesForCurrentThread() - before) / 200;

        _output.WriteLine($"Allocated bytes per active 20 ms frame: {perFrame} (Opus decoder alone: {decoderPerFrame})");

        // Besides the decoder, only the packet object created on arrival is allocated per frame
        Assert.True(perFrame - decoderPerFrame < 1024, $"{perFrame} bytes per frame, decoder {decoderPerFrame}");
    }

    [Fact]
    public void CatchUpIfStalled_DeviceStoppedReading_AdvancesPlaybackByTheElapsedTime()
    {
        long now = 0;
        int produced = 0;
        var pull = new PlaybackPullSampleProvider(new SilenceProvider(), FrameSamples, () => produced++, () => now);

        now = 100;
        Assert.Equal(0, pull.CatchUpIfStalled(500, 1000));
        Assert.Equal(0, produced);

        // The device has not read for 600 ms: 600 ms of frames are produced and discarded
        now = 600;
        Assert.Equal(600 * SampleRate / 1000, pull.CatchUpIfStalled(500, 1000));
        Assert.Equal(30, produced);

        // Still stalled: only the time since the last catch-up is owed
        now = 850;
        Assert.Equal(250 * SampleRate / 1000, pull.CatchUpIfStalled(500, 1000));

        // The device reads again: the watchdog stays idle
        var buffer = new float[FrameSamples * Channels];
        now = 900;
        pull.Read(buffer, 0, buffer.Length);
        now = 1200;
        Assert.Equal(0, pull.CatchUpIfStalled(500, 1000));
    }

    [Fact]
    public void Read_TranscriptionChunksOfOneSpeaker_AreRaisedInProductionOrderOnTheReadingThread()
    {
        // 12 s of a 440 Hz tone whose amplitude grows with time: later chunks are louder.
        // A full chunk is 80000 samples at 16 kHz = 250 frames, so 600 frames give two full
        // chunks, then the end of transmission flushes the last 100 frames.
        const int frames = 600;
        var encoder = OpusCodecFactory.CreateEncoder(SampleRate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
        var packets = new byte[frames + 1][];
        var pcm = new short[FrameSamples];
        var outBuf = new byte[4000];
        for (int f = 0; f < frames; f++)
        {
            double amplitude = 0.02 + 0.5 * f / frames;
            for (int i = 0; i < FrameSamples; i++)
            {
                double t = (double)(f * FrameSamples + i) / SampleRate;
                pcm[i] = (short)(Math.Sin(2 * Math.PI * 440 * t) * amplitude * short.MaxValue);
            }
            int len = encoder.Encode(pcm, FrameSamples, outBuf, outBuf.Length);
            packets[f] = outBuf.AsSpan(0, len).ToArray();
        }
        packets[frames] = Array.Empty<byte>(); // end of transmission

        var service = NewService();
        service.EnableStt = true;
        var pull = service.CreatePullPipeline();
        var received = new List<(string Player, float[] Samples, int ThreadId)>();
        service.SttAudioChunkReady += (player, samples, _) =>
            received.Add((player, samples, Environment.CurrentManagedThreadId));

        Render(service, pull, (frames + 4) * FrameSamples, new[] { 4410 },
            new StreamSource { Player = "Alice", Packets = packets });

        Assert.Equal(3, received.Count);
        Assert.Equal(new[] { 80000, 80000, 100 * FrameSamples / 3 }, received.ConvertAll(c => c.Samples.Length).ToArray());
        Assert.All(received, c => Assert.Equal("Alice", c.Player));
        // Raised synchronously on the thread that pulled the audio, outside the playback lock
        Assert.All(received, c => Assert.Equal(Environment.CurrentManagedThreadId, c.ThreadId));

        static double Rms(float[] s)
        {
            double sum = 0;
            foreach (var v in s) sum += v * v;
            return Math.Sqrt(sum / s.Length);
        }
        Assert.True(Rms(received[0].Samples) < Rms(received[1].Samples));
        Assert.True(Rms(received[1].Samples) < Rms(received[2].Samples));
    }

    [Fact]
    public void Read_LocalChimeTrack_IsPlayedWithoutAnyPacket()
    {
        var service = new AudioPlaybackService();
        var pull = service.CreatePullPipeline();
        service.PlayOutgoingHailFeedback();

        var buffer = new float[4410];
        pull.Read(buffer, 0, buffer.Length);
        Assert.True(Energy(buffer, 0, buffer.Length / Channels) > 0.1);
    }
}
