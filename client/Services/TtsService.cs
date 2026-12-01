using System;
using System.Speech.Synthesis;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace XuruVoipClient.Services;

/// <summary>
/// Text-to-speech announcer. Sentences are queued and spoken one at a time by a single background consumer,
/// so bursts of announcements never occupy more than one thread.
/// </summary>
public class TtsService : IDisposable
{
    /// <summary>Maximum number of pending sentences; the oldest ones are dropped when the queue is full.</summary>
    internal const int QueueCapacity = 32;

    private readonly SpeechSynthesizer _synthesizer;
    private readonly ConfigService _configService;
    private readonly Channel<string> _queue;
    private readonly Task _consumer;
    private int _disposed;

    public TtsService(ConfigService configService)
    {
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
        _synthesizer = new SpeechSynthesizer();
        try
        {
            _synthesizer.SetOutputToDefaultAudioDevice();
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to set TTS output to default audio device", ex);
        }

        _queue = Channel.CreateBounded<string>(new BoundedChannelOptions(QueueCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });
        _consumer = Task.Run(ConsumeAsync);
    }

    public void Speak(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !_configService.Config.EnableTts)
            return;
        if (Volatile.Read(ref _disposed) != 0)
            return;

        _queue.Writer.TryWrite(text);
    }

    private async Task ConsumeAsync()
    {
        try
        {
            while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (_queue.Reader.TryRead(out var text))
                {
                    if (Volatile.Read(ref _disposed) != 0) return;
                    try
                    {
                        _synthesizer.Speak(text);
                    }
                    catch (Exception ex)
                    {
                        // The sentence itself is not logged: it may contain other players' speech.
                        LogService.Error($"TTS failed to speak a message ({text.Length} chars)", ex);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Error("TTS queue consumer stopped unexpectedly", ex);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        _queue.Writer.TryComplete();
        try
        {
            _synthesizer.SpeakAsyncCancelAll();
        }
        catch { }

        try
        {
            // Speak() is synchronous; give the current sentence a bounded time to finish before disposing.
            if (!_consumer.Wait(TimeSpan.FromSeconds(3)))
            {
                LogService.Error("TTS consumer did not stop within 3 s; skipping synthesizer disposal.");
                return;
            }
        }
        catch (Exception ex)
        {
            LogService.Error("TTS consumer faulted during shutdown", ex);
        }

        try
        {
            _synthesizer.Dispose();
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to dispose SpeechSynthesizer", ex);
        }
    }
}
