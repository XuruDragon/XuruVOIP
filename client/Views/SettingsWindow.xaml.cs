using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using Microsoft.Win32;
using NAudio.Wave;
using XuruVoipClient.Models;
using XuruVoipClient.ViewModels;
using XuruVoipClient.Services;

namespace XuruVoipClient.Views;

public partial class SettingsWindow : Window
{
    private readonly MainViewModel _vm;
    public MainViewModel ViewModel => _vm;
    private AppConfig Cfg => _vm.Config.Config;

    public SettingsWindow(MainViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = _vm.Config;

        LoadDevices();
        LoadMonitors();
        LoadLanguages();
        LoadCurrentValues();

        if (_vm.Stt != null)
        {
            _vm.Stt.DownloadCompleted += OnSttDownloadCompleted;
        }

        _vm.IsCalibrationActive = true;
    }

    private void LoadLanguages()
    {
        CbLanguage.Items.Clear();
        CbLanguage.Items.Add(new { Code = "en", Name = "English" });
        CbLanguage.Items.Add(new { Code = "fr", Name = "Français" });
        CbLanguage.Items.Add(new { Code = "de", Name = "Deutsch" });
        CbLanguage.Items.Add(new { Code = "es", Name = "Español" });
        CbLanguage.Items.Add(new { Code = "pt-BR", Name = "Português (BR)" });
        CbLanguage.Items.Add(new { Code = "pt-PT", Name = "Português (PT)" });
        CbLanguage.Items.Add(new { Code = "zh", Name = "简体中文" });
        CbLanguage.Items.Add(new { Code = "ja", Name = "日本語" });
        CbLanguage.DisplayMemberPath = "Name";
        CbLanguage.SelectedValuePath = "Code";

        string currentLang = Cfg.Language;
        if (string.IsNullOrEmpty(currentLang)) currentLang = "en";
        CbLanguage.SelectedValue = currentLang;
    }

    private void LoadDevices()
    {
        // Input devices
        CbInput.Items.Clear();
        for (int i = 0; i < WaveInEvent.DeviceCount; i++)
        {
            var cap = WaveInEvent.GetCapabilities(i);
            CbInput.Items.Add(cap.ProductName);
        }
        if (CbInput.Items.Count > 0)
            CbInput.SelectedIndex = Math.Min(Cfg.InputDeviceIndex, CbInput.Items.Count - 1);

        // Output devices
        CbOutput.Items.Clear();
        for (int i = 0; i < WaveOut.DeviceCount; i++)
        {
            var cap = WaveOut.GetCapabilities(i);
            CbOutput.Items.Add(cap.ProductName);
        }
        if (CbOutput.Items.Count > 0)
            CbOutput.SelectedIndex = Math.Min(Cfg.OutputDeviceIndex, CbOutput.Items.Count - 1);
    }

