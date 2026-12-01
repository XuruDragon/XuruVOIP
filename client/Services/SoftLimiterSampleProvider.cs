using System;
using NAudio.Wave;

namespace XuruVoipClient.Services;

/// <summary>
/// Stereo-linked peak limiter. Signals below the threshold pass unchanged (gain 1).
/// When a frame exceeds the threshold the gain drops immediately to keep the peak at the
/// threshold, then recovers smoothly with an exponential release, so the summed output
/// of several speakers never hard-clips.
/// </summary>
internal sealed class PeakLimiter
{
    private readonly float _threshold;
    private readonly float _releaseCoeff;
    private float _gain = 1f;

    public PeakLimiter(int sampleRate, float threshold = 0.95f, float releaseMs = 80f)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (threshold <= 0f || threshold > 1f) throw new ArgumentOutOfRangeException(nameof(threshold));
        _threshold = threshold;
        _releaseCoeff = 1f - MathF.Exp(-1f / (Math.Max(1f, releaseMs) * 0.001f * sampleRate));
    }

    /// <summary>Current gain applied by the limiter (1 when idle).</summary>
    public float CurrentGain => _gain;

    /// <summary>Processes interleaved samples in place.</summary>
    public void Process(Span<float> interleaved, int channels)
    {
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));

        int frames = interleaved.Length / channels;
        for (int f = 0; f < frames; f++)
        {
            int baseIdx = f * channels;
            float peak = 0f;
            for (int c = 0; c < channels; c++)
            {
                float a = MathF.Abs(interleaved[baseIdx + c]);
                if (a > peak) peak = a;
            }

            float target = peak > _threshold ? _threshold / peak : 1f;
            if (float.IsNaN(target)) target = 1f;

            if (target < _gain)
            {
                _gain = target;
            }
            else if (_gain < 1f)
            {
                _gain += (target - _gain) * _releaseCoeff;
                if (_gain > 0.9999f && target >= 1f) _gain = 1f;
            }

            if (_gain >= 1f) continue;

            for (int c = 0; c < channels; c++)
            {
                interleaved[baseIdx + c] = Math.Clamp(interleaved[baseIdx + c] * _gain, -1f, 1f);
            }
        }
    }
}

/// <summary>Applies a <see cref="PeakLimiter"/> to the output of a sample provider.</summary>
internal sealed class SoftLimiterSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly PeakLimiter _limiter;

    public SoftLimiterSampleProvider(ISampleProvider source, float threshold = 0.95f, float releaseMs = 80f)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _limiter = new PeakLimiter(source.WaveFormat.SampleRate, threshold, releaseMs);
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int read = _source.Read(buffer, offset, count);
        if (read > 0)
        {
            _limiter.Process(buffer.AsSpan(offset, read), WaveFormat.Channels);
        }
        return read;
    }
}
