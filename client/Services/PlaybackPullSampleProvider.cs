using System;
using System.Threading;
using NAudio.Wave;

namespace XuruVoipClient.Services;

/// <summary>
/// Drives the playback pipeline from the output device demand instead of a software timer.
/// Before reading its source, each <see cref="Read"/> produces as many fixed-size frames as
/// needed for the source to hold at least the requested number of sample frames. A partially
/// consumed frame stays in the per-track buffers of the source and is returned by the next
/// Read, so the number of produced frames always matches the audio the device consumed,
/// whatever the read size (no drift and no timer coalescing).
/// </summary>
internal sealed class PlaybackPullSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly Action _produceFrame;
    private readonly Func<long> _clockMs;
    private readonly int _frameLength;
    private readonly int _channels;
    private readonly object _readLock = new();

    // Sample frames (one sample per channel) produced into, and read from, the source
    private long _producedSampleFrames;
    private long _consumedSampleFrames;
    private long _framesProduced;

    private long _lastDeviceReadMs;
    private long _lastCatchUpMs;
    private float[] _drainBuffer = Array.Empty<float>();

    /// <param name="source">Provider that holds the produced audio (the track mixer).</param>
    /// <param name="frameLength">Sample frames added to the source by one call to <paramref name="produceFrame"/>.</param>
    /// <param name="produceFrame">Produces one frame for every track. Must not throw.</param>
    /// <param name="clockMs">Monotonic clock in milliseconds, used only by the stall watchdog.</param>
    public PlaybackPullSampleProvider(ISampleProvider source, int frameLength, Action produceFrame, Func<long>? clockMs = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _produceFrame = produceFrame ?? throw new ArgumentNullException(nameof(produceFrame));
        if (frameLength <= 0) throw new ArgumentOutOfRangeException(nameof(frameLength));
        _frameLength = frameLength;
        _channels = Math.Max(1, source.WaveFormat.Channels);
        _clockMs = clockMs ?? (() => Environment.TickCount64);
        _lastDeviceReadMs = _clockMs();
        _lastCatchUpMs = _lastDeviceReadMs;
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>Number of frames produced since creation.</summary>
    public long FramesProduced => Interlocked.Read(ref _framesProduced);

    /// <summary>Number of sample frames (per channel) read from the source since creation.</summary>
    public long SampleFramesConsumed => Interlocked.Read(ref _consumedSampleFrames);

    /// <summary>Sample frames produced but not read yet (always lower than one frame after a Read).</summary>
    public long PendingSampleFrames
    {
        get
        {
            lock (_readLock)
            {
                return _producedSampleFrames - _consumedSampleFrames;
            }
        }
    }

    /// <summary>Called by the output device. Produces the frames needed, then reads the source.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (_readLock)
        {
            _lastDeviceReadMs = _clockMs();
            return ReadLocked(buffer, offset, count);
        }
    }

    /// <summary>
    /// Keeps the time-based playback state (jitter buffers, delayed packets, end of
    /// transmission handling, transcription) moving when the output device stopped pulling,
    /// for example after a device error. The produced audio is discarded. Does nothing while
    /// the device reads normally. Returns the number of sample frames drained.
    /// </summary>
    public int CatchUpIfStalled(int stallThresholdMs, int maxCatchUpMs)
    {
        if (!Monitor.TryEnter(_readLock)) return 0;
        try
        {
            long now = _clockMs();
            if (now - _lastDeviceReadMs < stallThresholdMs) return 0;

            long since = Math.Max(_lastDeviceReadMs, _lastCatchUpMs);
            long owedMs = Math.Clamp(now - since, 0, maxCatchUpMs);
            _lastCatchUpMs = now;
            int sampleFrames = (int)(owedMs * WaveFormat.SampleRate / 1000);
            if (sampleFrames <= 0) return 0;

            int samples = sampleFrames * _channels;
            if (_drainBuffer.Length < samples) _drainBuffer = new float[samples];
            return ReadLocked(_drainBuffer, 0, samples) / _channels;
        }
        finally
        {
            Monitor.Exit(_readLock);
        }
    }

    private int ReadLocked(float[] buffer, int offset, int count)
    {
        long target = _consumedSampleFrames + count / _channels;
        while (_producedSampleFrames < target)
        {
            _produceFrame();
            _producedSampleFrames += _frameLength;
            Interlocked.Increment(ref _framesProduced);
        }

        int read = _source.Read(buffer, offset, count);
        Interlocked.Add(ref _consumedSampleFrames, read / _channels);
        return read;
    }
}
