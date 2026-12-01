namespace XuruVoipClient.ViewModels;

/// <summary>Outcome of <see cref="MainViewModel.RunMicTestAsync"/>.</summary>
public enum MicTestResult
{
    /// <summary>The recording was played back locally.</summary>
    Played,
    /// <summary>The microphone is not open (the client is not connected to an audio server).</summary>
    AudioNotRunning,
    /// <summary>No samples were captured during the recording window.</summary>
    NoAudio,
    /// <summary>A test is already running.</summary>
    Busy
}

/// <summary>Effect applied when the microphone test plays the recording back.</summary>
public enum MicTestPreview
{
    /// <summary>Voice effects only, as heard in proximity.</summary>
    Proximity,
    /// <summary>Voice effects and the radio filter.</summary>
    Radio,
    /// <summary>Voice effects and the PA megaphone filter.</summary>
    PublicAddress
}
