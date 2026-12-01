using System;
using System.Collections.Generic;
using System.Text;

namespace XuruVoipClient.Services;

/// <summary>
/// Splits a growing text stream (such as Game.log being written by the game) into complete lines.
/// Text after the last '\n' is kept until the rest of the line arrives, so a line read while the game is
/// still writing it is never processed truncated. A trailing '\r' is removed from each line.
/// </summary>
internal sealed class LogLineAssembler
{
    /// <summary>Upper bound for a pending partial line; longer content is discarded to bound memory.</summary>
    internal const int MaxPendingChars = 64 * 1024;

    private readonly StringBuilder _pending = new();

    /// <summary>Number of characters buffered for the current incomplete line.</summary>
    public int PendingLength => _pending.Length;

    /// <summary>Appends a chunk of text and returns the lines completed by it, in order.</summary>
    public List<string> Append(ReadOnlySpan<char> chunk)
    {
        var lines = new List<string>();
        while (!chunk.IsEmpty)
        {
            int newline = chunk.IndexOf('\n');
            if (newline < 0)
            {
                _pending.Append(chunk);
                if (_pending.Length > MaxPendingChars)
                {
                    _pending.Clear();
                }
                break;
            }

            _pending.Append(chunk.Slice(0, newline));
            if (_pending.Length > 0 && _pending[_pending.Length - 1] == '\r')
            {
                _pending.Length--;
            }
            lines.Add(_pending.ToString());
            _pending.Clear();
            chunk = chunk.Slice(newline + 1);
        }
        return lines;
    }

    /// <summary>Appends a chunk of text and returns the lines completed by it, in order.</summary>
    public List<string> Append(string chunk) => Append(chunk.AsSpan());

    /// <summary>Drops any buffered partial line (after a seek or when the file is reopened).</summary>
    public void Reset() => _pending.Clear();
}
