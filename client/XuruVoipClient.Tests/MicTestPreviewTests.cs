using XuruVoipClient.Models;
using XuruVoipClient.Services;
using XuruVoipClient.ViewModels;
using Xunit;

namespace XuruVoipClient.Tests;

/// <summary>The microphone test plays the recording back with the effect chosen by the player.</summary>
public class MicTestPreviewTests
{
    private static float[] PlayBack(MicTestPreview preview)
    {
        var service = new AudioPlaybackService { EnablePttChimes = false };
        var pull = service.CreatePullPipeline();

        // 0.5 s of a 1 kHz tone at 48 kHz mono
        var pcm = new short[24000];
        for (int i = 0; i < pcm.Length; i++)
        {
            pcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 1000 * i / 48000.0));
        }

        service.PlayCalibrationAudio(pcm, new AppConfig(), preview);

        var output = new float[9600];
        pull.Read(output, 0, output.Length);
        return output;
    }

    private static double Rms(float[] samples)
    {
        double sum = 0;
        foreach (var s in samples) sum += s * s;
        return Math.Sqrt(sum / samples.Length);
    }

    [Fact]
    public void PlayCalibrationAudio_ShouldApplyTheChosenEffect()
    {
        var proximity = PlayBack(MicTestPreview.Proximity);
        var radio = PlayBack(MicTestPreview.Radio);
        var pa = PlayBack(MicTestPreview.PublicAddress);

        Assert.True(Rms(proximity) > 0.001, "The recording is audible");
        Assert.NotEqual(proximity, radio);
        Assert.NotEqual(proximity, pa);
        Assert.NotEqual(radio, pa);
    }
}
