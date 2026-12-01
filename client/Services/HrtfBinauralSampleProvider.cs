using NAudio.Wave;
using System;

namespace XuruVoipClient.Services;

/// <summary>
/// A stereo sample provider that takes a mono source and applies binaural HRTF approximation
/// using Interaural Time Difference (ITD) and Interaural Level Difference (ILD) head shadow filters.
/// Falls back to standard equal-power panning when HRTF is disabled.
/// </summary>
public class HrtfBinauralSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    public WaveFormat WaveFormat { get; }

    public float Pan { get; set; } // -1.0 (Left) to 1.0 (Right)
    public bool EnableHrtf { get; set; } = false;

    // ITD Delay buffer: maximum delay at 48kHz is ~25 samples. We use a 128-sample ring buffer.
    private const int DelayLength = 128;
    private readonly float[] _delayL = new float[DelayLength];
    private readonly float[] _delayR = new float[DelayLength];
    private int _writeIdxL;
    private int _writeIdxR;

    // ILD Head shadow filters (low-pass filter on the shadowed ear further from the source)
    private readonly BiquadFilter _shadowFilterL = new();
    private readonly BiquadFilter _shadowFilterR = new();
    private double _lastCutoffL = -1;
    private double _lastCutoffR = -1;

    private float[] _sourceBuffer = new float[2048];

    public HrtfBinauralSampleProvider(ISampleProvider source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        if (source.WaveFormat.Channels != 1)
            throw new ArgumentException("Source must be mono.", nameof(source));
        
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2);
        _panSmoothingCoeff = 1f - MathF.Exp(-1f / (PanSmoothingMs * 0.001f * WaveFormat.SampleRate));
    }

    // Pan actually applied, smoothed per sample towards Pan so position updates (one per
    // 20 ms packet) do not cause gain, ITD or filter steps. NaN until the first Read.
    private float _smoothedPan = float.NaN;
    private readonly float _panSmoothingCoeff;

    /// <summary>Time constant of the pan smoothing.</summary>
    internal const float PanSmoothingMs = 15f;

    /// <summary>Maximum interaural time difference in samples at 48 kHz.</summary>
    private const float MaxItdSamples = 24.0f;

    /// <summary>Pan value currently applied (after smoothing).</summary>
    internal float SmoothedPan => _smoothedPan;

    public int Read(float[] buffer, int offset, int count)
    {
        int monoSamplesNeeded = count / 2;

        if (_sourceBuffer.Length < monoSamplesNeeded)
        {
            _sourceBuffer = new float[monoSamplesNeeded * 2];
        }

        int samplesRead = _source.Read(_sourceBuffer, 0, monoSamplesNeeded);
        if (samplesRead == 0) return 0;

        float targetPan = Math.Clamp(Pan, -1.0f, 1.0f);
        if (float.IsNaN(targetPan)) targetPan = 0f;
        if (float.IsNaN(_smoothedPan)) _smoothedPan = targetPan;
        double sr = WaveFormat.SampleRate;

        if (!EnableHrtf)
        {
            // Standard equal-power panning
            for (int i = 0; i < samplesRead; i++)
            {
                float pan = NextPan(targetPan);
                float angle = (pan + 1.0f) * (float)Math.PI / 4.0f;
                float sample = _sourceBuffer[i];
                buffer[offset + i * 2] = sample * MathF.Cos(angle);
                buffer[offset + i * 2 + 1] = sample * MathF.Sin(angle);
            }
        }
        else
        {
            // ILD head shadow cutoffs (shadowed ear goes down to 800Hz, closer ear stays flat at 20kHz).
            // Coefficients are updated once per block from the smoothed pan at the block start.
            UpdateShadowFilters(_smoothedPan, sr);

            for (int i = 0; i < samplesRead; i++)
            {
                float pan = NextPan(targetPan);
                float sample = _sourceBuffer[i];

                // Write into delay buffers
                _delayL[_writeIdxL] = sample;
                _delayR[_writeIdxR] = sample;

                // Woodworth's ITD (up to ~24 samples delay at 48kHz), fractional so it can glide
                float delay = MathF.Abs(pan) * MaxItdSamples;
                float delayedL = pan > 0 ? ReadDelayed(_delayL, _writeIdxL, delay) : sample;
                float delayedR = pan < 0 ? ReadDelayed(_delayR, _writeIdxR, delay) : sample;

                // Amplitude gains based on panning
                float angle = (pan + 1.0f) * (float)Math.PI / 4.0f;
                float outL = delayedL * MathF.Cos(angle);
                float outR = delayedR * MathF.Sin(angle);

                // Apply ILD head shadow filters
                outL = _shadowFilterL.Process(outL);
                outR = _shadowFilterR.Process(outR);

                buffer[offset + i * 2] = outL;
                buffer[offset + i * 2 + 1] = outR;

                _writeIdxL = (_writeIdxL + 1) % DelayLength;
                _writeIdxR = (_writeIdxR + 1) % DelayLength;
            }
        }

        return samplesRead * 2;
    }

    private float NextPan(float targetPan)
    {
        float diff = targetPan - _smoothedPan;
        if (MathF.Abs(diff) < 1e-5f)
        {
            _smoothedPan = targetPan;
        }
        else
        {
            _smoothedPan += diff * _panSmoothingCoeff;
        }
        return _smoothedPan;
    }

    private void UpdateShadowFilters(float pan, double sr)
    {
        double cutoffL = 20000.0;
        double cutoffR = 20000.0;

        if (pan > 0) // Source on the right, left ear shadowed
        {
            cutoffL = 20000.0 - pan * 19200.0; // 20kHz down to 800Hz
        }
        else if (pan < 0) // Source on the left, right ear shadowed
        {
            cutoffR = 20000.0 - Math.Abs(pan) * 19200.0; // 20kHz down to 800Hz
        }

        // Update low-pass filters if cutoffs changed
        if (cutoffL != _lastCutoffL)
        {
            _shadowFilterL.SetLpCoefficients(cutoffL, sr);
            _lastCutoffL = cutoffL;
        }
        if (cutoffR != _lastCutoffR)
        {
            _shadowFilterR.SetLpCoefficients(cutoffR, sr);
            _lastCutoffR = cutoffR;
        }
    }

    /// <summary>Reads the delay line <paramref name="delay"/> samples behind the write index with linear interpolation.</summary>
    private static float ReadDelayed(float[] line, int writeIdx, float delay)
    {
        int whole = (int)delay;
        float frac = delay - whole;
        int idx0 = (writeIdx - whole + DelayLength) % DelayLength;
        int idx1 = (idx0 - 1 + DelayLength) % DelayLength;
        return line[idx0] * (1f - frac) + line[idx1] * frac;
    }
}
