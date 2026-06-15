using System;
using System.Speech.Synthesis;
using System.Threading.Tasks;

namespace XuruVoipClient.Services;

public class TtsService : IDisposable
{
    private readonly SpeechSynthesizer _synthesizer;
    private readonly ConfigService _configService;
    private bool _disposed;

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
    }

    public void Speak(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !_configService.Config.EnableTts)
            return;

        // Perform synthesis asynchronously to avoid blocking threads.
        Task.Run(() =>
        {
            lock (_synthesizer)
            {
                try
                {
                    _synthesizer.Speak(text);
                }
                catch (Exception ex)
                {
                    LogService.Error($"TTS failed to speak message: '{text}'", ex);
                }
            }
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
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
