using System.Threading.Tasks;
using System.Windows.Input;
using Xunit;
using XuruVoipClient.Models;
using XuruVoipClient.ViewModels;

namespace XuruVoipClient.Tests;

public class HotkeyFocusTests
{
    static HotkeyFocusTests()
    {
        UiTests.InitializeWpfApplication();
    }

    [StaFact]
    public async Task ToggleHotkeys_ShouldBeIgnoredWhenGameIsNotFocused()
    {
        await using var vm = TestComposition.CreateViewModel();
        vm.Config.Config.HotkeysOnlyWhenGameFocused = true;
        vm.Config.Config.HelmetToggleKey = "H";
        vm.Config.Config.MuteProximityKey = "M";
        bool gameFocused = false;
        vm.GameForegroundProbe = () => gameFocused;
        var initialHelmet = vm.IsHelmetOn;

        vm.KeyHook.SimulateKeyEvent(Key.H, true);
        vm.KeyHook.SimulateKeyEvent(Key.M, true);

        Assert.Equal(initialHelmet, vm.IsHelmetOn);
        Assert.False(vm.MicProximityMuted);

        gameFocused = true;
        vm.KeyHook.SimulateKeyEvent(Key.H, true);
        vm.KeyHook.SimulateKeyEvent(Key.M, true);

        Assert.NotEqual(initialHelmet, vm.IsHelmetOn);
        Assert.True(vm.MicProximityMuted);
    }

    [StaFact]
    public async Task PushToTalk_ShouldWorkEvenWhenGameIsNotFocused()
    {
        await using var vm = TestComposition.CreateViewModel();
        vm.Config.Config.HotkeysOnlyWhenGameFocused = true;
        vm.Config.Config.AudioMode = AudioMode.PTT;
        vm.Config.Config.EnablePttLatch = false;
        vm.Config.Config.PttProximityKey = "CapsLock";
        vm.GameForegroundProbe = () => false;

        vm.KeyHook.SimulateKeyEvent(Key.Capital, true);
        Assert.Contains("Proximity PTT (On)", vm.MicModeText);

        vm.KeyHook.SimulateKeyEvent(Key.Capital, false);
        Assert.Contains("Proximity PTT (Off)", vm.MicModeText);
    }

    [StaFact]
    public async Task ToggleHotkeys_ShouldFireEverywhereWhenOptionIsDisabled()
    {
        await using var vm = TestComposition.CreateViewModel();
        vm.Config.Config.HotkeysOnlyWhenGameFocused = false;
        vm.Config.Config.MuteProximityKey = "M";
        vm.GameForegroundProbe = () => false;

        vm.KeyHook.SimulateKeyEvent(Key.M, true);

        Assert.True(vm.MicProximityMuted);
    }

    [Fact]
    public void HotkeysOnlyWhenGameFocused_ShouldDefaultToTrue()
    {
        var config = new AppConfig();
        Assert.True(config.HotkeysOnlyWhenGameFocused);
        Assert.True(config.AllowInjectedHotkeys);
    }
}