    private void LoadMonitors()
    {
        CbMonitor.Items.Clear();
        var screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            CbMonitor.Items.Add($"Monitor {i + 1}: {s.Bounds.Width}×{s.Bounds.Height}" +
                                 (s.Primary ? " (Primary)" : ""));
        }
        CbMonitor.SelectedIndex = Math.Min(Cfg.OcrMonitorIndex, screens.Length - 1);
    }

    private void LoadCurrentValues()
    {
        // Passwords (not bound directly by WPF security model)
        PbPassword.Password = Cfg.ServerPassword;
        PbUserPassword.Password = Cfg.UserPassword;

        // Sliders
        SlInputGain.Value = Cfg.InputGainDb;
        SlOutputGain.Value = Cfg.OutputGainPercent;
        SlProximityVolume.Value = Cfg.ProximityVolume;
        SlRadioVolume.Value = Cfg.RadioVolume;
        SlProfileVolume.Value = Cfg.ProfileVolume;
        SlVad.Value = Cfg.VadSensitivity;

        // Audio mode radio buttons
        if (Cfg.AudioMode == AudioMode.PTT) { RbPtt.IsChecked = true; ShowPttPanel(true); }
        else { RbVad.IsChecked = true; ShowPttPanel(false); }

        // Gain labels
        InputGainLabel.Text = $"{Cfg.InputGainDb:+0;-0;0} dB";
        OutputGainLabel.Text = $"{Cfg.OutputGainPercent:F0}%";
        ProximityVolumeLabel.Text = $"{Cfg.ProximityVolume:F0}%";
        RadioVolumeLabel.Text = $"{Cfg.RadioVolume:F0}%";
        ProfileVolumeLabel.Text = $"{Cfg.ProfileVolume:F0}%";

        // Position Tracking Source
        CbPosSource.Items.Clear();
        CbPosSource.Items.Add(new { Code = false, Name = System.Windows.Application.Current.TryFindResource("OptOcr") as string ?? "OCR Screen Scanner" });
        CbPosSource.Items.Add(new { Code = true, Name = System.Windows.Application.Current.TryFindResource("OptGrtpr") as string ?? "Game.log Reader (GRTPR)" });
        CbPosSource.DisplayMemberPath = "Name";
        CbPosSource.SelectedValuePath = "Code";
        CbPosSource.SelectedValue = Cfg.UseGrtpr;
        UpdateTrackingPanels(Cfg.UseGrtpr);

        // Overlay Position
        CbOverlayPosition.Items.Clear();
        CbOverlayPosition.Items.Add(new { Code = "TopLeft", Name = System.Windows.Application.Current.TryFindResource("OptTopLeft") as string ?? "Top-Left" });
        CbOverlayPosition.Items.Add(new { Code = "TopCenter", Name = System.Windows.Application.Current.TryFindResource("OptTopCenter") as string ?? "Top-Center" });
        CbOverlayPosition.Items.Add(new { Code = "TopRight", Name = System.Windows.Application.Current.TryFindResource("OptTopRight") as string ?? "Top-Right" });
        CbOverlayPosition.Items.Add(new { Code = "BottomLeft", Name = System.Windows.Application.Current.TryFindResource("OptBottomLeft") as string ?? "Bottom-Left" });
        CbOverlayPosition.Items.Add(new { Code = "BottomCenter", Name = System.Windows.Application.Current.TryFindResource("OptBottomCenter") as string ?? "Bottom-Center" });
        CbOverlayPosition.Items.Add(new { Code = "BottomRight", Name = System.Windows.Application.Current.TryFindResource("OptBottomRight") as string ?? "Bottom-Right" });
        CbOverlayPosition.DisplayMemberPath = "Name";
        CbOverlayPosition.SelectedValuePath = "Code";
        CbOverlayPosition.SelectedValue = Cfg.OverlayPosition;

        // HUD Theme
        CbHudTheme.Items.Clear();
        CbHudTheme.Items.Add(new { Code = "Aegis", Name = "Aegis (Milspec Green)" });
        CbHudTheme.Items.Add(new { Code = "Anvil", Name = "Anvil (Crimson Red)" });
        CbHudTheme.Items.Add(new { Code = "Drake", Name = "Drake (Amber/Rust)" });
        CbHudTheme.Items.Add(new { Code = "RSI", Name = "RSI (Pioneer Cobalt Blue)" });
        CbHudTheme.Items.Add(new { Code = "Origin", Name = "Origin (Luxury Ice Blue)" });
        CbHudTheme.DisplayMemberPath = "Name";
        CbHudTheme.SelectedValuePath = "Code";
        CbHudTheme.SelectedValue = Cfg.HudTheme ?? "Aegis";

        // Voice Changer settings
        CbVoiceChangerType.Items.Clear();
        CbVoiceChangerType.Items.Add(new { Code = "None", Name = "None" });
        CbVoiceChangerType.Items.Add(new { Code = "Alien", Name = "Alien Presets" });
        CbVoiceChangerType.Items.Add(new { Code = "Cyborg", Name = "Cyborg Modulator" });
        CbVoiceChangerType.Items.Add(new { Code = "Robotic", Name = "Robotic Synthesis" });
        CbVoiceChangerType.Items.Add(new { Code = "PitchShift", Name = "Custom Pitch Shift" });
        CbVoiceChangerType.DisplayMemberPath = "Name";
        CbVoiceChangerType.SelectedValuePath = "Code";
        CbVoiceChangerType.SelectedValue = Cfg.VoiceChangerType ?? "None";

        CbEnableVoiceChanger.IsChecked = Cfg.EnableVoiceChanger;
        SlVoicePitch.Value = Cfg.VoicePitchFactor;
        VoicePitchLabel.Text = $"{Cfg.VoicePitchFactor:F1}x";
        VoiceChangerControlsPanel.Visibility = Cfg.EnableVoiceChanger ? Visibility.Visible : Visibility.Collapsed;

        // Custom Modulator settings
        CbEnableCustomModulator.IsChecked = Cfg.EnableCustomModulator;
        SlCustomPitch.Value = Cfg.CustomPitchShift;
        CustomPitchLabel.Text = $"{Cfg.CustomPitchShift:F1}x";
        SlCustomRingFreq.Value = Cfg.CustomRingModFreq;
        CustomRingFreqLabel.Text = $"{Cfg.CustomRingModFreq:F0} Hz";
        SlCustomRingMix.Value = Cfg.CustomRingModMix;
        CustomRingMixLabel.Text = $"{Cfg.CustomRingModMix * 100:F0}%";
        SlCustomFlangerDepth.Value = Cfg.CustomFlangerDepth;
        CustomFlangerDepthLabel.Text = $"{Cfg.CustomFlangerDepth * 100:F0}%";
        SlCustomFlangerRate.Value = Cfg.CustomFlangerRate;
        CustomFlangerRateLabel.Text = $"{Cfg.CustomFlangerRate:F1} Hz";
        SlCustomFlangerFeedback.Value = Cfg.CustomFlangerFeedback;
        CustomFlangerFeedbackLabel.Text = $"{Cfg.CustomFlangerFeedback * 100:F0}%";
        CbCustomBitcrush.IsChecked = Cfg.CustomBitcrushEnabled;
        SlCustomBitcrushBits.Value = Cfg.CustomBitcrushBits;
        CustomBitcrushLabel.Text = $"{Cfg.CustomBitcrushBits} bits";
        CustomModulatorControlsPanel.Visibility = Cfg.EnableCustomModulator ? Visibility.Visible : Visibility.Collapsed;
        CustomBitcrushPanel.Visibility = Cfg.CustomBitcrushEnabled ? Visibility.Visible : Visibility.Collapsed;

        // Radar settings
        CbEnableRadar.IsChecked = Cfg.EnableRadar;
        SlRadarRange.Value = Cfg.RadarRange;
        RadarRangeLabel.Text = $"{Cfg.RadarRange:F0}m";
        RadarControlsPanel.Visibility = Cfg.EnableRadar ? Visibility.Visible : Visibility.Collapsed;

        // STT settings
        CbEnableStt.IsChecked = Cfg.EnableStt;
        SttWarningPanel.Visibility = (_vm?.Stt != null && !_vm.Stt.IsModelReady) ? Visibility.Visible : Visibility.Collapsed;

        // Companion App settings
        if (CbEnableCompanionApp != null)
        {
            CbEnableCompanionApp.IsChecked = Cfg.EnableCompanionApp;
        }
        if (CompanionPortPanel != null)
        {
            CompanionPortPanel.Visibility = Cfg.EnableCompanionApp ? Visibility.Visible : Visibility.Collapsed;
        }
        if (CbEnableCompanionMap != null)
        {
            CbEnableCompanionMap.IsChecked = Cfg.EnableCompanionMap;
            CbEnableCompanionMap.Visibility = Cfg.EnableCompanionApp ? Visibility.Visible : Visibility.Collapsed;
        }
        if (CbCompanionAllowLan != null)
        {
            CbCompanionAllowLan.IsChecked = Cfg.CompanionAllowLan;
        }
        UpdateCompanionLanHint();
        UpdateCompanionTokenDisplay();

        // Telemetry settings
        if (CbEnableTelemetry != null)
        {
            CbEnableTelemetry.IsChecked = Cfg.EnableTelemetry;
        }
        if (TelemetryPortPanel != null)
        {
            TelemetryPortPanel.Visibility = Cfg.EnableTelemetry ? Visibility.Visible : Visibility.Collapsed;
        }

        // Ship PA settings
        if (CbEnableShipPa != null)
        {
            CbEnableShipPa.IsChecked = Cfg.EnableShipPa;
        }
        if (ShipPaPanel != null)
        {
            ShipPaPanel.Visibility = Cfg.EnableShipPa ? Visibility.Visible : Visibility.Collapsed;
        }

        // Intercom Degradation settings
        if (CbEnableIntercomDegradation != null)
        {
            CbEnableIntercomDegradation.IsChecked = Cfg.EnableIntercomDegradation;
        }
        if (IntercomDegradationSubPanel != null)
        {
            IntercomDegradationSubPanel.Visibility = Cfg.EnableIntercomDegradation ? Visibility.Visible : Visibility.Collapsed;
        }
        if (CbIntercomShieldHits != null)
        {
            CbIntercomShieldHits.IsChecked = Cfg.IntercomShieldHitsEnabled;
        }
        if (CbIntercomCriticalPower != null)
        {
            CbIntercomCriticalPower.IsChecked = Cfg.IntercomCriticalPowerEnabled;
        }
        if (CbIntercomQuantumTravel != null)
        {
            CbIntercomQuantumTravel.IsChecked = Cfg.IntercomQuantumTravelEnabled;
        }

        // Voice Command settings
        if (CbEnableVoiceCommands != null)
        {
            CbEnableVoiceCommands.IsChecked = Cfg.EnableVoiceCommands;
        }
        if (VoiceCommandsSubPanel != null)
        {
            VoiceCommandsSubPanel.Visibility = Cfg.EnableVoiceCommands ? Visibility.Visible : Visibility.Collapsed;
        }
        if (VoiceCommandWarningPanel != null)
        {
            VoiceCommandWarningPanel.Visibility = (Cfg.EnableVoiceCommands && _vm?.Stt != null && !_vm.Stt.IsModelReady) ? Visibility.Visible : Visibility.Collapsed;
        }
        if (SlVoiceCommandConfidence != null)
        {
            SlVoiceCommandConfidence.Value = Cfg.VoiceCommandConfidence;
        }
        if (VoiceCommandConfidenceLabel != null)
        {
            VoiceCommandConfidenceLabel.Text = $"{Cfg.VoiceCommandConfidence:F2}";
        }

        // Translation Subtitles settings
        if (CbEnableTranslationSubtitles != null)
        {
            CbEnableTranslationSubtitles.IsChecked = Cfg.EnableTranslationSubtitles;
        }
        if (TranslationWarningPanel != null)
        {
            TranslationWarningPanel.Visibility = (Cfg.EnableTranslationSubtitles && _vm?.Stt != null && !_vm.Stt.IsModelReady) ? Visibility.Visible : Visibility.Collapsed;
        }

        // New Chimes settings loading
        if (CbPttChimeType != null)
        {
            CbPttChimeType.Items.Clear();
            CbPttChimeType.Items.Add(new { Code = "Military", Name = "Military" });
            CbPttChimeType.Items.Add(new { Code = "Vintage", Name = "Vintage" });
            CbPttChimeType.Items.Add(new { Code = "Industrial", Name = "Industrial" });
            CbPttChimeType.Items.Add(new { Code = "Alien", Name = "Alien" });
            CbPttChimeType.Items.Add(new { Code = "Custom", Name = "Custom" });
            CbPttChimeType.DisplayMemberPath = "Name";
            CbPttChimeType.SelectedValuePath = "Code";
            CbPttChimeType.SelectedValue = Cfg.PttChimeType ?? "Military";
        }

        if (SlChimeFrequency != null)
        {
            SlChimeFrequency.Value = Cfg.ChimeFrequency;
            ChimeFrequencyLabel.Text = $"{Cfg.ChimeFrequency:F0} Hz";
        }
        if (SlChimeDuration != null)
        {
            SlChimeDuration.Value = Cfg.ChimeDuration;
            ChimeDurationLabel.Text = $"{Cfg.ChimeDuration:F0} ms";
        }
        if (SlSquelchDuration != null)
        {
            SlSquelchDuration.Value = Cfg.SquelchDuration;
            SquelchDurationLabel.Text = $"{Cfg.SquelchDuration:F0} ms";
        }

        // Noise Gate
        if (SlNoiseGateThreshold != null)
        {
            SlNoiseGateThreshold.Value = Cfg.NoiseGateThreshold;
            NoiseGateThresholdLabel.Text = $"{Cfg.NoiseGateThreshold:F0} dB";
        }

        // PTT Latch
        if (CbEnablePttLatch != null)
        {
            CbEnablePttLatch.IsChecked = Cfg.EnablePttLatch;
        }

        if (CbHotkeysOnlyWhenGameFocused != null)
        {
            CbHotkeysOnlyWhenGameFocused.IsChecked = Cfg.HotkeysOnlyWhenGameFocused;
        }

        // TTS
        if (CbEnableTts != null)
        {
            CbEnableTts.IsChecked = Cfg.EnableTts;
        }

        if (CbHailRingtoneProfile != null)
        {
            CbHailRingtoneProfile.Items.Clear();
            CbHailRingtoneProfile.Items.Add(new { Code = "Aegis", Name = "Aegis" });
            CbHailRingtoneProfile.Items.Add(new { Code = "Anvil", Name = "Anvil" });
            CbHailRingtoneProfile.Items.Add(new { Code = "Drake", Name = "Drake" });
            CbHailRingtoneProfile.Items.Add(new { Code = "RSI", Name = "RSI" });
            CbHailRingtoneProfile.Items.Add(new { Code = "Origin", Name = "Origin" });
            CbHailRingtoneProfile.DisplayMemberPath = "Name";
            CbHailRingtoneProfile.SelectedValuePath = "Code";
            CbHailRingtoneProfile.SelectedValue = Cfg.HailRingtoneProfile ?? "Aegis";
        }

        // Wake Word
        if (CbEnableWakeWord != null)
        {
            CbEnableWakeWord.IsChecked = Cfg.EnableWakeWord;
        }

        // OCR region display
        UpdateRegionDisplay();

        // Custom chime designer load
        if (CbCustomChimeWaveform != null)
        {
            foreach (System.Windows.Controls.ComboBoxItem item in CbCustomChimeWaveform.Items)
            {
                if ((string)item.Content == Cfg.CustomChimeWaveform)
                {
                    CbCustomChimeWaveform.SelectedItem = item;
                    break;
                }
            }
        }
        if (SlCustomChimeStartFreq != null)
        {
            SlCustomChimeStartFreq.Value = Cfg.CustomChimeStartFreq;
            CustomChimeStartFreqLabel.Text = $"{Cfg.CustomChimeStartFreq} Hz";
        }
        if (SlCustomChimeEndFreq != null)
        {
            SlCustomChimeEndFreq.Value = Cfg.CustomChimeEndFreq;
            CustomChimeEndFreqLabel.Text = $"{Cfg.CustomChimeEndFreq} Hz";
        }
        if (SlCustomChimeAttack != null)
        {
            SlCustomChimeAttack.Value = Cfg.CustomChimeAttackMs;
            CustomChimeAttackLabel.Text = $"{Cfg.CustomChimeAttackMs} ms";
        }
        if (SlCustomChimeDecay != null)
        {
            SlCustomChimeDecay.Value = Cfg.CustomChimeDecayMs;
            CustomChimeDecayLabel.Text = $"{Cfg.CustomChimeDecayMs} ms";
        }
        UpdateCustomChimePanelVisibility();
        RedrawCustomChimeCanvas();
        if (ChimePreviewCanvas != null)
        {
            ChimePreviewCanvas.SizeChanged += (s, e) => RedrawCustomChimeCanvas();
        }

        // Voice Macros load
        LoadVoiceMacrosList();
    }

    private void UpdateTrackingPanels(bool useGrtpr)
    {
        if (OcrControlsPanel != null) OcrControlsPanel.Visibility = useGrtpr ? Visibility.Collapsed : Visibility.Visible;
        if (GrtprControlsPanel != null) GrtprControlsPanel.Visibility = useGrtpr ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateRegionDisplay()
    {
        var r = Cfg.OcrRegion;
        if (TbRegion != null)
            TbRegion.Text = $"X={r.X:F0} Y={r.Y:F0} W={r.Width:F0} H={r.Height:F0}";
    }

    private void CbPosSource_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Cfg == null || CbPosSource.SelectedValue == null) return;
        bool useGrtpr = (bool)CbPosSource.SelectedValue;
        Cfg.UseGrtpr = useGrtpr;
        UpdateTrackingPanels(useGrtpr);
    }

    private void CbOverlayPosition_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Cfg == null || CbOverlayPosition.SelectedValue == null) return;
        Cfg.OverlayPosition = (string)CbOverlayPosition.SelectedValue;
    }

    private void CbHudTheme_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Cfg == null || CbHudTheme.SelectedValue == null) return;
        Cfg.HudTheme = (string)CbHudTheme.SelectedValue;
    }

    // ─── Events ──────────────────────────────────────────────────────────────
    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string serverAddr = TxServer.Text.Trim();
        if (!System.Net.IPAddress.TryParse(serverAddr, out _))
        {
            string msg = System.Windows.Application.Current.TryFindResource("MsgInvalidServerAddress") as string 
                         ?? "The Server Address must be a valid IP address (e.g., 127.0.0.1).";
            string title = System.Windows.Application.Current.TryFindResource("TitleInvalidServerAddress") as string 
                           ?? "Invalid Server Address";
            System.Windows.MessageBox.Show(
                msg,
                title,
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        Cfg.ServerPassword = PbPassword.Password;
        Cfg.UserPassword = PbUserPassword.Password;
        _vm.SaveConfig();
        _vm.ApplySettings();
        Close();
    }

    private void CbLanguage_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Cfg == null || CbLanguage.SelectedValue == null) return;
        string selectedLang = (string)CbLanguage.SelectedValue;
        Cfg.Language = selectedLang;
        App.SetLanguage(selectedLang);
        _vm.RefreshLocalizedStrings();
    }

    private void CbMonitor_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        => Cfg.OcrMonitorIndex = CbMonitor.SelectedIndex;

    private void CbInput_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        => Cfg.InputDeviceIndex = CbInput.SelectedIndex;

    private void CbOutput_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        => Cfg.OutputDeviceIndex = CbOutput.SelectedIndex;

    private void CbPttChimeType_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Cfg == null || CbPttChimeType.SelectedValue == null) return;
        Cfg.PttChimeType = (string)CbPttChimeType.SelectedValue;
        UpdateCustomChimePanelVisibility();
    }

    private void UpdateCustomChimePanelVisibility()
    {
        if (CustomChimeDesignerPanel != null && CbPttChimeType != null)
        {
            CustomChimeDesignerPanel.Visibility = (string)CbPttChimeType.SelectedValue == "Custom" ? Visibility.Visible : Visibility.Collapsed;
            if (CustomChimeDesignerPanel.Visibility == Visibility.Visible)
            {
                RedrawCustomChimeCanvas();
            }
        }
    }

    private void SlChimeFrequency_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ChimeFrequencyLabel != null) ChimeFrequencyLabel.Text = $"{e.NewValue:F0} Hz";
        if (Cfg != null) Cfg.ChimeFrequency = (int)e.NewValue;
    }

    private void SlChimeDuration_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ChimeDurationLabel != null) ChimeDurationLabel.Text = $"{e.NewValue:F0} ms";
        if (Cfg != null) Cfg.ChimeDuration = (int)e.NewValue;
    }

    private void SlSquelchDuration_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SquelchDurationLabel != null) SquelchDurationLabel.Text = $"{e.NewValue:F0} ms";
        if (Cfg != null) Cfg.SquelchDuration = (int)e.NewValue;
    }

    private void SlNoiseGateThreshold_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (NoiseGateThresholdLabel != null) NoiseGateThresholdLabel.Text = $"{e.NewValue:F0} dB";
        if (Cfg != null) Cfg.NoiseGateThreshold = e.NewValue;
    }

    private void CbHailRingtoneProfile_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Cfg == null || CbHailRingtoneProfile.SelectedValue == null) return;
        Cfg.HailRingtoneProfile = (string)CbHailRingtoneProfile.SelectedValue;
    }

    private void SlInputGain_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (InputGainLabel != null) InputGainLabel.Text = $"{e.NewValue:+0;-0;0} dB";
        if (Cfg != null) Cfg.InputGainDb = e.NewValue;
    }

    private void SlOutputGain_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OutputGainLabel != null) OutputGainLabel.Text = $"{e.NewValue:F0}%";
        if (Cfg != null) Cfg.OutputGainPercent = e.NewValue;
    }

    private void SlProximityVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ProximityVolumeLabel != null) ProximityVolumeLabel.Text = $"{e.NewValue:F0}%";
        if (Cfg != null) Cfg.ProximityVolume = e.NewValue;
    }

    private void SlRadioVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RadioVolumeLabel != null) RadioVolumeLabel.Text = $"{e.NewValue:F0}%";
        if (Cfg != null) Cfg.RadioVolume = e.NewValue;
    }

    private void SlProfileVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ProfileVolumeLabel != null) ProfileVolumeLabel.Text = $"{e.NewValue:F0}%";
        if (Cfg != null) Cfg.ProfileVolume = e.NewValue;
    }

    private void SlVad_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Cfg != null) Cfg.VadSensitivity = (int)e.NewValue;
    }

    private void AudioMode_Changed(object sender, RoutedEventArgs e)
    {
        if (Cfg == null) return;
        Cfg.AudioMode = RbPtt.IsChecked == true ? AudioMode.PTT : AudioMode.VAD;
        ShowPttPanel(Cfg.AudioMode == AudioMode.PTT);
    }

    private void ShowPttPanel(bool ptt)
    {
        if (PttPanel != null) PttPanel.Visibility = ptt ? Visibility.Visible : Visibility.Collapsed;
        if (VadPanel != null) VadPanel.Visibility = ptt ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Hotkey_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // If it is just a modifier key, don't record it yet (wait for the actual key)
        if (key == Key.LeftCtrl || key == Key.RightCtrl ||
            key == Key.LeftAlt || key == Key.RightAlt ||
            key == Key.LeftShift || key == Key.RightShift ||
            key == Key.LWin || key == Key.RWin)
        {
            return;
        }

        var modifierKeys = e.KeyboardDevice.Modifiers;
        var parts = new System.Collections.Generic.List<string>();

        if (modifierKeys.HasFlag(ModifierKeys.Control))
            parts.Add("Ctrl");
        if (modifierKeys.HasFlag(ModifierKeys.Alt))
            parts.Add("Alt");
        if (modifierKeys.HasFlag(ModifierKeys.Shift))
            parts.Add("Shift");

        parts.Add(key.ToString());

        string hotkeyStr = string.Join(" + ", parts);

        if (sender is System.Windows.Controls.TextBox tb)
        {
            tb.Text = hotkeyStr;
            var binding = tb.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty);
            binding?.UpdateSource();
        }
    }

    private void PickRegion_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OcrRegionPicker(Cfg.OcrMonitorIndex, Cfg.OcrRegion);
        if (picker.ShowDialog() == true)
        {
            Cfg.OcrRegion = picker.SelectedRegion;
            UpdateRegionDisplay();
        }
    }

    private void BrowseLogPath_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Game Log (Game.log)|Game.log|All Files (*.*)|*.*",
            Title = "Select Star Citizen Game.log File"
        };
        if (dialog.ShowDialog() == true)
        {
            TxGameLogPath.Text = dialog.FileName;
            var binding = TxGameLogPath.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty);
            binding?.UpdateSource();
        }
    }

    private async void AutoDetectLogPath_Click(object sender, RoutedEventArgs e)
    {
        string? path;
        var button = sender as System.Windows.UIElement;
        try
        {
            if (button != null) button.IsEnabled = false;
            path = await StarCitizenDetector.DetectGameLogPathAsync();
        }
        catch (Exception ex)
        {
            LogService.Error("Star Citizen Game.log auto-detection failed", ex);
            path = null;
        }
        finally
        {
            if (button != null) button.IsEnabled = true;
        }
        if (!string.IsNullOrEmpty(path))
        {
            TxGameLogPath.Text = path;
            var binding = TxGameLogPath.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty);
            binding?.UpdateSource();
            System.Windows.MessageBox.Show(
                System.Windows.Application.Current.TryFindResource("MsgAutoDetectSuccess") as string ?? "Star Citizen Game.log successfully detected!",
                "Auto-Detect",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        else
        {
            System.Windows.MessageBox.Show(
                System.Windows.Application.Current.TryFindResource("MsgAutoDetectFail") as string ?? "Could not automatically detect Star Citizen Game.log path. Please browse for it manually.",
                "Auto-Detect",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    // ─── OCR preview refresh ─────────────────────────────────────────────────
    private void RefreshOcrPreview()
    {
        // Display last OCR raw text from the service (via ViewModel)
        TbOcrPreview.Text = "(reconnect OCR service to preview)";
    }

    private void VoiceChanger_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || VoiceChangerControlsPanel == null) return;
        bool enabled = CbEnableVoiceChanger.IsChecked == true;
        Cfg.EnableVoiceChanger = enabled;
        VoiceChangerControlsPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CbVoiceChangerType_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Cfg == null || CbVoiceChangerType.SelectedValue == null) return;
        Cfg.VoiceChangerType = (string)CbVoiceChangerType.SelectedValue;
    }

    private void SlVoicePitch_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VoicePitchLabel != null) VoicePitchLabel.Text = $"{e.NewValue:F1}x";
        if (Cfg != null) Cfg.VoicePitchFactor = (float)e.NewValue;
    }

    private void CustomModulator_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || CustomModulatorControlsPanel == null) return;
        bool enabled = CbEnableCustomModulator.IsChecked == true;
        Cfg.EnableCustomModulator = enabled;
        CustomModulatorControlsPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SlCustomPitch_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomPitchLabel != null) CustomPitchLabel.Text = $"{e.NewValue:F1}x";
        if (Cfg != null) Cfg.CustomPitchShift = (float)e.NewValue;
    }

    private void SlCustomRingFreq_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomRingFreqLabel != null) CustomRingFreqLabel.Text = $"{e.NewValue:F0} Hz";
        if (Cfg != null) Cfg.CustomRingModFreq = (float)e.NewValue;
    }

    private void SlCustomRingMix_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomRingMixLabel != null) CustomRingMixLabel.Text = $"{e.NewValue * 100:F0}%";
        if (Cfg != null) Cfg.CustomRingModMix = (float)e.NewValue;
    }

    private void SlCustomFlangerDepth_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomFlangerDepthLabel != null) CustomFlangerDepthLabel.Text = $"{e.NewValue * 100:F0}%";
        if (Cfg != null) Cfg.CustomFlangerDepth = (float)e.NewValue;
    }

    private void SlCustomFlangerRate_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomFlangerRateLabel != null) CustomFlangerRateLabel.Text = $"{e.NewValue:F1} Hz";
        if (Cfg != null) Cfg.CustomFlangerRate = (float)e.NewValue;
    }

    private void SlCustomFlangerFeedback_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomFlangerFeedbackLabel != null) CustomFlangerFeedbackLabel.Text = $"{e.NewValue * 100:F0}%";
        if (Cfg != null) Cfg.CustomFlangerFeedback = (float)e.NewValue;
    }

    private void CustomBitcrush_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || CustomBitcrushPanel == null) return;
        bool enabled = CbCustomBitcrush.IsChecked == true;
        Cfg.CustomBitcrushEnabled = enabled;
        CustomBitcrushPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SlCustomBitcrushBits_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomBitcrushLabel != null) CustomBitcrushLabel.Text = $"{e.NewValue:F0} bits";
        if (Cfg != null) Cfg.CustomBitcrushBits = (int)e.NewValue;
    }

    private void Radar_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || RadarControlsPanel == null) return;
        bool enabled = CbEnableRadar.IsChecked == true;
        Cfg.EnableRadar = enabled;
        RadarControlsPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SlRadarRange_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RadarRangeLabel != null) RadarRangeLabel.Text = $"{e.NewValue:F0}m";
        if (Cfg != null) Cfg.RadarRange = e.NewValue;
    }

    private void Stt_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || SttWarningPanel == null) return;
        bool enabled = CbEnableStt.IsChecked == true;
        Cfg.EnableStt = enabled;
        SttWarningPanel.Visibility = (_vm?.Stt != null && !_vm.Stt.IsModelReady) ? Visibility.Visible : Visibility.Collapsed;

        if (enabled && _vm?.Stt != null && !_vm.Stt.IsModelReady)
        {
            _ = _vm.Stt.EnsureModelDownloadedAsync();
        }
    }

    private void CompanionApp_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || CompanionPortPanel == null) return;
        bool enabled = CbEnableCompanionApp.IsChecked == true;
        Cfg.EnableCompanionApp = enabled;
        CompanionPortPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (CbEnableCompanionMap != null)
        {
            CbEnableCompanionMap.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private bool _companionTokenVisible;

    private static string Localized(string key, string fallback) =>
        System.Windows.Application.Current?.TryFindResource(key) as string ?? fallback;

    private void CompanionAllowLan_Changed(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || CbCompanionAllowLan == null) return;
        Cfg.CompanionAllowLan = CbCompanionAllowLan.IsChecked == true;
        UpdateCompanionLanHint();
    }

    private void UpdateCompanionLanHint()
    {
        if (TbCompanionLanHint == null || Cfg == null) return;
        TbCompanionLanHint.Visibility = Cfg.CompanionAllowLan ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Shows the token masked by default, so it is not exposed on screen captures.</summary>
    private void UpdateCompanionTokenDisplay()
    {
        if (TxCompanionToken == null || Cfg == null) return;
        string token = Cfg.CompanionToken ?? "";
        if (_companionTokenVisible || token.Length <= 4)
        {
            TxCompanionToken.Text = token;
        }
        else
        {
            TxCompanionToken.Text = token.Substring(0, 4) + new string('•', 16);
        }
        if (BtnCompanionTokenShow != null)
        {
            BtnCompanionTokenShow.Content = _companionTokenVisible
                ? Localized("BtnCompanionTokenHide", "Hide")
                : Localized("BtnCompanionTokenShow", "Show");
        }
    }

    private void CompanionTokenShow_Click(object sender, RoutedEventArgs e)
    {
        _companionTokenVisible = !_companionTokenVisible;
        UpdateCompanionTokenDisplay();
    }

    private void CompanionTokenCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(Cfg.CompanionToken ?? "");
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to copy companion token to clipboard", ex);
        }
    }

    private void CompanionTokenRegenerate_Click(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(
            Localized("MsgCompanionTokenRegenerateConfirm", "Generate a new token? Phones and tablets already connected will stop working until they scan the new QR code."),
            Localized("TitleCompanionTokenRegenerate", "Regenerate token"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        // The running server reads the token from the configuration, so the change applies immediately
        Cfg.CompanionToken = CompanionSecurity.GenerateToken();
        _vm.SaveConfig();
        UpdateCompanionTokenDisplay();
    }

    private void ShowQrCode_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string localIp = CompanionAppService.GetLocalIPAddress();
            int port = 8891;
            if (int.TryParse(TxCompanionPort.Text, out int parsedPort))
            {
                port = parsedPort;
            }
            else if (Cfg != null)
            {
                port = Cfg.CompanionAppPort;
            }

            string url = $"http://{localIp}:{port}/#token={Uri.EscapeDataString(Cfg?.CompanionToken ?? "")}";
            var qrWindow = new QrCodeWindow(url);
            qrWindow.Owner = this;
            qrWindow.ShowDialog();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Could not show QR Code window: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Telemetry_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || TelemetryPortPanel == null) return;
        bool enabled = CbEnableTelemetry.IsChecked == true;
        Cfg.EnableTelemetry = enabled;
        TelemetryPortPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShipPa_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || ShipPaPanel == null) return;
        bool enabled = CbEnableShipPa.IsChecked == true;
        Cfg.EnableShipPa = enabled;
        ShipPaPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void IntercomDegradation_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || IntercomDegradationSubPanel == null) return;
        bool enabled = CbEnableIntercomDegradation.IsChecked == true;
        Cfg.EnableIntercomDegradation = enabled;
        IntercomDegradationSubPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void VoiceCommands_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null || VoiceCommandsSubPanel == null) return;
        bool enabled = CbEnableVoiceCommands.IsChecked == true;
        Cfg.EnableVoiceCommands = enabled;
        VoiceCommandsSubPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (VoiceCommandWarningPanel != null)
        {
            VoiceCommandWarningPanel.Visibility = (enabled && _vm?.Stt != null && !_vm.Stt.IsModelReady) ? Visibility.Visible : Visibility.Collapsed;
        }

        if (enabled && _vm?.Stt != null && !_vm.Stt.IsModelReady)
        {
            _ = _vm.Stt.EnsureModelDownloadedAsync();
        }
    }

    private void TranslationSubtitles_ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Cfg == null) return;
        bool enabled = CbEnableTranslationSubtitles.IsChecked == true;
        Cfg.EnableTranslationSubtitles = enabled;
        if (TranslationWarningPanel != null)
        {
            TranslationWarningPanel.Visibility = (enabled && _vm?.Stt != null && !_vm.Stt.IsModelReady) ? Visibility.Visible : Visibility.Collapsed;
        }

        if (enabled && _vm?.Stt != null && !_vm.Stt.IsModelReady)
        {
            _ = _vm.Stt.EnsureModelDownloadedAsync();
        }
    }

    private void SlVoiceCommandConfidence_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VoiceCommandConfidenceLabel != null) VoiceCommandConfidenceLabel.Text = $"{e.NewValue:F2}";
        if (Cfg != null) Cfg.VoiceCommandConfidence = e.NewValue;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_vm != null)
        {
            _vm.IsCalibrationActive = false;
            _vm.IsCalibrationListening = false;
        }
        if (_vm?.Stt != null)
        {
            _vm.Stt.DownloadCompleted -= OnSttDownloadCompleted;
        }
    }

    private void OnSttDownloadCompleted()
    {
        Dispatcher.Invoke(() =>
        {
            if (SttWarningPanel != null)
            {
                SttWarningPanel.Visibility = Visibility.Collapsed;
            }
            if (VoiceCommandWarningPanel != null)
            {
                VoiceCommandWarningPanel.Visibility = Visibility.Collapsed;
            }
            if (TranslationWarningPanel != null)
            {
                TranslationWarningPanel.Visibility = Visibility.Collapsed;
            }
        });
    }

    private void ToggleCalibration_Click(object sender, RoutedEventArgs e)
    {
        if (_vm != null)
        {
            _vm.IsCalibrationListening = !_vm.IsCalibrationListening;
        }
    }

    // ─── Custom Chime Designer Drawing & Event Handlers ───────────────────────
    private void RedrawCustomChimeCanvas()
    {
        if (ChimePreviewCanvas == null) return;
        ChimePreviewCanvas.Children.Clear();

        double width = ChimePreviewCanvas.ActualWidth;
        double height = ChimePreviewCanvas.ActualHeight;
        if (width <= 0) width = 450;
        if (height <= 0) height = 100;

        int attackMs = Cfg.CustomChimeAttackMs;
        int decayMs = Cfg.CustomChimeDecayMs;
        double totalMs = attackMs + decayMs;
        if (totalMs <= 0) totalMs = 1;

        double xAttack = width * (attackMs / totalMs);

        // Draw Envelope Polygon
        var envPolygon = new System.Windows.Shapes.Polygon
        {
            Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 0, 191, 255)),
            Stroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(120, 0, 191, 255)),
            StrokeThickness = 1
        };
        envPolygon.Points.Add(new System.Windows.Point(0, height - 10));
        envPolygon.Points.Add(new System.Windows.Point(xAttack, 10));
        envPolygon.Points.Add(new System.Windows.Point(width, height - 10));
        envPolygon.Points.Add(new System.Windows.Point(width, height - 10));
        ChimePreviewCanvas.Children.Add(envPolygon);

        // Draw Waveform Polyline
        var wavePolyline = new System.Windows.Shapes.Polyline
        {
            Stroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.DeepSkyBlue),
            StrokeThickness = 1.5
        };

        string waveform = Cfg.CustomChimeWaveform ?? "Sine";
        double startFreq = Cfg.CustomChimeStartFreq;
        double endFreq = Cfg.CustomChimeEndFreq;
        double totalSec = totalMs / 1000.0;
        double attackSec = attackMs / 1000.0;
        double decaySec = decayMs / 1000.0;

        int numPoints = 300;
        for (int i = 0; i <= numPoints; i++)
        {
            double pct = (double)i / numPoints;
            double x = pct * width;
            double t = pct * totalSec;

            // Envelope
            double amp = 0;
            if (t < attackSec)
            {
                amp = attackSec > 0 ? t / attackSec : 1.0;
            }
            else
            {
                amp = decaySec > 0 ? Math.Max(0.0, 1.0 - (t - attackSec) / decaySec) : 0.0;
            }

            // Sweep phase
            double theta = 2.0 * Math.PI * (startFreq * t + (endFreq - startFreq) * t * t / (2.0 * totalSec));
            double waveVal = 0;

            switch (waveform)
            {
                case "Triangle":
                    waveVal = (2.0 / Math.PI) * Math.Asin(Math.Sin(theta));
                    break;
                case "Square":
                    waveVal = Math.Sign(Math.Sin(theta));
                    break;
                case "Sawtooth":
                    waveVal = 2.0 * ((theta / (2.0 * Math.PI)) % 1.0) - 1.0;
                    break;
                case "Sine":
                default:
                    waveVal = Math.Sin(theta);
                    break;
            }

            double y = (height / 2.0) + waveVal * amp * (height / 2.0 - 15);
            wavePolyline.Points.Add(new System.Windows.Point(x, y));
        }

        ChimePreviewCanvas.Children.Add(wavePolyline);
    }

    private void SlCustomChimeStartFreq_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomChimeStartFreqLabel != null) CustomChimeStartFreqLabel.Text = $"{e.NewValue:F0} Hz";
        if (Cfg != null)
        {
            Cfg.CustomChimeStartFreq = (int)e.NewValue;
            RedrawCustomChimeCanvas();
        }
    }

    private void SlCustomChimeEndFreq_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomChimeEndFreqLabel != null) CustomChimeEndFreqLabel.Text = $"{e.NewValue:F0} Hz";
        if (Cfg != null)
        {
            Cfg.CustomChimeEndFreq = (int)e.NewValue;
            RedrawCustomChimeCanvas();
        }
    }

    private void SlCustomChimeAttack_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomChimeAttackLabel != null) CustomChimeAttackLabel.Text = $"{e.NewValue:F0} ms";
        if (Cfg != null)
        {
            Cfg.CustomChimeAttackMs = (int)e.NewValue;
            RedrawCustomChimeCanvas();
        }
    }

    private void SlCustomChimeDecay_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CustomChimeDecayLabel != null) CustomChimeDecayLabel.Text = $"{e.NewValue:F0} ms";
        if (Cfg != null)
        {
            Cfg.CustomChimeDecayMs = (int)e.NewValue;
            RedrawCustomChimeCanvas();
        }
    }

    private void CbCustomChimeWaveform_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Cfg == null || CbCustomChimeWaveform.SelectedValue == null) return;
        var selectedItem = CbCustomChimeWaveform.SelectedItem as System.Windows.Controls.ComboBoxItem;
        if (selectedItem != null)
        {
            Cfg.CustomChimeWaveform = selectedItem.Content.ToString();
            RedrawCustomChimeCanvas();
        }
    }

    private void BtnPlayPreview_Click(object sender, RoutedEventArgs e)
    {
        if (_vm?.Playback != null)
        {
            _vm.Playback.PlayPreviewChime(
                Cfg.CustomChimeWaveform ?? "Sine",
                Cfg.CustomChimeStartFreq,
                Cfg.CustomChimeEndFreq,
                Cfg.CustomChimeAttackMs,
                Cfg.CustomChimeDecayMs
            );
        }
    }

    // ─── Voice Macros Event Handlers ──────────────────────────────────────────
    private void LoadVoiceMacrosList()
    {
        if (LbMacros == null) return;
        LbMacros.Items.Clear();
        if (Cfg.VoiceMacros != null)
        {
            foreach (var macro in Cfg.VoiceMacros)
            {
                LbMacros.Items.Add(macro);
            }
        }
        LbMacros.DisplayMemberPath = "Name";
        MacroDetailsPanel.Visibility = Visibility.Collapsed;
        StepEditPanel.Visibility = Visibility.Collapsed;
    }

    private bool _isUpdatingMacro = false;
    private bool _isUpdatingStep = false;

    private void LbMacros_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (LbMacros.SelectedItem is VoiceMacro macro)
        {
            MacroDetailsPanel.Visibility = Visibility.Visible;
            
            _isUpdatingMacro = true;
            TbMacroName.Text = macro.Name;
            TbMacroTrigger.Text = macro.TriggerPhrase;
            _isUpdatingMacro = false;

            LoadMacroSteps(macro);
        }
        else
        {
            MacroDetailsPanel.Visibility = Visibility.Collapsed;
            StepEditPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void LoadMacroSteps(VoiceMacro macro)
    {
        if (LbMacroSteps == null) return;
        LbMacroSteps.Items.Clear();
        if (macro.Steps != null)
        {
            foreach (var step in macro.Steps)
            {
                LbMacroSteps.Items.Add(step);
            }
        }
        StepEditPanel.Visibility = Visibility.Collapsed;
    }

    private void LbMacroSteps_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (LbMacroSteps.SelectedItem is VoiceMacroStep step)
        {
            StepEditPanel.Visibility = Visibility.Visible;
            _isUpdatingStep = true;
            TbStepKey.Text = step.Key;
            SlStepDelay.Value = step.DelayMs;
            StepDelayLabel.Text = $"{step.DelayMs} ms";
            _isUpdatingStep = false;
        }
        else
        {
            StepEditPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void TbMacroName_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_isUpdatingMacro) return;
        if (LbMacros.SelectedItem is VoiceMacro macro)
        {
            macro.Name = TbMacroName.Text;
            LbMacros.Items.Refresh();
        }
    }

    private void TbMacroTrigger_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_isUpdatingMacro) return;
        if (LbMacros.SelectedItem is VoiceMacro macro)
        {
            macro.TriggerPhrase = TbMacroTrigger.Text;
        }
    }

    private void TbStepKey_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Back)
        {
            if (LbMacroSteps.SelectedItem is VoiceMacroStep step)
            {
                step.Key = "None";
                TbStepKey.Text = "None";
                LbMacroSteps.Items.Refresh();
            }
            return;
        }

        if (key == Key.LeftCtrl || key == Key.RightCtrl ||
            key == Key.LeftAlt || key == Key.RightAlt ||
            key == Key.LeftShift || key == Key.RightShift ||
            key == Key.LWin || key == Key.RWin)
        {
            return;
        }

        var modifierKeys = e.KeyboardDevice.Modifiers;
        var parts = new System.Collections.Generic.List<string>();

        if (modifierKeys.HasFlag(ModifierKeys.Control))
            parts.Add("Ctrl");
        if (modifierKeys.HasFlag(ModifierKeys.Alt))
            parts.Add("Alt");
        if (modifierKeys.HasFlag(ModifierKeys.Shift))
            parts.Add("Shift");

        parts.Add(key.ToString());

        string hotkeyStr = string.Join(" + ", parts);

        if (LbMacroSteps.SelectedItem is VoiceMacroStep stepToUpdate)
        {
            stepToUpdate.Key = hotkeyStr;
            TbStepKey.Text = hotkeyStr;
            LbMacroSteps.Items.Refresh();
        }
    }

    private void SlStepDelay_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingStep) return;
        if (StepDelayLabel != null) StepDelayLabel.Text = $"{e.NewValue:F0} ms";
        if (LbMacroSteps.SelectedItem is VoiceMacroStep step)
        {
            step.DelayMs = (int)e.NewValue;
            LbMacroSteps.Items.Refresh();
        }
    }

    private void BtnAddMacro_Click(object sender, RoutedEventArgs e)
    {
        var newMacro = new VoiceMacro
        {
            Name = "New Macro",
            TriggerPhrase = "trigger macro",
            Steps = new System.Collections.Generic.List<VoiceMacroStep>()
        };
        Cfg.VoiceMacros.Add(newMacro);
        LbMacros.Items.Add(newMacro);
        LbMacros.SelectedItem = newMacro;
    }

    private void BtnDeleteMacro_Click(object sender, RoutedEventArgs e)
    {
        if (LbMacros.SelectedItem is VoiceMacro macro)
        {
            Cfg.VoiceMacros.Remove(macro);
            LbMacros.Items.Remove(macro);
            LbMacros.SelectedItem = null;
        }
    }

    private void BtnAddStep_Click(object sender, RoutedEventArgs e)
    {
        if (LbMacros.SelectedItem is VoiceMacro macro)
        {
            var newStep = new VoiceMacroStep
            {
                Key = "None",
                DelayMs = 100
            };
            macro.Steps.Add(newStep);
            LbMacroSteps.Items.Add(newStep);
            LbMacroSteps.SelectedItem = newStep;
        }
    }

    private void BtnDeleteStep_Click(object sender, RoutedEventArgs e)
    {
        if (LbMacros.SelectedItem is VoiceMacro macro && LbMacroSteps.SelectedItem is VoiceMacroStep step)
        {
            macro.Steps.Remove(step);
            LbMacroSteps.Items.Remove(step);
            LbMacroSteps.SelectedItem = null;
        }
    }

    private void BtnMoveStepUp_Click(object sender, RoutedEventArgs e)
    {
        if (LbMacros.SelectedItem is VoiceMacro macro && LbMacroSteps.SelectedItem is VoiceMacroStep step)
        {
            int index = macro.Steps.IndexOf(step);
            if (index > 0)
            {
                macro.Steps.RemoveAt(index);
                macro.Steps.Insert(index - 1, step);
                LoadMacroSteps(macro);
                LbMacroSteps.SelectedItem = step;
            }
        }
    }

    private void BtnMoveStepDown_Click(object sender, RoutedEventArgs e)
    {
        if (LbMacros.SelectedItem is VoiceMacro macro && LbMacroSteps.SelectedItem is VoiceMacroStep step)
        {
            int index = macro.Steps.IndexOf(step);
            if (index >= 0 && index < macro.Steps.Count - 1)
            {
                macro.Steps.RemoveAt(index);
                macro.Steps.Insert(index + 1, step);
                LoadMacroSteps(macro);
                LbMacroSteps.SelectedItem = step;
            }
        }
    }

    // ─── Microphone Test Event Handler ───────────────────────────────────────
    private async void BtnMicTest_Click(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        BtnMicTest.IsEnabled = false;
        TxtMicTestStatus.Text = TryFindResource("TxtMicTestRecording") as string ?? "Recording 5 seconds, speak now...";
        try
        {
            var preview = CbMicTestPreview.SelectedIndex switch
            {
                1 => MicTestPreview.Radio,
                2 => MicTestPreview.PublicAddress,
                _ => MicTestPreview.Proximity
            };
            MicTestResult result = await _vm.RunMicTestAsync(preview);
            string key = result switch
            {
                MicTestResult.Played => "TxtMicTestPlaying",
                MicTestResult.AudioNotRunning => "TxtMicTestNotRunning",
                MicTestResult.NoAudio => "TxtMicTestNoAudio",
                _ => "TxtMicTestRecording"
            };
            TxtMicTestStatus.Text = TryFindResource(key) as string ?? "";
        }
        catch (Exception ex)
        {
            LogService.Error("Microphone test failed", ex);
            TxtMicTestStatus.Text = TryFindResource("TxtMicTestNoAudio") as string ?? "";
        }
        finally
        {
            BtnMicTest.IsEnabled = true;
        }
    }

    // ─── Network Diagnostics Event Handlers ──────────────────────────────────
    private async void BtnRunDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        BtnRunDiagnostics.IsEnabled = false;
        BtnRunDiagnostics.Content = "Running...";
        await _vm.RunNetworkDiagnosticsAsync();
        BtnRunDiagnostics.Content = FindResource("BtnRunDiagnostics") as string ?? "Run Network Diagnostics";
        BtnRunDiagnostics.IsEnabled = true;
    }
}
