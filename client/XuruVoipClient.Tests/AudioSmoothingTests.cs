using System;
using NAudio.Wave;
using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

/// <summary>Click-free parameter changes, output limiting and VAD smoothing.</summary>
public class AudioSmoothingTests
{
    private sealed class ConstantMonoProvider(float value) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 1);

        public int Read(float[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++) buffer[offset + i] = value;
            return count;
        }
    }

    private sealed class ArrayStereoProvider(float[] samples) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            int n = Math.Min(count, samples.Length);
            Array.Copy(samples, 0, buffer, offset, n);
            return n;
        }
    }

    private static float MaxStep(float[] samples, int start, int end)
    {
        float max = 0f;
        for (int i = start + 1; i < end; i++)
        {
            max = Math.Max(max, Math.Abs(samples[i] - samples[i - 1]));
        }
        return max;
    }

    // ---- Peak limiter -------------------------------------------------------------------

    [Fact]
    public void PeakLimiter_LeavesSignalsBelowThresholdUnchanged()
    {
        var limiter = new PeakLimiter(48000);
        var samples = new float[960];
        for (int i = 0; i < samples.Length; i++) samples[i] = 0.5f * MathF.Sin(i * 0.05f);
        var expected = (float[])samples.Clone();

        limiter.Process(samples, 2);

        Assert.Equal(expected, samples);
        Assert.Equal(1f, limiter.CurrentGain);
    }

    [Fact]
    public void PeakLimiter_KeepsSummedSpeakersBelowFullScale()
    {
        var limiter = new PeakLimiter(48000, threshold: 0.95f);
        var samples = new float[4800];
        for (int i = 0; i < samples.Length; i++) samples[i] = 1.8f * MathF.Sin(i * 0.03f);

        limiter.Process(samples, 2);

        foreach (var s in samples)
        {
            Assert.InRange(s, -0.95f - 1e-5f, 0.95f + 1e-5f);
        }
        Assert.True(limiter.CurrentGain < 1f);
    }

    [Fact]
    public void PeakLimiter_ReleasesBackToUnityGain()
    {
        var limiter = new PeakLimiter(48000, releaseMs: 50f);
        var loud = new float[] { 2f, 2f };
        limiter.Process(loud, 2);
        Assert.True(limiter.CurrentGain < 0.5f);

        var quiet = new float[48000 * 2];
        Array.Fill(quiet, 0.1f);
        limiter.Process(quiet, 2);

        Assert.Equal(1f, limiter.CurrentGain);
        Assert.Equal(0.1f, quiet[^1]);
    }

    [Fact]
    public void SoftLimiterSampleProvider_LimitsSourceOutput()
    {
        var source = new ArrayStereoProvider(new float[] { 1.5f, -1.5f, 0.2f, 0.2f });
        var provider = new SoftLimiterSampleProvider(source);
        var buffer = new float[4];

        int read = provider.Read(buffer, 0, 4);

        Assert.Equal(4, read);
        Assert.True(Math.Abs(buffer[0]) <= 0.95f + 1e-5f);
        Assert.True(Math.Abs(buffer[1]) <= 0.95f + 1e-5f);
        Assert.Equal(provider.WaveFormat, source.WaveFormat);
    }

    // ---- Pitch shifter crossfade --------------------------------------------------------

    [Theory]
    [InlineData(0.0)]
    [InlineData(1000.0)]
    [InlineData(2048.0)]
    [InlineData(4096.0)]
    [InlineData(7000.5)]
    public void PitchShifter_HeadWeights_AreComplementary(double distance)
    {
        const int size = 8192;
        float w1 = PitchShifter.HeadWeight(distance, size);
        float w2 = PitchShifter.HeadWeight((distance + size / 2) % size, size);

        Assert.InRange(w1 + w2, 0.9999f, 1.0001f);
    }

    [Fact]
    public void PitchShifter_HeadWeight_IsZeroAtWritePointerAndOneHalfBufferAway()
    {
        Assert.InRange(PitchShifter.HeadWeight(0, 8192), 0f, 1e-6f);
        Assert.InRange(PitchShifter.HeadWeight(8191.999, 8192), 0f, 1e-6f);
        Assert.InRange(PitchShifter.HeadWeight(4096, 8192), 0.9999f, 1f);
    }

    [Fact]
    public void PitchShifter_OutputHasNoDiscontinuityOnSmoothInput()
    {
        var shifter = new PitchShifter();
        var buffer = new float[48000 * 2];
        for (int i = 0; i < buffer.Length; i++) buffer[i] = 0.5f * MathF.Sin(2f * MathF.PI * 50f * i / 48000f);

        shifter.Process(buffer, buffer.Length, 0.7f);

        // A 50 Hz tone at 0.5 amplitude moves by less than 0.01 per sample; a crossfade jump would be far larger
        Assert.True(MaxStep(buffer, 9000, buffer.Length) < 0.02f);
    }

    [Fact]
    public void RingModulator_CarrierIsContinuousAcrossPhaseWrap()
    {
        var ring = new RingModulator();
        float previous = 0f;
        float maxStep = 0f;
        for (int i = 0; i < 48000 * 2; i++)
        {
            float v = ring.Process(1f, 85.5f, 48000f, 1f);
            if (i > 0) maxStep = Math.Max(maxStep, Math.Abs(v - previous));
            previous = v;
        }

        // 85.5 Hz carrier: maximum slope is 2*pi*85.5/48000 per sample
        Assert.True(maxStep < 0.02f);
    }

    // ---- HRTF pan smoothing -------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HrtfProvider_PanJump_IsSmoothedOverSeveralMilliseconds(bool enableHrtf)
    {
        var provider = new HrtfBinauralSampleProvider(new ConstantMonoProvider(0.5f)) { Pan = -1f, EnableHrtf = enableHrtf };
        var block = new float[960];
        provider.Read(block, 0, block.Length);
        provider.Read(block, 0, block.Length);
        float leftBefore = block[^2];

        provider.Pan = 1f;
        provider.Read(block, 0, block.Length);

        // The first sample after the jump stays close to the previous left level
        Assert.True(Math.Abs(block[0] - leftBefore) < 0.05f);
        Assert.True(MaxStep(EveryOther(block, 0), 0, block.Length / 2) < 0.05f);

        // After enough time the new position is reached
        for (int i = 0; i < 20; i++) provider.Read(block, 0, block.Length);
        Assert.InRange(provider.SmoothedPan, 0.999f, 1f);
    }

    private static float[] EveryOther(float[] interleaved, int channel)
    {
        var result = new float[interleaved.Length / 2];
        for (int i = 0; i < result.Length; i++) result[i] = interleaved[i * 2 + channel];
        return result;
    }

    // ---- Environmental and intercom filters ---------------------------------------------

    [Fact]
    public void EnvironmentalFilter_ZoneChange_DoesNotStepTheOutput()
    {
        var filter = new EnvironmentalAcousticFilter();
        var block = new float[960];
        filter.UpdateZoneInfo("bunker_a", "bunker_a", enableEnvironmentalAcoustics: true);
        for (int n = 0; n < 50; n++)
        {
            Array.Fill(block, 0.2f);
            filter.Process(block, block.Length);
        }
        float last = block[^1];

        // Moving into a cave changes the reverb delay while the wet mix is active
        filter.UpdateZoneInfo("cave_b", "cave_b", enableEnvironmentalAcoustics: true);
        Array.Fill(block, 0.2f);
        filter.Process(block, block.Length);

        Assert.True(Math.Abs(block[0] - last) < 0.02f);
        Assert.True(MaxStep(block, 0, block.Length) < 0.02f);
    }

    [Fact]
    public void EnvironmentalFilter_LeavingReverbZone_FadesTheTailOut()
    {
        var filter = new EnvironmentalAcousticFilter();
        var block = new float[960];
        filter.UpdateZoneInfo("hangar_a", "hangar_a", enableEnvironmentalAcoustics: true);
        for (int n = 0; n < 50; n++)
        {
            Array.Fill(block, 0.2f);
            filter.Process(block, block.Length);
        }
        float last = block[^1];

        filter.UpdateZoneInfo("open_field", "open_field", enableEnvironmentalAcoustics: true);
        Array.Fill(block, 0.2f);
        filter.Process(block, block.Length);

        Assert.True(Math.Abs(block[0] - last) < 0.02f);

        // Eventually the reverb is fully off and the dry signal passes unchanged
        for (int n = 0; n < 100; n++)
        {
            Array.Fill(block, 0.2f);
            filter.Process(block, block.Length);
        }
        Assert.InRange(block[^1], 0.199f, 0.201f);
    }

    [Fact]
    public void IntercomFilter_CriticalPowerResync_IsCrossfaded()
    {
        var filter = new IntercomDspFilter();
        var output = new float[48000];
        var block = new float[960];
        int pos = 0;
        long n = 0;
        while (pos < output.Length)
        {
            for (int i = 0; i < block.Length; i++, n++) block[i] = 0.05f * MathF.Sin(2f * MathF.PI * 100f * n / 48000f);
            filter.Process(block, block.Length, IntercomDegradationState.CriticalPower);
            Array.Copy(block, 0, output, pos, block.Length);
            pos += block.Length;
        }

        // The read pointer is resynchronised several times per second; without a crossfade
        // each resync is a step far larger than the per-sample slope of the signal
        Assert.True(MaxStep(output, 1, output.Length) < 0.06f);
    }

    // ---- VAD hangover and pre-roll ------------------------------------------------------

    [Fact]
    public void VadGate_StaysOpenDuringHangoverThenCloses()
    {
        var gate = new VadHangoverGate(hangoverFrames: 3);
        Assert.False(gate.Update(false));
        Assert.True(gate.Update(true));

        Assert.True(gate.Update(false));
        Assert.True(gate.Update(false));
        Assert.True(gate.Update(false));
        Assert.False(gate.Update(false));
    }

    [Fact]
    public void VadGate_ShortPauseDoesNotEndTransmission()
    {
        var gate = new VadHangoverGate();
        gate.Update(true);
        for (int i = 0; i < VadHangoverGate.DefaultHangoverFrames; i++)
        {
            Assert.True(gate.Update(false));
        }
        // Speech resumes within the hangover: the gate never closed
        Assert.True(gate.Update(true));
        Assert.True(gate.IsOpen);
    }

    [Fact]
    public void VadGate_ResetClosesImmediately()
    {
        var gate = new VadHangoverGate();
        gate.Update(true);
        gate.Reset();
        Assert.False(gate.IsOpen);
        Assert.False(gate.Update(false));
    }

    [Fact]
    public void PreRollBuffer_KeepsMostRecentFramesOldestFirst()
    {
        var preRoll = new PcmPreRollBuffer(capacity: 2, frameSamples: 3);
        preRoll.Push(new short[] { 1, 1, 1 });
        preRoll.Push(new short[] { 2, 2, 2 });
        preRoll.Push(new short[] { 3, 3, 3 });

        Assert.Equal(2, preRoll.Count);
        Assert.Equal(new short[] { 2, 2, 2 }, preRoll.Get(0));
        Assert.Equal(new short[] { 3, 3, 3 }, preRoll.Get(1));

        preRoll.Clear();
        Assert.Equal(0, preRoll.Count);
    }

    [Fact]
    public void PreRollBuffer_CopiesFrames()
    {
        var preRoll = new PcmPreRollBuffer(capacity: 1, frameSamples: 2);
        var frame = new short[] { 5, 6 };
        preRoll.Push(frame);
        frame[0] = 99;

        Assert.Equal(new short[] { 5, 6 }, preRoll.Get(0));
    }
}
