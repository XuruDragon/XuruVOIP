using Xunit;
using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Input;
using XuruVoipClient.Services;
using XuruVoipClient.ViewModels;
using XuruVoipClient.Models;
using NAudio.Wave;

namespace XuruVoipClient.Tests;

public class AdvancedFeaturesTests
{
    static AdvancedFeaturesTests()
    {
        UiTests.InitializeWpfApplication();
    }

    [StaFact]
    public async Task AudioCaptureService_NoiseGate_ShouldFilterSilentAudio()
    {
        // GIVEN
        await using var vm = new MainViewModel();
        var viewModelProp = typeof(App).GetProperty("ViewModel", BindingFlags.Public | BindingFlags.Static);
        viewModelProp!.SetValue(null, vm);

        using var capture = new AudioCaptureService();
        var recordingField = typeof(AudioCaptureService).GetField("_isRecording", BindingFlags.NonPublic | BindingFlags.Instance);
        recordingField!.SetValue(capture, true);

        var onDataAvailableMethod = typeof(AudioCaptureService).GetMethod("OnDataAvailable", BindingFlags.NonPublic | BindingFlags.Instance);

        // Case 1: Noise gate enabled, silent input (-60 dB)
        vm.Config.Config.EnableNoiseGate = true;
        vm.Config.Config.NoiseGateThreshold = -45.0; // -45dB is higher than -60dB -> gate should close

        // 960 samples = 20ms at 48kHz
        int sampleCount = 960;
        var silentBytes = new byte[sampleCount * 2]; // All zeros
        var argsSilent = new WaveInEventArgs(silentBytes, silentBytes.Length);

        // WHEN: Invoke data available
        onDataAvailableMethod!.Invoke(capture, new object[] { argsSilent, 1.0 });

        // THEN: Verify InputLevel is 0, which triggers Noise Gate
        Assert.Equal(0f, capture.InputLevel);

        // Let's verify buffer is cleared by checking the local _frameBufferpos or _frameBuffer via reflection
        var frameBufferField = typeof(AudioCaptureService).GetField("_frameBuffer", BindingFlags.NonPublic | BindingFlags.Instance);
        var frameBuffer = (short[])frameBufferField!.GetValue(capture)!;
        
        // Assert that the buffer remains all zeros
        Assert.All(frameBuffer, sample => Assert.Equal(0, sample));

        // Case 2: Noise gate enabled, loud input (~ -10 dB)
        // Set sample values to 10000 (about 30% of max, which is -10 dB)
        var loudBytes = new byte[sampleCount * 2];
        for (int i = 0; i < sampleCount; i++)
        {
            short sample = 10000;
            byte[] bytes = BitConverter.GetBytes(sample);
            loudBytes[i * 2] = bytes[0];
            loudBytes[i * 2 + 1] = bytes[1];
        }
        var argsLoud = new WaveInEventArgs(loudBytes, loudBytes.Length);

        // WHEN: Invoke data available
        onDataAvailableMethod!.Invoke(capture, new object[] { argsLoud, 1.0 });

        // THEN: Verify InputLevel is > 0 and greater than threshold
        Assert.True(capture.InputLevel > 0);
        double db = 20.0 * Math.Log10(capture.InputLevel);
        Assert.True(db > -45.0);

        // Verify that the frameBuffer contains non-zero elements
        var containsNonZero = false;
        foreach (var sample in frameBuffer)
        {
            if (sample != 0)
            {
                containsNonZero = true;
                break;
            }
        }
        Assert.True(containsNonZero);
    }

    [StaFact]
    public async Task MainViewModel_PttLatchMode_ShouldTogglePTTState()
    {
        // GIVEN
        await using var vm = new MainViewModel();
        vm.Config.Config.AudioMode = AudioMode.PTT;
        vm.Config.Config.EnablePttLatch = true;
        vm.Config.Config.PttProximityKey = "CapsLock";

        // Initial State
        Assert.Contains("Proximity PTT (Off)", vm.MicModeText);

        // WHEN: Keydown caps lock (first press)
        vm.KeyHook.SimulateKeyEvent(Key.Capital, true);
        
        // THEN: Mode should toggle to ON
        Assert.Contains("Proximity PTT (On)", vm.MicModeText);

        // WHEN: Keyup caps lock (release)
        vm.KeyHook.SimulateKeyEvent(Key.Capital, false);

        // THEN: PTT state should REMAIN ON (latched)
        Assert.Contains("Proximity PTT (On)", vm.MicModeText);

        // WHEN: Keydown caps lock (second press)
        vm.KeyHook.SimulateKeyEvent(Key.Capital, true);

        // THEN: Mode should toggle to OFF
        Assert.Contains("Proximity PTT (Off)", vm.MicModeText);

        // WHEN: Keyup caps lock (release)
        vm.KeyHook.SimulateKeyEvent(Key.Capital, false);

        // THEN: Mode remains OFF
        Assert.Contains("Proximity PTT (Off)", vm.MicModeText);
    }

