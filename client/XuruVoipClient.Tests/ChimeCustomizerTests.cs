using System;
using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class ChimeCustomizerTests
{
    [Theory]
    [InlineData("Sine")]
    [InlineData("Triangle")]
    [InlineData("Square")]
    [InlineData("Sawtooth")]
    public void GenerateCustomChime_ShouldProduceValidSamples(string waveform)
    {
        // GIVEN
        int startFreq = 800;
        int endFreq = 1200;
        int attackMs = 50;
        int decayMs = 150;

        // WHEN
        float[] samples = AudioPlaybackService.GenerateCustomChime(waveform, startFreq, endFreq, attackMs, decayMs);

        // THEN
        int expectedSamplesCount = (int)(48000 * ((attackMs + decayMs) / 1000.0));
        Assert.Equal(expectedSamplesCount, samples.Length);

        // All samples should be within the bounds of [-0.15, 0.15]
        foreach (float s in samples)
        {
            Assert.True(s >= -0.15001f && s <= 0.15001f, $"Sample value {s} out of bounds");
        }

        // Verify that the signal is not silent (contains non-zero samples)
        bool hasSignal = false;
        for (int i = 0; i < samples.Length; i++)
        {
            if (Math.Abs(samples[i]) > 0.001f)
            {
                hasSignal = true;
                break;
            }
        }
        Assert.True(hasSignal, $"Waveform {waveform} generated silent buffer");
    }

    [Fact]
    public void GenerateCustomChime_Envelope_ShouldFollowAttackDecay()
    {
        // GIVEN
        int attackMs = 100;
        int decayMs = 100;
        float[] samples = AudioPlaybackService.GenerateCustomChime("Sine", 1000, 1000, attackMs, decayMs);

        // Sample at start should be very small/zero
        Assert.InRange(Math.Abs(samples[0]), 0f, 0.01f);

        // Sample around attack peak (100ms / 4800 samples) should be near maximum (0.15f)
        // Since we are at 1000Hz, a peak of sine wave will be close by
        float maxInPeakRegion = 0f;
        for (int i = 4750; i < 4850; i++)
        {
            maxInPeakRegion = Math.Max(maxInPeakRegion, Math.Abs(samples[i]));
        }
        Assert.InRange(maxInPeakRegion, 0.10f, 0.15f);

        // Sample at end should be zero or very near zero
        Assert.InRange(Math.Abs(samples[samples.Length - 1]), 0f, 0.01f);
    }
}
