using Xunit;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using XuruVoipClient.Views;
using XuruVoipClient.ViewModels;
using XuruVoipClient.Services;
using System.Windows.Media;

namespace XuruVoipClient.Tests;

public class UiTests
{
    public UiTests()
    {
        InitializeWpfApplication();
    }

    public static void InitializeWpfApplication()
    {
        ResetWpfApplication();
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        var app = new XuruVoipClient.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        App.SetLanguage("en");
    }

    public static void ResetWpfApplication()
    {
        try
        {
            if (Application.Current != null)
            {
                var appInstanceField = typeof(Application).GetField("_appInstance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                appInstanceField?.SetValue(null, null);

                var appCreatedField = typeof(Application).GetField("_appCreatedInThisAppDomain", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                appCreatedField?.SetValue(null, false);
            }
        }
        catch { }
    }

    [StaFact]
    public async Task SettingsWindow_TabNavigation_ShouldSelectTab()
    {
        // GIVEN
        await using var vm = TestComposition.CreateViewModel();
        vm.DisableDispatcherRouting = true;
        var window = new SettingsWindow(vm);

        // WHEN
        var tabControl = window.SettingsTabControl;
        Assert.NotNull(tabControl);

        // THEN
        Assert.Equal(10, tabControl.Items.Count);

        tabControl.SelectedIndex = 1;
        Assert.Equal(1, tabControl.SelectedIndex);

        tabControl.SelectedIndex = 4;
        Assert.Equal(4, tabControl.SelectedIndex);

        window.Close();
    }

    [StaFact]
    public async Task SettingsWindow_ExertionDistortion_ShouldBeDisabledWithAnUnavailableNote()
    {
        // GIVEN
        await using var vm = TestComposition.CreateViewModel();
        vm.DisableDispatcherRouting = true;
        var window = new SettingsWindow(vm);

        // THEN: G-force and stamina are no longer in Game.log since Star Citizen 4.10
        Assert.False(window.CbEnableExertionDistortion.IsEnabled);
        Assert.Equal(Application.Current.Resources["LblExertionDistortionUnavailable"], window.TxtExertionDistortionUnavailable.Text);
        Assert.Contains("4.10", window.TxtExertionDistortionUnavailable.Text);

        // The TTS relay stays available, with a description mentioning that game chat is gone
        Assert.True(window.CbEnableTts.IsEnabled);
        Assert.Contains("4.10", window.TxtEnableTtsDesc.Text);

        window.Close();
    }

    [Fact]
    public void AppConfig_ExertionDistortionAndTts_ShouldBeDisabledByDefault()
    {
        var cfg = new XuruVoipClient.Models.AppConfig();

        Assert.False(cfg.EnableExertionDistortion);
        Assert.False(cfg.EnableTts);
    }

    [StaFact]
    public async Task ConnectionDiagnostics_ShouldShowPlaceholdersWhenDisconnected_AndValuesWhenConnected()
    {
        // GIVEN
        await using var vm = TestComposition.CreateViewModel();
        vm.DisableDispatcherRouting = true;

        // THEN (Disconnected by default)
        Assert.Equal("--", vm.Latency);
        Assert.Equal("--", vm.Jitter);
        Assert.Equal("--", vm.PacketLoss);

        // WHEN (Connected, no measurement yet)
        vm.PosConnected = true;
        vm.AudioConnected = true;
        vm.UpdateDiagnostics();

        // THEN (No invented metrics before a real measurement)
        Assert.Equal("--", vm.Latency);
        Assert.Equal("--", vm.Jitter);
        Assert.Equal("--", vm.PacketLoss);

        // WHEN (A measurement exists while connected)
        vm.Latency = "31.0 ms";
        vm.Jitter = "1.5 ms";
        vm.PacketLoss = "0.0%";
        vm.UpdateDiagnostics();

        // THEN (The measurement is kept)
        Assert.Equal("31.0 ms", vm.Latency);
        Assert.Equal("1.5 ms", vm.Jitter);
        Assert.Equal("0.0%", vm.PacketLoss);

        // WHEN (Disconnected again)
        vm.PosConnected = false;
        vm.AudioConnected = false;
        vm.UpdateDiagnostics();

        // THEN (Should reset to placeholders)
        Assert.Equal("--", vm.Latency);
        Assert.Equal("--", vm.Jitter);
        Assert.Equal("--", vm.PacketLoss);
    }

    [StaFact]
    public void ThemeManager_ApplyTheme_ShouldUpdateApplicationResources()
    {
        // GIVEN (Apply Aegis/Default theme)
        ThemeManager.ApplyTheme("Aegis");
        
        // THEN
        Assert.Equal(Color.FromRgb(0x00, 0xE6, 0x76), (Color)Application.Current.Resources["AccentColor"]);
        Assert.Equal(Color.FromRgb(0x00, 0x8E, 0x3C), (Color)Application.Current.Resources["AccentGlowColor"]);
        Assert.Equal(Color.FromRgb(0x0A, 0x0F, 0x0D), (Color)Application.Current.Resources["BgDeepColor"]);
        Assert.Equal(Color.FromArgb(0xCC, 0x0A, 0x0F, 0x0D), (Color)Application.Current.Resources["HudBackgroundColor"]);
        
        // WHEN (Apply Anvil theme)
        ThemeManager.ApplyTheme("Anvil");
        
        // THEN
        Assert.Equal(Color.FromRgb(0xFF, 0x17, 0x44), (Color)Application.Current.Resources["AccentColor"]);
        Assert.Equal(Color.FromRgb(0xB7, 0x00, 0x1E), (Color)Application.Current.Resources["AccentGlowColor"]);
        Assert.Equal(Color.FromRgb(0x10, 0x0C, 0x0D), (Color)Application.Current.Resources["BgDeepColor"]);
        Assert.Equal(Color.FromArgb(0xCC, 0x10, 0x0C, 0x0D), (Color)Application.Current.Resources["HudBackgroundColor"]);
        
        // WHEN (Apply Drake theme)
        ThemeManager.ApplyTheme("Drake");
        
        // THEN
        Assert.Equal(Color.FromRgb(0xFF, 0x73, 0x00), (Color)Application.Current.Resources["AccentColor"]);
        Assert.Equal(Color.FromRgb(0x0F, 0x0D, 0x0C), (Color)Application.Current.Resources["BgDeepColor"]);
    }

    [StaFact]
    public async Task MainViewModel_SubtitleLogs_ShouldPopulateCorrectly()
    {
        // GIVEN
        await using var vm = TestComposition.CreateViewModel();
        vm.DisableDispatcherRouting = true;

        // WHEN
        vm.AddSubtitleLog("Player1", "Hello there");
        vm.AddSubtitleLog("Player2", "General Kenobi");

        // THEN
        Assert.Equal(2, vm.SubtitleLogs.Count);
        Assert.Contains("Player2: General Kenobi", vm.SubtitleLogs[0]);
        Assert.Contains("Player1: Hello there", vm.SubtitleLogs[1]);

        // WHEN (Add more than 30 logs)
        for (int i = 0; i < 40; i++)
        {
            vm.AddSubtitleLog($"Player{i}", $"Message {i}");
        }

        // THEN
        Assert.Equal(30, vm.SubtitleLogs.Count);
        Assert.Contains("Player39: Message 39", vm.SubtitleLogs[0]);
    }

    [StaFact]
    public async Task MainViewModel_CalibrationMode_ShouldPopulateCalibrationProperties_AndSuppressSimulation()
    {
        // GIVEN
        await using var vm = TestComposition.CreateViewModel();
        vm.DisableDispatcherRouting = true;
        vm.IsCalibrationActive = true;

        // Ensure helmet is currently OFF
        vm.IsHelmetOn = false;

        // WHEN
        vm.ProcessVoiceCommand("computer, toggle visor");

        // THEN
        Assert.Equal("computer, toggle visor", vm.CalibrationDetectedText);
        Assert.Equal("Helmet Toggle Key", vm.CalibrationMatchedAction);
        Assert.True(vm.CalibrationConfidence > 0);
        
        // Verify action suppression (helmet should still be OFF)
        Assert.False(vm.IsHelmetOn);

        // WHEN (Stop calibration)
        vm.IsCalibrationActive = false;
        Assert.False(InputSimulator.BypassInputSimulation);
    }
}




