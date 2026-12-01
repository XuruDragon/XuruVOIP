using Xunit;
using XuruVoipClient.Composition;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class CompositionTests
{
    [StaFact]
    public void Create_BuildsTheFullGraph_AndShutdownDisposesItInTime()
    {
        // GIVEN / WHEN: production implementations, configuration paths redirected by TestEnvironment
        var composition = AppComposition.Create();
        var vm = composition.ViewModel;

        // THEN
        Assert.NotNull(vm);
        Assert.Same(composition.Config, vm.Config);
        Assert.NotNull(vm.Config.Config);
        Assert.NotNull(vm.Playback);
        Assert.NotNull(vm.Stt);
        Assert.NotNull(vm.KeyHook);
        Assert.NotNull(vm.GameDetector);
        Assert.NotNull(vm.VoiceCommand);

        // The exit sequence (disconnect, save, bounded dispose) completes within the exit timeout
        Assert.True(composition.Shutdown(AppComposition.ExitDisposeTimeout));
    }

    [StaFact]
    public async Task ViewModel_UsesTheInjectedLocalizer_ForStatusAndHelmetTexts()
    {
        // GIVEN
        var localizer = new FakeLocalizer(new Dictionary<string, string>
        {
            ["StatusDisconnected"] = "L-Disconnected",
            ["HelmetEquipped"] = "L-Equipped",
            ["MsgWhisperModeActivated"] = "L-Whisper on",
        });
        await using var vm = TestComposition.CreateViewModel(localizer);

        // THEN: initial status comes from the localizer; unknown keys use the built-in fallback
        Assert.Equal("L-Disconnected", vm.StatusMessage);
        Assert.Equal("UNEQUIPPED", vm.HelmetStatusText);

        // WHEN
        vm.IsHelmetOn = true;
        vm.WhisperModeActive = false;
        vm.WhisperModeActive = true;

        // THEN
        Assert.Equal("L-Equipped", vm.HelmetStatusText);
        Assert.Equal("L-Whisper on", vm.StatusMessage);
    }

    [StaFact]
    public async Task ViewModel_VoiceCommandPanel_IsHiddenByTheInjectedTimer()
    {
        // GIVEN
        var timers = new List<ManualUiTimer>();
        var localizer = new FakeLocalizer(new Dictionary<string, string> { ["TxtVoiceError"] = "L-Not recognized" });
        await using var vm = TestComposition.CreateViewModel(localizer, timers: timers);

        // WHEN: an unrecognized command is processed
        vm.ProcessVoiceCommand("zzzz qqqq");

        // THEN: the panel shows the localized error and a two second reset timer runs
        Assert.True(vm.ShowVoiceCommandPanel);
        Assert.Equal("L-Not recognized", vm.VoiceCommandStatusText);
        var resetTimer = Assert.Single(timers, t => t.IsEnabled && t.Interval == TimeSpan.FromSeconds(2));

        // WHEN: the timer ticks
        resetTimer.Fire();

        // THEN
        Assert.False(vm.ShowVoiceCommandPanel);
        Assert.False(resetTimer.IsEnabled);
    }

    [StaFact]
    public async Task ViewModel_ExposesCaptureContext_FromItsOwnState()
    {
        // GIVEN
        await using var vm = TestComposition.CreateViewModel(new FakeLocalizer());
        IAudioCaptureContext context = vm;

        // THEN
        Assert.Same(vm.Config.Config, context.CaptureConfig);
        Assert.False(context.IsHailConnected);

        // WHEN
        vm.CurrentHailState = HailState.Connected;
        vm.IsHelmetOn = true;

        // THEN
        Assert.True(context.IsHailConnected);
        Assert.True(context.IsHelmetOn);
    }
}
