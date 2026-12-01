using System;

namespace XuruVoipClient.Services;

/// <summary>
/// Smooths per-frame voice activity decisions: the gate opens on the first speech frame and
/// stays open for a number of non-speech frames after the last speech frame (hangover), so
/// short pauses do not end the transmission and word endings are not clipped.
/// </summary>
internal sealed class VadHangoverGate
{
    /// <summary>240 ms of hangover with 20 ms frames.</summary>
    public const int DefaultHangoverFrames = 12;

    private readonly int _hangoverFrames;
    private int _remaining;

    public VadHangoverGate(int hangoverFrames = DefaultHangoverFrames)
    {
        if (hangoverFrames < 0) throw new ArgumentOutOfRangeException(nameof(hangoverFrames));
        _hangoverFrames = hangoverFrames;
    }

    public bool IsOpen { get; private set; }

    /// <summary>Feeds the raw VAD decision of one frame and returns whether the gate is open.</summary>
    public bool Update(bool speech)
    {
        if (speech)
        {
            IsOpen = true;
            _remaining = _hangoverFrames;
        }
        else if (IsOpen)
        {
            if (_remaining == 0)
            {
                IsOpen = false;
            }
            else
            {
                _remaining--;
            }
        }
        return IsOpen;
    }

    public void Reset()
    {
        IsOpen = false;
        _remaining = 0;
    }
}

/// <summary>
/// Keeps copies of the most recent untransmitted PCM frames so that a voice-activated
/// transmission can start with the audio captured just before speech was detected.
/// </summary>
internal sealed class PcmPreRollBuffer
{
    private readonly short[][] _frames;
    private int _start;

    public PcmPreRollBuffer(int capacity, int frameSamples)
    {
        if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (frameSamples <= 0) throw new ArgumentOutOfRangeException(nameof(frameSamples));
        _frames = new short[capacity][];
        for (int i = 0; i < capacity; i++) _frames[i] = new short[frameSamples];
    }

    public int Count { get; private set; }

    public int Capacity => _frames.Length;

    /// <summary>Copies a frame into the buffer, overwriting the oldest one when full.</summary>
    public void Push(ReadOnlySpan<short> frame)
    {
        if (_frames.Length == 0) return;

        int slot;
        if (Count < _frames.Length)
        {
            slot = (_start + Count) % _frames.Length;
            Count++;
        }
        else
        {
            slot = _start;
            _start = (_start + 1) % _frames.Length;
        }

        var target = _frames[slot];
        int n = Math.Min(frame.Length, target.Length);
        frame.Slice(0, n).CopyTo(target);
        if (n < target.Length) Array.Clear(target, n, target.Length - n);
    }

    /// <summary>Returns the frame at <paramref name="index"/>, oldest first. The array is reused by later pushes.</summary>
    public short[] Get(int index)
    {
        if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
        return _frames[(_start + index) % _frames.Length];
    }

    public void Clear()
    {
        Count = 0;
        _start = 0;
    }
}
