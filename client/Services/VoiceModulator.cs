using System;

namespace XuruVoipClient.Services;

/// <summary>
/// Real-time time-domain Pitch Shifter using two overlapping cross-fading delay lines.
/// </summary>
public class PitchShifter
{
    private readonly float[] _delayBuffer;
    private int _writePtr = 0;
    private double _readPtr1 = 0;
    private double _readPtr2 = 0;
    private readonly int _bufSize;
    private readonly int _halfBufSize;

    public PitchShifter(int size = 8192)
    {
        _bufSize = size;
        _halfBufSize = size / 2;
        _delayBuffer = new float[size];
        _readPtr1 = 0;
        _readPtr2 = _halfBufSize;
    }

    public void Process(float[] buffer, int count, float pitchFactor)
    {
        if (Math.Abs(pitchFactor - 1.0f) < 0.02f) return;

        for (int i = 0; i < count; i++)
        {
            float inSample = buffer[i];
            _delayBuffer[_writePtr] = inSample;

            int rp1 = (int)_readPtr1 % _bufSize;
            int rp2 = (int)_readPtr2 % _bufSize;

            float s1 = _delayBuffer[rp1];
            float s2 = _delayBuffer[rp2];

            // Each read head is faded out while it crosses the write pointer (where the delay
            // line is discontinuous). The heads are half a buffer apart, so the two weights
            // always sum to 1 and the crossfade has no jump.
            double dist1 = (_readPtr1 - _writePtr + _bufSize) % _bufSize;
            float w1 = HeadWeight(dist1, _bufSize);

            // Compute output sample
            float outSample = s1 * w1 + s2 * (1.0f - w1);
            buffer[i] = outSample;

            _writePtr = (_writePtr + 1) % _bufSize;
            _readPtr1 = (_readPtr1 + pitchFactor) % _bufSize;
            _readPtr2 = (_readPtr2 + pitchFactor) % _bufSize;
        }
    }

    /// <summary>
    /// Hann crossfade weight of a read head located <paramref name="distance"/> samples ahead of
    /// the write pointer: 0 at the write pointer, 1 half a buffer away. For two heads half a buffer
    /// apart the weights are sin^2 and cos^2 of the same angle, so they sum to 1.
    /// </summary>
    internal static float HeadWeight(double distance, int bufferSize)
    {
        double s = Math.Sin(Math.PI * distance / bufferSize);
        return (float)(s * s);
    }
}

/// <summary>
/// Multiplies the audio signal by a carrier wave to produce metallic, robotic sci-fi tones.
/// </summary>
public class RingModulator
{
    // Carrier phase in radians. Accumulating the phase keeps the carrier continuous when the
    // frequency changes and when the phase wraps (non-integer frequencies).
    private double _phase = 0;

    public float Process(float sample, float freq, float sampleRate, float mix)
    {
        double carrier = Math.Sin(_phase);
        _phase += 2.0 * Math.PI * freq / sampleRate;
        if (_phase >= 2.0 * Math.PI) _phase -= 2.0 * Math.PI * Math.Floor(_phase / (2.0 * Math.PI));
        return (float)((1.0f - mix) * sample + mix * (sample * carrier));
    }
}

/// <summary>
/// Comb filter with an LFO-modulated delay line to produce sweeping swoosh effects.
/// </summary>
public class Flanger
{
    private readonly float[] _delayBuffer = new float[4800]; // 100ms max delay at 48kHz
    private int _writePtr = 0;
    // LFO phase in radians, accumulated so the delay sweep stays continuous for any rate
    private double _lfoPhase = 0;

