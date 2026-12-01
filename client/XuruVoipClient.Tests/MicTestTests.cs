using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;
using XuruVoipClient.Models;
using XuruVoipClient.Services;
using XuruVoipClient.ViewModels;

namespace XuruVoipClient.Tests;

public class MicTestTests
{
    static MicTestTests()
    {
        UiTests.InitializeWpfApplication();
    }

    private static AudioCaptureService CreateCaptureWithEncoder()
    {
        var capture = new AudioCaptureService { Mode = AudioMode.PTT };
        var encoder = Concentus.OpusCodecFactory.CreateEncoder(48000, 1, Concentus.Enums.OpusApplication.OPUS_APPLICATION_VOIP);
        typeof(AudioCaptureService).GetField("_encoder", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(capture, encoder);
        return capture;
    }

    private static void ProcessFrame(AudioCaptureService capture, short[] pcm) =>
        typeof(AudioCaptureService).GetMethod("ProcessFrame", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(capture, new object[] { pcm });

    private static short[] Tone()
    {
        var pcm = new short[960];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 48000.0));
        return pcm;
    }

    [Fact]
    public void CalibrationRecording_ShouldNotTransmitVoiceFrames()
    {
        // GIVEN: push-to-talk held, so frames are normally sent
        using var capture = CreateCaptureWithEncoder();
        var sent = new List<byte[]>();
        capture.EncodedFrameReady += (frame, _) => sent.Add(frame);
        capture.SetPttState(true, 0x00);

        ProcessFrame(capture, Tone());
        Assert.Contains(sent, f => f.Length > 0);
        sent.Clear();

        // WHEN: a microphone test recording runs
        capture.StartCalibrationRecording();
        ProcessFrame(capture, Tone());
        ProcessFrame(capture, Tone());

        // THEN: only the end-of-transmission marker (empty frame) is sent
        Assert.DoesNotContain(sent, f => f.Length > 0);

        // AND transmission resumes once the recording stops
        capture.StopCalibrationRecording();
        sent.Clear();
        ProcessFrame(capture, Tone());
        Assert.Contains(sent, f => f.Length > 0);
    }

    [Fact]
    public void IsRunning_ShouldBeFalseBeforeStart()
    {
        using var capture = new AudioCaptureService();
        Assert.False(capture.IsRunning);
    }

    [StaFact]
    public async Task RunMicTestAsync_ShouldReportAudioNotRunning_WhenNotConnected()
    {
        await using var vm = TestComposition.CreateViewModel();

        MicTestResult result = await vm.RunMicTestAsync();

        Assert.Equal(MicTestResult.AudioNotRunning, result);
        Assert.False(vm.IsMicTestRunning);
    }

    [StaFact]
    public async Task RunMicTestAsync_ShouldReportNoAudio_WhenNothingWasCaptured()
    {
        await using var vm = TestComposition.CreateViewModel();
        var capture = (AudioCaptureService)typeof(MainViewModel).GetField("_capture", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!;
        typeof(AudioCaptureService).GetField("_isRecording", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(capture, true);
        vm.MicTestDuration = TimeSpan.FromMilliseconds(20);

        Task<MicTestResult> running = vm.RunMicTestAsync();
        Assert.True(vm.IsMicTestRunning);
        Assert.Equal(MicTestResult.Busy, await vm.RunMicTestAsync());

        Assert.Equal(MicTestResult.NoAudio, await running);
        Assert.False(vm.IsMicTestRunning);
        typeof(AudioCaptureService).GetField("_isRecording", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(capture, false);
    }
}