    [Fact]
    public void AudioCaptureService_CalibrationRecording_ShouldBufferSamples()
    {
        // GIVEN
        using var capture = new AudioCaptureService();
        
        // WHEN: Start recording calibration
        capture.StartCalibrationRecording();

        // Use reflection to verify state
        var isRecField = typeof(AudioCaptureService).GetField("_isRecordingCalibration", BindingFlags.NonPublic | BindingFlags.Instance);
        bool isRec = (bool)isRecField!.GetValue(capture)!;
        Assert.True(isRec);

        // Simulate incoming audio
        var onDataAvailableMethod = typeof(AudioCaptureService).GetMethod("OnDataAvailable", BindingFlags.NonPublic | BindingFlags.Instance);
        int sampleCount = 960;
        var pcmBytes = new byte[sampleCount * 2];
        for (int i = 0; i < sampleCount; i++)
        {
            short sample = 1234;
            byte[] bytes = BitConverter.GetBytes(sample);
            pcmBytes[i * 2] = bytes[0];
            pcmBytes[i * 2 + 1] = bytes[1];
        }
        var args = new WaveInEventArgs(pcmBytes, pcmBytes.Length);

        // Invoke reflection
        var recordingField = typeof(AudioCaptureService).GetField("_isRecording", BindingFlags.NonPublic | BindingFlags.Instance);
        recordingField!.SetValue(capture, true);
        onDataAvailableMethod!.Invoke(capture, new object[] { args, 1.0 });

        // WHEN: Stop calibration recording
        short[] capturedSamples = capture.StopCalibrationRecording();

        // THEN: We should have the buffered samples
        Assert.NotNull(capturedSamples);
        Assert.Equal(960, capturedSamples.Length);
        Assert.All(capturedSamples, sample => Assert.Equal(1234, sample));

        // State should be false
        isRec = (bool)isRecField!.GetValue(capture)!;
        Assert.False(isRec);
    }

    [Fact]
    public void AudioPlaybackService_HailRingtoneProfiles_ShouldGenerateChimes()
    {
        // GIVEN
        var methodAegis = typeof(AudioPlaybackService).GetMethod("GenerateAegisIncomingHailChime", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("GenerateAegisIncomingHailChime method not found");
        var methodAnvil = typeof(AudioPlaybackService).GetMethod("GenerateAnvilIncomingHailChime", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("GenerateAnvilIncomingHailChime method not found");
        var methodDrake = typeof(AudioPlaybackService).GetMethod("GenerateDrakeIncomingHailChime", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("GenerateDrakeIncomingHailChime method not found");
        var methodOrigin = typeof(AudioPlaybackService).GetMethod("GenerateOriginIncomingHailChime", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("GenerateOriginIncomingHailChime method not found");
        var methodDefault = typeof(AudioPlaybackService).GetMethod("GenerateIncomingHailChime", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("GenerateIncomingHailChime method not found");

        // WHEN
        float[] aegisChime = (float[])methodAegis.Invoke(null, null)!;
        float[] anvilChime = (float[])methodAnvil.Invoke(null, null)!;
        float[] drakeChime = (float[])methodDrake.Invoke(null, null)!;
        float[] originChime = (float[])methodOrigin.Invoke(null, null)!;
        float[] defaultChime = (float[])methodDefault.Invoke(null, null)!;

        // THEN
        Assert.NotNull(aegisChime);
        Assert.Contains(aegisChime, s => s != 0f);

        Assert.NotNull(anvilChime);
        Assert.Contains(anvilChime, s => s != 0f);

        Assert.NotNull(drakeChime);
        Assert.Contains(drakeChime, s => s != 0f);

        Assert.NotNull(originChime);
        Assert.Contains(originChime, s => s != 0f);

        Assert.NotNull(defaultChime);
        Assert.Contains(defaultChime, s => s != 0f);
    }
}