    public float Process(float sample, float sampleRate, float depth, float rate, float feedback)
    {
        _delayBuffer[_writePtr] = sample;

        // LFO sine wave (-1 to 1)
        double lfoVal = Math.Sin(_lfoPhase);
        _lfoPhase += 2.0 * Math.PI * rate / sampleRate;
        if (_lfoPhase >= 2.0 * Math.PI) _lfoPhase -= 2.0 * Math.PI * Math.Floor(_lfoPhase / (2.0 * Math.PI));

        // Map LFO to delay between 1ms and 5ms (48 to 240 samples)
        double delaySamples = 48 + (lfoVal + 1.0) * 0.5 * 192;
        double readPtr = (_writePtr - delaySamples + _delayBuffer.Length) % _delayBuffer.Length;

        int r1 = (int)readPtr;
        int r2 = (r1 + 1) % _delayBuffer.Length;
        float frac = (float)(readPtr - r1);

        // Linear interpolation
        float delayedSample = _delayBuffer[r1] * (1.0f - frac) + _delayBuffer[r2] * frac;

        // Mix dry + wet
        float output = sample + depth * delayedSample;

        // Feedback
        _delayBuffer[_writePtr] = Math.Clamp(sample + feedback * delayedSample, -1.0f, 1.0f);
        _writePtr = (_writePtr + 1) % _delayBuffer.Length;

        return output;
    }
}

/// <summary>
/// Coordinator class for applying voice changer presets and custom pitch modifications.
/// </summary>
public class VoiceModulator
{
    private const int SampleRate = 48000;
    private readonly PitchShifter _pitchShifter = new();
    private readonly RingModulator _ringMod = new();
    private readonly Flanger _flanger = new();
    private readonly Random _random = new();

    public void ProcessCustom(
        float[] buffer,
        int count,
        float pitchFactor,
        float ringModFreq,
        float ringModMix,
        float flangerDepth,
        float flangerRate,
        float flangerFeedback,
        bool bitcrushEnabled,
        int bitcrushBits)
    {
        // 1. Pitch shifting
        if (Math.Abs(pitchFactor - 1.0f) >= 0.02f)
        {
            _pitchShifter.Process(buffer, count, pitchFactor);
        }

        // 2. Inline Sample Processing
        for (int i = 0; i < count; i++)
        {
            float sample = buffer[i];

            // Ring Modulator
            if (ringModMix > 0f)
            {
                sample = _ringMod.Process(sample, ringModFreq, SampleRate, ringModMix);
            }

            // Flanger
            if (flangerDepth > 0f)
            {
                sample = _flanger.Process(sample, SampleRate, flangerDepth, flangerRate, flangerFeedback);
            }

            // Bitcrush
            if (bitcrushEnabled && bitcrushBits >= 2 && bitcrushBits <= 16)
            {
                float maxVal = MathF.Pow(2f, bitcrushBits - 1);
                sample = MathF.Round(sample * maxVal) / maxVal;
            }

            buffer[i] = sample;
        }
    }

    public void Process(float[] buffer, int count, string changerType, float pitchFactor)
    {
        if (string.IsNullOrEmpty(changerType) || changerType.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        switch (changerType.ToLowerInvariant())
        {
            case "pitchshift":
                _pitchShifter.Process(buffer, count, pitchFactor);
                break;

            case "alien":
                // Very deep voice + Ring Modulation + Flanger
                _pitchShifter.Process(buffer, count, 0.65f);
                for (int i = 0; i < count; i++)
                {
                    float sample = buffer[i];
                    sample = _ringMod.Process(sample, 85f, SampleRate, 0.3f);
                    sample = _flanger.Process(sample, SampleRate, 0.45f, 0.6f, 0.25f);
                    buffer[i] = sample;
                }
                break;

            case "cyborg":
                // Slightly metallic deep voice + Bitcrusher + Saturation
                _pitchShifter.Process(buffer, count, 0.82f);
                for (int i = 0; i < count; i++)
                {
                    float sample = buffer[i];
                    sample = _ringMod.Process(sample, 65f, SampleRate, 0.35f);
                    
                    // Soft saturation (tanh distortion)
                    sample = (float)Math.Tanh(sample * 1.5f) * 0.9f;

                    // Bitcrushing (reduce resolution to 8-bit equivalent)
                    sample = MathF.Round(sample * 128f) / 128f;

                    buffer[i] = sample;
                }
                break;

            case "robotic":
                // High-freq Ring modulation + Pitch shifted up + Flanger
                _pitchShifter.Process(buffer, count, 1.25f);
                for (int i = 0; i < count; i++)
                {
                    float sample = buffer[i];
                    sample = _ringMod.Process(sample, 140f, SampleRate, 0.45f);
                    sample = _flanger.Process(sample, SampleRate, 0.3f, 1.2f, 0.3f);
                    buffer[i] = sample;
                }
                break;
        }
    }
}
