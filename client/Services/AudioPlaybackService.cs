using Concentus;
using Concentus.Structs;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using XuruVoipClient.Models;

namespace XuruVoipClient.Services;

/// <summary>
/// Decodes incoming Opus frames from remote players and plays them back through the selected output device.
/// Supports per-player volume control, a global output gain, distance attenuation, and stereo 3D spatial panning.
/// </summary>
public class AudioPlaybackService : IDisposable
{
    private const int SampleRate = 48000;
    private const int Channels = 1; // Input Opus frames are mono (1 channel)
    private const int FrameSizeMs = 20;
    private const int FrameSamples = SampleRate * FrameSizeMs / 1000;
    // Largest Opus frame (120 ms) so that any valid packet fits in the decode buffer
    private const int MaxOpusFrameSamples = SampleRate * 120 / 1000;

    private WaveOutEvent? _waveOut;
    private MixingSampleProvider? _mixer;
    private readonly WaveFormat _monoFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 1);
    private readonly WaveFormat _stereoFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

    // Per-player: decoder + BufferedWaveProvider + PanningSampleProvider + VolumeSampleProvider
    private readonly Dictionary<string, PlayerAudioTrack> _tracks = [];
    private readonly object _lock = new();

    private double _outputGainLinear = 1.0;
    private bool _disposed;

    private float[] KeyDownChime = Array.Empty<float>();
    private float[] KeyUpChime = Array.Empty<float>();
    private static readonly float[] PaKlaxonChime;
    private static readonly float[] OutgoingHailChime;
    private static readonly float[] IncomingHailChime;
    private static readonly float[] HailConnectedChime;
    private static readonly float[] HailDisconnectedChime;

    private float[] _outgoingHailChime = Array.Empty<float>();
    private float[] _incomingHailChime = Array.Empty<float>();
    private float[] _hailConnectedChime = Array.Empty<float>();
    private float[] _hailDisconnectedChime = Array.Empty<float>();

    private string _pttChimeType = "Military";
    public string PttChimeType
    {
        get => _pttChimeType;
        set
        {
            if (_pttChimeType != value)
            {
                _pttChimeType = value;
                RegeneratePttChimes();
            }
        }
    }

    private string _hailRingtoneProfile = "Aegis";
    public string HailRingtoneProfile
    {
        get => _hailRingtoneProfile;
        set
        {
            if (_hailRingtoneProfile != value)
            {
                _hailRingtoneProfile = value;
                RegenerateHailChimes();
            }
        }
    }

    static AudioPlaybackService()
    {
        PaKlaxonChime = GeneratePaKlaxonChime();
        OutgoingHailChime = GenerateOutgoingHailChime();
        IncomingHailChime = GenerateIncomingHailChime();
        HailConnectedChime = GenerateHailConnectedChime();
        HailDisconnectedChime = GenerateHailDisconnectedChime();
    }

    /// <summary>Configuration read when chimes are regenerated; null means the built-in defaults.</summary>
    private readonly ConfigService? _config;

    /// <param name="config">
    /// Configuration read by chime generation (chime type, custom chimes, hail ringtone). The chimes are
    /// generated from it right away, so the saved hail ringtone and PTT chime settings apply from startup;
    /// null uses the built-in defaults.
    /// </param>
    public AudioPlaybackService(ConfigService? config = null)
    {
        _config = config;
        RegeneratePttChimes();
        RegenerateHailChimes();
    }

    public void RegeneratePttChimes()
    {
        lock (_lock)
        {
            // 1. Generate standard chimes based on selected type
            switch (_pttChimeType?.ToLowerInvariant())
            {
                case "industrial":
                    KeyDownChime = GenerateIndustrialKeyDownChime();
                    KeyUpChime = GenerateIndustrialKeyUpChime();
                    break;
                case "alien":
                    KeyDownChime = GenerateAlienKeyDownChime();
                    KeyUpChime = GenerateAlienKeyUpChime();
                    break;
                case "vintage":
                    KeyDownChime = GenerateVintageKeyDownChime();
                    KeyUpChime = GenerateVintageKeyUpChime();
                    break;
                case "custom":
                    var customCfg = _config?.Config;
                    string customWaveform = customCfg?.CustomChimeWaveform ?? "Sine";
                    int customStartFreq = customCfg?.CustomChimeStartFreq ?? 800;
                    int customEndFreq = customCfg?.CustomChimeEndFreq ?? 1000;
                    int customAttack = customCfg?.CustomChimeAttackMs ?? 50;
                    int customDecay = customCfg?.CustomChimeDecayMs ?? 150;
                    KeyDownChime = GenerateCustomChime(customWaveform, customStartFreq, customEndFreq, customAttack, customDecay);
                    KeyUpChime = GenerateKeyUpChime(_config?.Config);
                    break;
                case "military":
                default:
                    KeyDownChime = GenerateKeyDownChime(_config?.Config);
                    KeyUpChime = GenerateKeyUpChime(_config?.Config);
                    break;
            }

            // 2. If custom chimes are enabled, override with custom files if they exist
            if (EnableCustomChimes)
            {
                string appDir = AppDomain.CurrentDomain.BaseDirectory;
                string resourcesDir = System.IO.Path.Combine(appDir, "Resources");
                
                string wavDown = System.IO.Path.Combine(resourcesDir, "radio_key_down.wav");
                string mp3Down = System.IO.Path.Combine(resourcesDir, "radio_key_down.mp3");
                float[]? customDown = LoadCustomChimeFile(wavDown) ?? LoadCustomChimeFile(mp3Down);
                if (customDown != null)
                {
                    KeyDownChime = customDown;
                }

                string wavUp = System.IO.Path.Combine(resourcesDir, "radio_key_up.wav");
                string mp3Up = System.IO.Path.Combine(resourcesDir, "radio_key_up.mp3");
                float[]? customUp = LoadCustomChimeFile(wavUp) ?? LoadCustomChimeFile(mp3Up);
                if (customUp != null)
                {
                    KeyUpChime = customUp;
                }
            }
        }
    }

    public bool ProximityMuted { get; set; } = false;
    public bool RadioMuted { get; set; } = false;
    public bool ProfileMuted { get; set; } = false;

    public double ProximityVolume { get; set; } = 100.0;
    public double RadioVolume { get; set; } = 100.0;
    public double ProfileVolume { get; set; } = 100.0;

    // Spatial Audio & Modulation State
    public bool EnableSpatialAudio { get; set; } = true;
    private bool _enableHrtfBinaural = false;
    public bool EnableHrtfBinaural
    {
        get => _enableHrtfBinaural;
        set
        {
            if (_enableHrtfBinaural != value)
            {
                _enableHrtfBinaural = value;
                lock (_lock)
                {
                    foreach (var track in _tracks.Values)
                    {
                        track.Panning.EnableHrtf = value;
                    }
                }
            }
        }
    }
    public bool EnableRadioDegradation { get; set; } = true;
    public bool EnablePttChimes { get; set; } = true;
    public bool EnableEnvironmentalAcoustics { get; set; } = true;
    public bool EnableAtmosphereSimulation { get; set; } = false;
    public bool EnableHelmetModulator { get; set; } = true;
    public bool EnableStt { get; set; } = false;
    public bool EnableShipPa { get; set; } = true;
    public bool EnableVisorSpectrogram { get; set; } = false;

    // Intercom Degradation
    public bool EnableIntercomDegradation { get; set; } = false;
    public bool IntercomShieldHitsEnabled { get; set; } = true;
    public bool IntercomCriticalPowerEnabled { get; set; } = true;
    public bool IntercomQuantumTravelEnabled { get; set; } = true;
    public IntercomDegradationState CurrentIntercomState { get; set; } = IntercomDegradationState.Normal;
    public bool EnableRadioDelay { get; set; } = false;
    private bool _enableCustomChimes = false;
    public bool EnableCustomChimes
    {
        get => _enableCustomChimes;
        set
        {
            if (_enableCustomChimes != value)
            {
                _enableCustomChimes = value;
                RegeneratePttChimes();
            }
        }
    }

    public event Action<string, float[], byte>? SttAudioChunkReady;

    public double ListenerX { get; set; }
    public double ListenerY { get; set; }
    public double ListenerZ { get; set; }
    public double ListenerHeadingX { get; set; } = 0.0;
    public double ListenerHeadingY { get; set; } = 1.0; // Default facing North (+Y)

    private static float[] GenerateKeyDownChime(AppConfig? cfg)
    {
        int freqVal = (cfg != null) ? cfg.ChimeFrequency : 900;
        int durationMs = (cfg != null) ? cfg.ChimeDuration : 50;

        // durationMs chime at 48000Hz
        int samples = 48000 * durationMs / 1000;
        if (samples <= 0) samples = 1;
        float[] buffer = new float[samples];
        double durSec = durationMs / 1000.0;
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            // frequency sweep from freqVal down to freqVal - 200Hz
            double freq = freqVal - (durSec > 0 ? (t / durSec) * 200.0 : 0);
            double angle = 2 * Math.PI * freq * t;
            float sample = (float)Math.Sin(angle);

            // Envelope: linear fade-in (5ms) and fade-out (5ms)
            float env = 1.0f;
            int fadeSamples = Math.Min(240, samples / 2);
            if (fadeSamples > 0)
            {
                if (i < fadeSamples) env = (float)i / fadeSamples;
                else if (i > samples - fadeSamples) env = (float)(samples - i) / fadeSamples;
            }

            buffer[i] = sample * env * 0.15f; // Quiet chime (15%)
        }
        return buffer;
    }

    private static float[] GenerateKeyUpChime(AppConfig? cfg)
    {
        int durationMs = (cfg != null) ? cfg.SquelchDuration : 180;

        // durationMs white noise at 48000Hz
        int samples = 48000 * durationMs / 1000;
        if (samples <= 0) samples = 1;
        float[] buffer = new float[samples];
        var rand = new Random();
        
        // Simple biquad-like bandpass filter for squelch tail (800Hz - 2500Hz)
        var lp = new BiquadFilter();
        var hp = new BiquadFilter();
        lp.SetLpCoefficients(2500, 48000);
        hp.SetHpCoefficients(800, 48000);

        int fadeSamples = Math.Min(96, samples / 10);
        for (int i = 0; i < samples; i++)
        {
            float noise = (float)(rand.NextDouble() * 2.0 - 1.0);
            noise = lp.Process(noise);
            noise = hp.Process(noise);

            // Envelope: fast fade-in then linear decay
            float env;
            if (fadeSamples > 0 && i < fadeSamples) env = (float)i / fadeSamples;
            else env = 1.0f - ((i - fadeSamples) / (float)(samples - fadeSamples));

            buffer[i] = noise * env * 0.25f; // Static hiss (25%)
        }
        return buffer;
    }

    private static float[] GeneratePaKlaxonChime()
    {
        int samples = 48000 * 500 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = 0f;
            
            if (i < 9600) // First 200ms: 660Hz
            {
                sample = (float)Math.Sin(2 * Math.PI * 660.0 * t);
                float env = 1.0f;
                if (i < 480) env = i / 480.0f;
                else if (i > 9120) env = (9600 - i) / 480.0f;
                sample *= env;
            }
            else if (i >= 12000 && i < 21600) // Second note: 250ms to 450ms (880Hz)
            {
                double t2 = (double)(i - 12000) / 48000.0;
                sample = (float)Math.Sin(2 * Math.PI * 880.0 * t2);
                float env = 1.0f;
                if (i - 12000 < 480) env = (i - 12000) / 480.0f;
                else if (i > 21120) env = (21600 - i) / 480.0f;
                sample *= env;
            }

            buffer[i] = sample * 0.15f;
        }
        return buffer;
    }

    private static void WriteFloatBuffer(BufferedWaveProvider provider, float[] samples)
    {
        byte[] bytes = new byte[samples.Length * 4];
        for (int i = 0; i < samples.Length; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), samples[i]);
        }
        provider.AddSamples(bytes, 0, bytes.Length);
    }

    private System.Threading.CancellationTokenSource? _loopCts;
    private System.Threading.Tasks.Task? _loopTask;
    private System.Threading.Timer? _stallWatchdog;

    /// <summary>Total output latency requested from the device (all WaveOut buffers together).</summary>
    internal const int OutputLatencyMs = 100;

    /// <summary>Time without a device read after which the watchdog advances playback state itself.</summary>
    internal const int DeviceStallThresholdMs = 500;
    private const int StallWatchdogPeriodMs = 250;
    private const int MaxStallCatchUpMs = 1000;

    /// <summary>
    /// True (default): the output device demand drives decoding through <see cref="PlaybackPullSampleProvider"/>.
    /// False: legacy mode, a 20 ms software timer pushes decoded frames into the track buffers.
    /// Read by <see cref="Start"/>.
    /// </summary>
    internal bool UseDevicePullClock { get; set; } = true;

    public void Start(int deviceIndex, double outputGainPercent)
    {
        Stop();
        _outputGainLinear = outputGainPercent / 100.0;

        if (UseDevicePullClock)
        {
            var pull = CreatePullPipeline();

            // One WaveOut buffer per 20 ms frame: the device asks for one frame at a time, at the
            // packet cadence, while the total output latency stays at OutputLatencyMs.
            _waveOut = new WaveOutEvent
            {
                DeviceNumber = deviceIndex,
                DesiredLatency = OutputLatencyMs,
                NumberOfBuffers = OutputLatencyMs / FrameSizeMs
            };
            // The sum of several speakers can exceed full scale: limit it instead of hard clipping
            _waveOut.Init(new SoftLimiterSampleProvider(pull));
            _waveOut.Play();

            // Housekeeping only: audio production never depends on this timer
            _stallWatchdog = new System.Threading.Timer(
                _ => RunStallWatchdog(pull), null, StallWatchdogPeriodMs, StallWatchdogPeriodMs);
            return;
        }

        // Mixer is stereo
        var mixer = new MixingSampleProvider(_stereoFormat) { ReadFully = true };
        lock (_lock)
        {
            _mixer = mixer;
        }

        _waveOut = new WaveOutEvent { DeviceNumber = deviceIndex, DesiredLatency = OutputLatencyMs };
        // The sum of several speakers can exceed full scale: limit it instead of hard clipping
        _waveOut.Init(new SoftLimiterSampleProvider(mixer));
        _waveOut.Play();

        // Legacy playback tick loop (20ms interval)
        _loopCts = new System.Threading.CancellationTokenSource();
        _loopTask = System.Threading.Tasks.Task.Run(() => PlaybackLoopAsync(_loopCts.Token));
    }

    /// <summary>
    /// Creates the stereo track mixer and the provider that produces one 20 ms frame per track
    /// (<see cref="TickPlayback"/>) each time the reader needs more audio. Does not open a device.
    /// </summary>
    internal PlaybackPullSampleProvider CreatePullPipeline(Func<long>? clockMs = null)
    {
        var mixer = new MixingSampleProvider(_stereoFormat) { ReadFully = true };
        lock (_lock)
        {
            _mixer = mixer;
        }
        return new PlaybackPullSampleProvider(mixer, FrameSamples, ProducePlaybackFrame, clockMs);
    }

    private void ProducePlaybackFrame()
    {
        try
        {
            TickPlayback();
        }
        catch (Exception ex)
        {
            // Never let a single faulty frame stop the output device
            LogPlaybackErrorThrottled("Exception in TickPlayback", ex);
        }
    }

    private void RunStallWatchdog(PlaybackPullSampleProvider pull)
    {
        try
        {
            pull.CatchUpIfStalled(DeviceStallThresholdMs, MaxStallCatchUpMs);
        }
        catch (Exception ex)
        {
            LogPlaybackErrorThrottled("Exception in playback stall watchdog", ex);
        }
    }

    public static double GetAtmosphereDistanceMultiplier(string zone)
    {
        if (string.IsNullOrEmpty(zone)) return 1.0;
        string zoneLower = zone.ToLowerInvariant();

        // If player is inside a ship or facility, they are in standard pressurized air
        bool isIndoors = zoneLower.Contains("carrack") || zoneLower.Contains("hercules") || zoneLower.Contains("cutlass") ||
                          zoneLower.Contains("bunker") || zoneLower.Contains("facility") || zoneLower.Contains("ugf") ||
                          zoneLower.Contains("station") || zoneLower.Contains("outpost") || zoneLower.Contains("hangar");
        if (isIndoors) return 1.0;

        // Check moons and planets
        if (zoneLower.Contains("cellin") || zoneLower.Contains("ita")) return 3.5;
        if (zoneLower.Contains("yela") || zoneLower.Contains("lyria")) return 2.6;
        if (zoneLower.Contains("daymar") || zoneLower.Contains("wala") || zoneLower.Contains("magda")) return 2.1;
        if (zoneLower.Contains("crusader") || zoneLower.Contains("arial") || zoneLower.Contains("aberdeen")) return 0.75; // Thick gas: sound travels further

        return 1.0; // Default planet/space standard
    }

    /// <summary>Calculates the pan and volume factor for 3D spatial audio.</summary>
    public static (float pan, float volumeFactor) CalculateSpatialParams(
        double listenerX, double listenerY, double listenerZ,
        double listenerHeadingX, double listenerHeadingY,
        double speakerX, double speakerY, double speakerZ,
        float distance, float maxRange, bool spatialEnabled, bool clientSpatialActive)
    {
        if (maxRange <= 0) maxRange = 50.0f;

        // Distance-based volume fade (linear roll-off)
        float distanceVolumeFactor = 1.0f - (distance / maxRange);
        if (distanceVolumeFactor < 0.0f) distanceVolumeFactor = 0.0f;
        else if (distanceVolumeFactor > 1.0f) distanceVolumeFactor = 1.0f;

        float currentPan = 0.0f;

        // 3D panning (only if enabled on client and supported by server)
        if (clientSpatialActive && spatialEnabled)
        {
            double dx = speakerX - listenerX;
            double dy = speakerY - listenerY;
            double dist2D = Math.Sqrt(dx * dx + dy * dy);

            if (dist2D > 0.1)
            {
                double normDx = dx / dist2D;
                double normDy = dy / dist2D;

                // Projection onto listener's Right vector: R = (HeadingY, -HeadingX)
                double rightComponent = normDx * listenerHeadingY - normDy * listenerHeadingX;
                // Projection onto listener's Forward vector: F = (HeadingX, HeadingY)
                double forwardComponent = normDx * listenerHeadingX + normDy * listenerHeadingY;

                currentPan = (float)rightComponent;
                if (currentPan < -1.0f) currentPan = -1.0f;
                else if (currentPan > 1.0f) currentPan = 1.0f;

                // Resolve front-back ambiguity with volume reduction for speaker behind listener
                if (forwardComponent < 0)
                {
                    float behindFactor = 1.0f - 0.25f * (float)Math.Abs(forwardComponent);
                    distanceVolumeFactor *= behindFactor;
                }
            }
        }

        return (currentPan, distanceVolumeFactor);
    }

    /// <summary>Called from AudioUdpService when a binary packet arrives.</summary>
    public void ReceiveOpusFrame(
        string playerName,
        byte[] opusData,
        byte audioType,
        bool applyRadioEffect,
        ProximityMetadata? metadata,
        double distance = -1.0,
        string speakerZone = "",
        string listenerZone = "",
        ushort seq = 0,
        bool isIntercom = false)
    {
        if (audioType == 0x00 && ProximityMuted) return;
        if (audioType == 0x01 && RadioMuted) return;
        if (audioType == 0x02 && ProfileMuted) return;
        if (audioType == 0x03 && !EnableShipPa) return;

        lock (_lock)
        {
            var track = GetOrCreateTrackLocked(playerName);
            if (track == null) return;

            // Track last active time
            track.LastReceivedTime = DateTime.UtcNow;

            var packet = new AudioPacket
            {
                SequenceNumber = seq,
                AudioType = audioType,
                OpusData = opusData,
                ApplyRadioEffect = applyRadioEffect,
                Metadata = metadata,
                Distance = distance,
                SpeakerZone = speakerZone,
                ListenerZone = listenerZone,
                IsIntercom = isIntercom
            };

            if (EnableRadioDelay && distance > 0)
            {
                double delayMs = Math.Min(3000.0, distance * 0.0033);
                track.DelayedPackets.Add((packet, DateTime.UtcNow.AddMilliseconds(delayMs)));
            }
            else
            {
                track.Jitter.Enqueue(packet);
            }
        }
    }

    private async System.Threading.Tasks.Task PlaybackLoopAsync(System.Threading.CancellationToken ct)
    {
        using var timer = new System.Threading.PeriodicTimer(TimeSpan.FromMilliseconds(20));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    TickPlayback();
                }
                catch (Exception ex)
                {
                    // Never let a single faulty tick stop playback for the whole session
                    LogPlaybackErrorThrottled("Exception in TickPlayback", ex);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Exception in PlaybackLoopAsync", ex);
        }
    }

    /// <summary>
    /// Produces one 20 ms frame for every track: releases delayed packets, dequeues from the
    /// jitter buffers, updates transmission state (chimes, transcription flush, intercom
    /// ducking) and decodes into the track buffers. Called from the output device thread by
    /// <see cref="PlaybackPullSampleProvider"/> (or by the legacy timer loop). Transcription
    /// chunks produced by the frame are raised afterwards, in order, outside _lock.
    /// </summary>
    private void TickPlayback()
    {
        lock (_sttRaiseLock)
        {
            TickPlaybackCore();
            RaisePendingSttChunks();
        }
    }

    private void TickPlaybackCore()
    {
        lock (_lock)
        {
            // Process delayed packets that are now ready to be enqueued
            // The chime track is fed directly through its buffer; every other track, including
            // the mic loopback track, goes through the delay list and the jitter buffer.
            var now = DateTime.UtcNow;
            foreach (var kvp in _tracks)
            {
                var track = kvp.Value;
                if (kvp.Key == LocalChimeTrack) continue;

                for (int i = track.DelayedPackets.Count - 1; i >= 0; i--)
                {
                    var (packet, playableTime) = track.DelayedPackets[i];
                    if (now >= playableTime)
                    {
                        track.Jitter.Enqueue(packet);
                        track.DelayedPackets.RemoveAt(i);
                    }
                }
            }

            // Pass 1: Dequeue packets and update transmitter/intercom states for each track
            foreach (var kvp in _tracks)
            {
                var playerName = kvp.Key;
                var track = kvp.Value;
                if (playerName == LocalChimeTrack) continue;

                track.CurrentTickPacket = track.Jitter.Dequeue(out bool isPlcNeeded);
                track.CurrentTickPlcNeeded = isPlcNeeded;

                if (track.CurrentTickPacket == null)
                {
                    for (int b = 0; b < 8; b++)
                    {
                        track.SpectralBands[b] *= 0.7f;
                        if (track.SpectralBands[b] < 0.01f) track.SpectralBands[b] = 0f;
                    }
                }

                if (track.CurrentTickPacket != null)
                {
                    var packet = track.CurrentTickPacket;
                    if (packet.OpusData.Length == 0)
                    {
                        if (track.IsTransmitting)
                        {
                            track.IsTransmitting = false;
                            track.IsIntercom = false;
                            if (EnableStt)
                            {
                                FlushSttBuffer(track, packet.AudioType);
                            }
                            if (EnablePttChimes && packet.ApplyRadioEffect)
                            {
                                WriteFloatBuffer(track.Buffer, KeyUpChime);
                            }
                        }
                        continue;
                    }

                    if (!track.IsTransmitting)
                    {
                        track.IsTransmitting = true;
                        track.LastAudioType = packet.AudioType;
                        track.IsIntercom = packet.IsIntercom;
                        if (packet.AudioType == 0x03)
                        {
                            WriteFloatBuffer(track.Buffer, PaKlaxonChime);
                        }
                        else if (EnablePttChimes && packet.ApplyRadioEffect)
                        {
                            WriteFloatBuffer(track.Buffer, KeyDownChime);
                        }
                    }
                    else
                    {
                        track.LastAudioType = packet.AudioType;
                        track.IsIntercom = packet.IsIntercom;
                    }
                }
                else if (!isPlcNeeded)
                {
                    if (track.IsTransmitting)
                    {
                        track.IsTransmitting = false;
                        track.IsIntercom = false;
                        if (EnableStt)
                        {
                            FlushSttBuffer(track, track.LastAudioType);
                        }
                        if (EnablePttChimes && !track.IsLocalLoopback)
                        {
                            WriteFloatBuffer(track.Buffer, KeyUpChime);
                        }
                    }
                }
            }

            // Check if any pilot is transmitting on intercom (type 0x01 + isIntercom)
            bool pilotIntercomActive = false;
            foreach (var kvp in _tracks)
            {
                var track = kvp.Value;
                if (IsLocalTrack(kvp.Key)) continue;
                if (track.IsTransmitting && track.LastAudioType == 0x01 && track.IsIntercom)
                {
                    string zone = track.CurrentTickPacket != null ? track.CurrentTickPacket.SpeakerZone : track.LastSpeakerZone;
                    if (zone.Contains("pilot", StringComparison.OrdinalIgnoreCase) ||
                        zone.Contains("cockpit", StringComparison.OrdinalIgnoreCase) ||
                        zone.Contains("driver", StringComparison.OrdinalIgnoreCase))
                    {
                        pilotIntercomActive = true;
                        break;
                    }
                }
            }

            // Pass 2: Calculate spatial parameters, apply ducking, and decode audio
            foreach (var kvp in _tracks)
            {
                var playerName = kvp.Key;
                var track = kvp.Value;
                if (playerName == LocalChimeTrack) continue;

                var packet = track.CurrentTickPacket;
                var isPlcNeeded = track.CurrentTickPlcNeeded;

                if (packet != null)
                {
                    if (packet.OpusData.Length == 0)
                    {
                        track.CurrentTickPacket = null;
                        continue;
                    }

                    float currentPan = 0.0f;
                    float distanceVolumeFactor = 1.0f;

                    if (packet.AudioType == 0x00 && packet.Metadata != null)
                    {
                        float rawDistance = packet.Metadata.Distance;
                        if (EnableAtmosphereSimulation)
                        {
                            rawDistance = (float)(rawDistance * GetAtmosphereDistanceMultiplier(packet.ListenerZone));
                        }
                        var (pan, volume) = CalculateSpatialParams(
                            ListenerX, ListenerY, ListenerZ,
                            ListenerHeadingX, ListenerHeadingY,
                            packet.Metadata.SpeakerX, packet.Metadata.SpeakerY, packet.Metadata.SpeakerZ,
                            rawDistance, packet.Metadata.MaxRange,
                            packet.Metadata.SpatialEnabled, EnableSpatialAudio);
                        currentPan = pan;
                        distanceVolumeFactor = volume;
                    }

                    // Duck proximity audio if a pilot is talking on intercom (not the local mic loopback)
                    if (packet.AudioType == 0x00 && pilotIntercomActive && !track.IsLocalLoopback)
                    {
                        distanceVolumeFactor *= 0.15f;
                    }

                    track.Panning.Pan = currentPan;
                    track.Volume.Volume = distanceVolumeFactor;

                    double deg = 0.0;
                    if (packet.ApplyRadioEffect && EnableRadioDegradation && packet.Distance >= 0)
                    {
                        if (packet.Distance > 1500)
                        {
                            deg = (packet.Distance - 1500) / (8000 - 1500);
                            if (deg > 1.0) deg = 1.0;
                        }
                    }
                    track.DspFilter.DegradationFactor = deg;

                    track.LastSpeakerZone = packet.SpeakerZone;
                    track.LastListenerZone = packet.ListenerZone;
                    track.LastApplyRadioEffect = packet.ApplyRadioEffect;
                    track.LastMetadata = packet.Metadata;

                    DecodeAndWriteToBuffer(track, packet.OpusData, packet.ApplyRadioEffect, packet.SpeakerZone, packet.ListenerZone, packet.Metadata);
                    track.CurrentTickPacket = null;
                }
                else if (isPlcNeeded)
                {
                    // Concealed frames go through the same effect chain as the packets around them
                    DecodeAndWriteToBuffer(track, null, track.LastApplyRadioEffect, track.LastSpeakerZone, track.LastListenerZone, track.LastMetadata);
                }
            }

            // Hand the transcription chunks of this frame to RaisePendingSttChunks (empty list swapped in)
            (_raisingSttChunks, _pendingSttChunks) = (_pendingSttChunks, _raisingSttChunks);
        }
    }

    private void FlushSttBuffer(PlayerAudioTrack track, byte audioType)
    {
        float[]? samples = null;
        lock (track.SttLock)
        {
            if (track.SttSampleBuffer.Count > 0)
            {
                samples = track.SttSampleBuffer.ToArray();
                track.SttSampleBuffer.Clear();
            }
        }
        if (samples != null && samples.Length > 8000) // Minimum 0.5s of audio to trigger transcription
        {
            QueueSttChunkLocked(track.PlayerName, samples, audioType);
        }
    }

    private readonly record struct PendingSttChunk(string PlayerName, float[] Samples, byte AudioType);

    // Chunks produced during a tick (under _lock), raised in production order once _lock is
    // released. The two lists are swapped and reused so a tick does not allocate.
    private List<PendingSttChunk> _pendingSttChunks = new();
    private List<PendingSttChunk> _raisingSttChunks = new();
    private readonly object _sttRaiseLock = new();

    /// <summary>Queues a transcription chunk for <see cref="RaisePendingSttChunks"/>. Caller holds _lock.</summary>
    private void QueueSttChunkLocked(string playerName, float[] samples, byte audioType)
    {
        _pendingSttChunks.Add(new PendingSttChunk(playerName, samples, audioType));
    }

    /// <summary>
    /// Raises <see cref="SttAudioChunkReady"/> for the chunks queued by the last tick, in order,
    /// on the calling thread (the output device thread) and outside _lock. Subscribers must not
    /// block: the application handler only posts the chunk to the bounded transcription queue.
    /// Caller holds _sttRaiseLock and not _lock.
    /// </summary>
    private void RaisePendingSttChunks()
    {
        var chunks = _raisingSttChunks;
        if (chunks.Count == 0) return;
        var handler = SttAudioChunkReady;
        foreach (var chunk in chunks)
        {
            if (handler == null) break;
            try
            {
                handler(chunk.PlayerName, chunk.Samples, chunk.AudioType);
            }
            catch (Exception ex)
            {
                LogPlaybackErrorThrottled("Exception in SttAudioChunkReady handler", ex);
            }
        }
        chunks.Clear();
    }

    private DateTime _lastPlaybackErrorLog = DateTime.MinValue;

    private void LogPlaybackErrorThrottled(string message, Exception ex)
    {
        var now = DateTime.UtcNow;
        if (now - _lastPlaybackErrorLog < TimeSpan.FromSeconds(5)) return;
        _lastPlaybackErrorLog = now;
        LogService.Error(message, ex);
    }

    private void DecodeAndWriteToBuffer(PlayerAudioTrack track, byte[]? opusData, bool applyRadioEffect, string speakerZone, string listenerZone, ProximityMetadata? metadata)
    {
        try
        {
            DecodeAndWriteToBufferCore(track, opusData, applyRadioEffect, speakerZone, listenerZone, metadata);
        }
        catch (Exception ex)
        {
            // A malformed packet from one speaker must only affect that speaker, and only for one frame
            LogPlaybackErrorThrottled($"Failed to decode audio frame from '{track.PlayerName}'", ex);
            try { track.Decoder.ResetState(); } catch { /* decoder already unusable, next packet will retry */ }
        }
    }

    private void DecodeAndWriteToBufferCore(PlayerAudioTrack track, byte[]? opusData, bool applyRadioEffect, string speakerZone, string listenerZone, ProximityMetadata? metadata)
    {
        Span<short> pcm = stackalloc short[MaxOpusFrameSamples];
        int decoded;
        
        if (opusData == null || opusData.Length == 0)
        {
            decoded = track.Decoder.Decode(null, pcm, FrameSamples, false);
        }
        else
        {
            decoded = track.Decoder.Decode(opusData, pcm, MaxOpusFrameSamples, false);
        }

        if (decoded <= 0) return;

        // Decoding runs only in TickPlayback (under _lock): the per-track scratch buffer is reused.
        // Its length always equals the decoded count so the filters see the same array shape as before.
        var floatBuf = track.GetFloatScratch(decoded);
        for (int i = 0; i < decoded; i++)
        {
            floatBuf[i] = pcm[i] / 32768f;
        }

        if (decoded >= 64)
        {
            Array.Copy(floatBuf, decoded - 64, track.Last64Samples, 0, 64);
            track.UpdateSpectralBands();
        }

        if (EnableEnvironmentalAcoustics || EnableAtmosphereSimulation)
        {
            if (metadata != null && metadata.SpatialEnabled)
            {
                track.AcousticFilter.UpdateZoneInfo(
                    speakerZone, 
                    listenerZone, 
                    ListenerX, 
                    ListenerY, 
                    ListenerZ, 
                    metadata.SpeakerX, 
                    metadata.SpeakerY, 
                    metadata.SpeakerZ,
                    EnableAtmosphereSimulation,
                    EnableEnvironmentalAcoustics);
            }
            else
            {
                track.AcousticFilter.UpdateZoneInfo(speakerZone, listenerZone, 0, 0, 0, 0, 0, 0, EnableAtmosphereSimulation, EnableEnvironmentalAcoustics);
            }
            track.AcousticFilter.Process(floatBuf, decoded);
        }

        if (track.LastAudioType == 0x03)
        {
            track.MegaphoneFilter.Process(floatBuf, decoded);
        }
        else if (applyRadioEffect)
        {
            track.DspFilter.EnableHelmetModulator = EnableHelmetModulator;
            track.DspFilter.Process(floatBuf, decoded);
        }

        if (EnableIntercomDegradation && track.IsIntercom && CurrentIntercomState != IntercomDegradationState.Normal)
        {
            track.IntercomFilter.ShieldHitsEnabled = IntercomShieldHitsEnabled;
            track.IntercomFilter.CriticalPowerEnabled = IntercomCriticalPowerEnabled;
            track.IntercomFilter.QuantumTravelEnabled = IntercomQuantumTravelEnabled;
            track.IntercomFilter.Process(floatBuf, decoded, CurrentIntercomState);
        }

        // Downsample to 16kHz for STT if enabled (the local mic loopback is never transcribed)
        if (EnableStt && !track.IsLocalLoopback)
        {
            lock (track.SttLock)
            {
                for (int i = 0; i < decoded; i += 3)
                {
                    if (i + 2 < decoded)
                    {
                        float avg = (floatBuf[i] + floatBuf[i + 1] + floatBuf[i + 2]) / 3.0f;
                        track.SttSampleBuffer.Add(avg);
                    }
                }

                if (track.SttSampleBuffer.Count >= 80000)
                {
                    var chunk = track.SttSampleBuffer.ToArray();
                    track.SttSampleBuffer.Clear();
                    QueueSttChunkLocked(track.PlayerName, chunk, track.LastAudioType);
                }
            }
        }

        double channelVolumeFactor = 1.0;
        if (track.LastAudioType == 0x00)
        {
            channelVolumeFactor = ProximityVolume / 100.0;
        }
        else if (track.LastAudioType == 0x01 || track.LastAudioType == 0x03)
        {
            channelVolumeFactor = RadioVolume / 100.0;
        }
        else if (track.LastAudioType == 0x02)
        {
            channelVolumeFactor = ProfileVolume / 100.0;
        }

        // AddSamples copies into the circular buffer, so the byte scratch can be reused
        var byteBuf = track.GetByteScratch(decoded * 4);
        var outSamples = MemoryMarshal.Cast<byte, float>(byteBuf.AsSpan(0, decoded * 4));
        float outputGain = (float)_outputGainLinear;
        float trackVolume = track.VolumeLinear;
        float channelVolume = (float)channelVolumeFactor;
        for (int i = 0; i < decoded; i++)
        {
            outSamples[i] = floatBuf[i] * outputGain * trackVolume * channelVolume;
        }
        track.Buffer.AddSamples(byteBuf, 0, decoded * 4);
    }

    public void PlayLocalPttChime(bool isKeyDown)
    {
        if (!EnablePttChimes) return;

        var track = GetOrCreateTrack(LocalChimeTrack);
        if (track == null) return;

        track.Panning.Pan = 0f;
        track.Volume.Volume = 0.5f; // 50% volume for local chime feedback

        if (isKeyDown)
        {
            WriteFloatBuffer(track.Buffer, KeyDownChime);
        }
        else
        {
            WriteFloatBuffer(track.Buffer, KeyUpChime);
        }
    }

    public static float[] GenerateCustomChime(string waveform, int startFreq, int endFreq, int attackMs, int decayMs)
    {
        double tAttack = attackMs / 1000.0;
        double tDecay = decayMs / 1000.0;
        double tTotal = tAttack + tDecay;
        int samples = (int)(48000 * tTotal);
        if (samples <= 0) samples = 1;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            double angle = 2 * Math.PI * (startFreq * t + (endFreq - startFreq) * t * t / (2 * tTotal));
            
            float wave = 0f;
            double sinVal = Math.Sin(angle);
            switch (waveform.ToLowerInvariant())
            {
                case "triangle":
                    wave = (float)(2.0 / Math.PI * Math.Asin(sinVal));
                    break;
                case "square":
                    wave = sinVal >= 0 ? 1.0f : -1.0f;
                    break;
                case "sawtooth":
                    double val = (angle / (2 * Math.PI)) % 1.0;
                    if (val < 0) val += 1.0;
                    wave = (float)(2.0 * val - 1.0);
                    break;
                case "sine":
                default:
                    wave = (float)sinVal;
                    break;
            }

            double env = 0.0;
            if (t <= tAttack)
            {
                env = tAttack > 0 ? t / tAttack : 1.0;
            }
            else
            {
                double decayTimeRemaining = tTotal - tAttack;
                env = decayTimeRemaining > 0 ? 1.0 - (t - tAttack) / decayTimeRemaining : 0.0;
            }
            if (env < 0) env = 0;
            if (env > 1) env = 1;

            buffer[i] = (float)(wave * env * 0.15); // Scale down to 15% volume
        }
        return buffer;
    }

    public void PlayPreviewChime(string waveform, int startFreq, int endFreq, int attackMs, int decayMs)
    {
        float[] chime = GenerateCustomChime(waveform, startFreq, endFreq, attackMs, decayMs);
        var track = GetOrCreateTrack(LocalChimeTrack);
        if (track == null) return;

        track.Panning.Pan = 0f;
        track.Volume.Volume = 0.5f; // Preview is slightly louder for clarity

        WriteFloatBuffer(track.Buffer, chime);
    }

    public void SetPlayerVolume(string playerName, double percent)
    {
        lock (_lock)
        {
            if (_tracks.TryGetValue(playerName, out var t))
                t.VolumeLinear = (float)(percent / 100.0);
        }
    }

    public void RemovePlayer(string playerName)
    {
        lock (_lock)
        {
            if (_tracks.TryGetValue(playerName, out var t))
            {
                _mixer?.RemoveMixerInput(t.Volume);
                _tracks.Remove(playerName);
            }
        }
    }

    public void SubmitLoopbackFrame(byte[] opusData)
    {
        lock (_lock)
        {
            var track = GetOrCreateTrackLocked(LocalLoopbackTrack);
            if (track == null) return;

            // Track last active time
            track.LastReceivedTime = DateTime.UtcNow;

            // Each frame needs its own sequence number: the jitter buffer drops duplicates
            var packet = new AudioPacket
            {
                SequenceNumber = _loopbackSequence++,
                AudioType = 0x00, // Proximity sidetone
                OpusData = opusData,
                ApplyRadioEffect = false,
                Metadata = null,
                Distance = -1.0,
                SpeakerZone = "",
                ListenerZone = "",
                IsIntercom = false
            };

            // Schedule with a 200ms delay
            track.DelayedPackets.Add((packet, DateTime.UtcNow.AddMilliseconds(200)));
        }
    }

    public void PlayCalibrationAudio(short[] pcmData, AppConfig config,
        XuruVoipClient.ViewModels.MicTestPreview preview = XuruVoipClient.ViewModels.MicTestPreview.Proximity)
    {
        if (pcmData == null || pcmData.Length == 0) return;

        var track = GetOrCreateTrack(LocalLoopbackTrack);
        if (track == null) return;

        track.Panning.Pan = 0f;
        track.Volume.Volume = 1.0f;

        int sampleCount = pcmData.Length;
        float[] floatBuf = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            floatBuf[i] = pcmData[i] / 32768f;
        }

        var localModulator = new VoiceModulator();
        if (config.EnableCustomModulator)
        {
            localModulator.ProcessCustom(
                floatBuf,
                sampleCount,
                config.CustomPitchShift,
                config.CustomRingModFreq,
                config.CustomRingModMix,
                config.CustomFlangerDepth,
                config.CustomFlangerRate,
                config.CustomFlangerFeedback,
                config.CustomBitcrushEnabled,
                config.CustomBitcrushBits);
        }
        else if (config.EnableVoiceChanger)
        {
            localModulator.Process(floatBuf, sampleCount, config.VoiceChangerType, config.VoicePitchFactor);
        }

        if (preview == XuruVoipClient.ViewModels.MicTestPreview.PublicAddress)
        {
            track.MegaphoneFilter.Process(floatBuf, sampleCount);
        }
        else if (preview == XuruVoipClient.ViewModels.MicTestPreview.Radio)
        {
            var localRadioFilter = new RadioDspFilter
            {
                EnableHelmetModulator = config.EnableHelmetModulator,
                DegradationFactor = 0.0
            };
            localRadioFilter.Process(floatBuf, sampleCount);
        }

        WriteFloatBuffer(track.Buffer, floatBuf);
    }

    /// <summary>Name of the local track fed directly with chime samples (bypasses the jitter buffer).</summary>
    internal const string LocalChimeTrack = "__local_chime";

    /// <summary>Name of the local mic loopback (sidetone) track, fed through the jitter buffer.</summary>
    internal const string LocalLoopbackTrack = "__local_loopback";

    private static bool IsLocalTrack(string name) => name == LocalChimeTrack || name == LocalLoopbackTrack;

    // Sequence numbers for loopback frames; only accessed under _lock
    private ushort _loopbackSequence;

    /// <summary>Returns the track for <paramref name="playerName"/>, creating it when needed. Null when playback is stopped.</summary>
    private PlayerAudioTrack? GetOrCreateTrack(string playerName)
    {
        lock (_lock)
        {
            return GetOrCreateTrackLocked(playerName);
        }
    }

    /// <summary>Same as <see cref="GetOrCreateTrack"/>; the caller holds _lock so the mixer cannot be released concurrently.</summary>
    private PlayerAudioTrack? GetOrCreateTrackLocked(string playerName)
    {
        if (_tracks.TryGetValue(playerName, out var track)) return track;

        var mixer = _mixer;
        if (mixer == null) return null;

        track = CreateTrack(mixer, playerName);
        _tracks[playerName] = track;
        return track;
    }

    private PlayerAudioTrack CreateTrack(MixingSampleProvider mixer, string playerName)
    {
        var decoder = OpusCodecFactory.CreateDecoder(SampleRate, Channels);
        var buffer = new BufferedWaveProvider(_monoFormat) { DiscardOnBufferOverflow = true };
        var panning = new HrtfBinauralSampleProvider(buffer.ToSampleProvider()) { Pan = 0f, EnableHrtf = _enableHrtfBinaural };
        var volume = new VolumeSampleProvider(panning) { Volume = 1.0f };
        mixer.AddMixerInput(volume);
        return new PlayerAudioTrack(playerName, decoder, buffer, panning, volume)
        {
            IsLocalLoopback = playerName == LocalLoopbackTrack
        };
    }

    public void Stop()
    {
        _stallWatchdog?.Dispose();
        _stallWatchdog = null;

        _loopCts?.Cancel();
        try
        {
            _loopTask?.GetAwaiter().GetResult();
        }
        catch { }
        _loopCts?.Dispose();
        _loopCts = null;
        _loopTask = null;

        _waveOut?.Stop();
        _waveOut?.Dispose();
        _waveOut = null;
        lock (_lock)
        {
            foreach (var track in _tracks.Values)
            {
                track.Jitter.Clear();
            }
            _tracks.Clear();
            // Released under the lock so no track can be created on a mixer that is going away
            _mixer = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    public List<string> GetActiveSpeakers(double activeTimeoutMs = 400)
    {
        var active = new List<string>();
        lock (_lock)
        {
            foreach (var kvp in _tracks)
            {
                if (IsLocalTrack(kvp.Key)) continue;
                if (kvp.Value.IsTransmitting && (DateTime.UtcNow - kvp.Value.LastReceivedTime).TotalMilliseconds < activeTimeoutMs)
                {
                    active.Add(kvp.Key);
                }
            }
        }
        return active;
    }

    public List<SpeakerTelemetry> GetActiveSpeakersTelemetry(double activeTimeoutMs = 400)
    {
        var active = new List<SpeakerTelemetry>();
        lock (_lock)
        {
            foreach (var kvp in _tracks)
            {
                if (IsLocalTrack(kvp.Key)) continue;
                var track = kvp.Value;
                if (track.IsTransmitting && (DateTime.UtcNow - track.LastReceivedTime).TotalMilliseconds < activeTimeoutMs)
                {
                    var bandsCopy = new float[8];
                    Array.Copy(track.SpectralBands, bandsCopy, 8);
                    active.Add(new SpeakerTelemetry
                    {
                        PlayerName = track.PlayerName,
                        AudioType = track.LastAudioType,
                        IsIntercom = track.IsIntercom,
                        SpectralBands = bandsCopy
                    });
                }
            }
        }
        return active;
    }

    public bool IsReceivingProximity(double activeTimeoutMs = 400)
    {
        lock (_lock)
        {
            foreach (var kvp in _tracks)
            {
                // The loopback is the local user, not a remote speaker
                if (IsLocalTrack(kvp.Key)) continue;
                if (kvp.Value.IsTransmitting && kvp.Value.LastAudioType == 0x00 && (DateTime.UtcNow - kvp.Value.LastReceivedTime).TotalMilliseconds < activeTimeoutMs)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public bool IsReceivingRadio(double activeTimeoutMs = 400)
    {
        lock (_lock)
        {
            foreach (var kvp in _tracks)
            {
                // The loopback is the local user, not a remote speaker
                if (IsLocalTrack(kvp.Key)) continue;
                if (kvp.Value.IsTransmitting && (kvp.Value.LastAudioType == 0x01 || kvp.Value.LastAudioType == 0x02 || kvp.Value.LastAudioType == 0x03 || kvp.Value.LastAudioType == 0x04) && (DateTime.UtcNow - kvp.Value.LastReceivedTime).TotalMilliseconds < activeTimeoutMs)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public void PlayOutgoingHailFeedback()
    {
        var track = GetOrCreateTrack(LocalChimeTrack);
        if (track == null) return;
        track.Panning.Pan = 0f;
        track.Volume.Volume = 0.5f;
        WriteFloatBuffer(track.Buffer, _outgoingHailChime);
    }

    public void PlayIncomingHailFeedback()
    {
        var track = GetOrCreateTrack(LocalChimeTrack);
        if (track == null) return;
        track.Panning.Pan = 0f;
        track.Volume.Volume = 0.5f;
        WriteFloatBuffer(track.Buffer, _incomingHailChime);
    }

    public void PlayHailConnectedFeedback()
    {
        var track = GetOrCreateTrack(LocalChimeTrack);
        if (track == null) return;
        track.Panning.Pan = 0f;
        track.Volume.Volume = 0.5f;
        WriteFloatBuffer(track.Buffer, _hailConnectedChime);
    }

    public void PlayHailDisconnectedFeedback()
    {
        var track = GetOrCreateTrack(LocalChimeTrack);
        if (track == null) return;
        track.Panning.Pan = 0f;
        track.Volume.Volume = 0.5f;
        WriteFloatBuffer(track.Buffer, _hailDisconnectedChime);
    }

    private static float[] GenerateOutgoingHailChime()
    {
        int samples = 48000 * 600 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = (float)(Math.Sin(2 * Math.PI * 440.0 * t) + Math.Sin(2 * Math.PI * 480.0 * t)) * 0.5f;
            float env = 1.0f;
            if (i < 960) env = i / 960.0f;
            else if (i > samples - 2400) env = (samples - i) / 2400.0f;
            buffer[i] = sample * env * 0.2f;
        }
        return buffer;
    }

    private static float[] GenerateIncomingHailChime()
    {
        int samples = 48000 * 400 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = 0f;
            if (i < 7200)
            {
                sample = (float)(Math.Sin(2 * Math.PI * 880.0 * t) + Math.Sin(2 * Math.PI * 980.0 * t)) * 0.5f;
                float env = 1.0f;
                if (i < 480) env = i / 480.0f;
                else if (i > 6720) env = (7200 - i) / 480.0f;
                sample *= env;
            }
            else if (i >= 12000)
            {
                double t2 = (double)(i - 12000) / 48000.0;
                sample = (float)(Math.Sin(2 * Math.PI * 880.0 * t2) + Math.Sin(2 * Math.PI * 980.0 * t2)) * 0.5f;
                float env = 1.0f;
                int elapsed = i - 12000;
                if (elapsed < 480) env = elapsed / 480.0f;
                else if (i > samples - 480) env = (samples - i) / 480.0f;
                sample *= env;
            }
            buffer[i] = sample * 0.2f;
        }
        return buffer;
    }

    private static float[] GenerateHailConnectedChime()
    {
        int samples = 48000 * 200 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample;
            if (i < 4800)
            {
                sample = (float)Math.Sin(2 * Math.PI * 523.25 * t);
                float env = 1.0f;
                if (i < 240) env = i / 240.0f;
                else if (i > 4560) env = (4800 - i) / 240.0f;
                sample *= env;
            }
            else
            {
                double t2 = (double)(i - 4800) / 48000.0;
                sample = (float)Math.Sin(2 * Math.PI * 659.25 * t2);
                float env = 1.0f;
                int elapsed = i - 4800;
                if (elapsed < 240) env = elapsed / 240.0f;
                else if (i > samples - 240) env = (samples - i) / 240.0f;
                sample *= env;
            }
            buffer[i] = sample * 0.2f;
        }
        return buffer;
    }

    private static float[] GenerateHailDisconnectedChime()
    {
        int samples = 48000 * 300 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample;
            if (i < 7200)
            {
                sample = (float)Math.Sin(2 * Math.PI * 392.00 * t);
                float env = 1.0f;
                if (i < 240) env = i / 240.0f;
                else if (i > 6960) env = (7200 - i) / 240.0f;
                sample *= env;
            }
            else
            {
                double t2 = (double)(i - 7200) / 48000.0;
                sample = (float)Math.Sin(2 * Math.PI * 311.13 * t2);
                float env = 1.0f;
                int elapsed = i - 7200;
                if (elapsed < 240) env = elapsed / 240.0f;
                else if (i > samples - 240) env = (samples - i) / 240.0f;
                sample *= env;
            }
            buffer[i] = sample * 0.2f;
        }
        return buffer;
    }
    private sealed class PlayerAudioTrack(
        string playerName,
        IOpusDecoder decoder,
        BufferedWaveProvider buffer,
        HrtfBinauralSampleProvider panning,
        VolumeSampleProvider volume)
    {
        public string PlayerName { get; } = playerName;
        public IOpusDecoder Decoder { get; } = decoder;
        public BufferedWaveProvider Buffer { get; } = buffer;
        public HrtfBinauralSampleProvider Panning { get; } = panning;
        public VolumeSampleProvider Volume { get; } = volume;
        public float VolumeLinear { get; set; } = 1.0f;
        public RadioDspFilter DspFilter { get; } = new();
        public MegaphoneDspFilter MegaphoneFilter { get; } = new();
        public EnvironmentalAcousticFilter AcousticFilter { get; } = new();
        public IntercomDspFilter IntercomFilter { get; } = new();
        public bool IsTransmitting { get; set; } = false;
        public DateTime LastReceivedTime { get; set; } = DateTime.MinValue;
        public JitterBuffer Jitter { get; } = new();
        public List<(AudioPacket Packet, DateTime PlayableTime)> DelayedPackets { get; } = new();
        public string LastSpeakerZone { get; set; } = string.Empty;
        public string LastListenerZone { get; set; } = string.Empty;

        public byte LastAudioType { get; set; } = 0x00;
        public List<float> SttSampleBuffer { get; } = new();
        public readonly object SttLock = new();

        public bool IsIntercom { get; set; } = false;
        public AudioPacket? CurrentTickPacket { get; set; }
        public bool CurrentTickPlcNeeded { get; set; }

        /// <summary>True for the local mic loopback track (no chimes, ducking or transcription).</summary>
        public bool IsLocalLoopback { get; init; }

        /// <summary>Effect state of the last decoded packet, reused for concealed (PLC) frames.</summary>
        public bool LastApplyRadioEffect { get; set; }
        public ProximityMetadata? LastMetadata { get; set; }

        private float[] _floatScratch = Array.Empty<float>();
        private byte[] _byteScratch = Array.Empty<byte>();

        /// <summary>Returns a reusable float buffer of exactly <paramref name="length"/> samples.</summary>
        public float[] GetFloatScratch(int length)
        {
            if (_floatScratch.Length != length) _floatScratch = new float[length];
            return _floatScratch;
        }

        /// <summary>Returns a reusable byte buffer of at least <paramref name="length"/> bytes.</summary>
        public byte[] GetByteScratch(int length)
        {
            if (_byteScratch.Length < length) _byteScratch = new byte[length];
            return _byteScratch;
        }

        public float[] Last64Samples { get; } = new float[64];
        public float[] SpectralBands { get; } = new float[8];
        private readonly float[] _fftReal = new float[64];
        private readonly float[] _fftImag = new float[64];

        // FFT bins grouped into the 8 spectrogram bands. Static: this runs on the output device thread.
        private static readonly int[][] SpectralBinGroups = [
            [1],
            [2, 3],
            [4, 5],
            [6, 7, 8],
            [9, 10, 11, 12],
            [13, 14, 15, 16, 17],
            [18, 19, 20, 21, 22, 23, 24],
            [25, 26, 27, 28, 29, 30, 31]
        ];

        public void UpdateSpectralBands()
        {
            try
            {
                FftAnalysis.ComputeFft(Last64Samples, _fftReal, _fftImag);
                int[][] binGroups = SpectralBinGroups;
                for (int b = 0; b < 8; b++)
                {
                    float sum = 0;
                    foreach (int bin in binGroups[b])
                    {
                        float r = _fftReal[bin];
                        float i = _fftImag[bin];
                        sum += (float)Math.Sqrt(r * r + i * i);
                    }
                    float avg = sum / binGroups[b].Length;
                    float targetValue = avg * 20.0f;
                    if (targetValue > 1.0f) targetValue = 1.0f;
                    if (targetValue > SpectralBands[b])
                        SpectralBands[b] = SpectralBands[b] * 0.5f + targetValue * 0.5f;
                    else
                        SpectralBands[b] = SpectralBands[b] * 0.8f + targetValue * 0.2f;
                }
            }
            catch {}
        }
    }

    private float[] GenerateIndustrialKeyDownChime()
    {
        int samples = SampleRate * 60 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / (double)SampleRate;
            float s1 = (float)Math.Sin(2.0 * Math.PI * 660.0 * t);
            float s2 = (float)Math.Sin(2.0 * Math.PI * 880.0 * t);
            float sample = (s1 + s2) * 0.5f;

            float env = 1.0f;
            if (i < 240) env = i / 240.0f;
            else if (i > samples - 240) env = (samples - i) / 240.0f;

            buffer[i] = sample * env * 0.12f;
        }
        return buffer;
    }

    private float[] GenerateIndustrialKeyUpChime()
    {
        int samples = SampleRate * 120 / 1000;
        float[] buffer = new float[samples];
        var rand = new Random();
        var lp = new BiquadFilter();
        var hp = new BiquadFilter();
        lp.SetLpCoefficients(1200, SampleRate);
        hp.SetHpCoefficients(400, SampleRate);

        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / (double)SampleRate;
            float noise = (float)(rand.NextDouble() * 2.0 - 1.0);
            noise = lp.Process(noise);
            noise = hp.Process(noise);

            float beep = (float)(Math.Sin(2.0 * Math.PI * 1000.0 * t) * Math.Exp(-t * 35));
            float sample = noise * 0.7f + beep * 0.3f;

            float env = 1.0f - ((float)i / (float)samples);
            buffer[i] = sample * env * 0.20f;
        }
        return buffer;
    }

    private float[] GenerateAlienKeyDownChime()
    {
        int samples = SampleRate * 80 / 1000;
        float[] buffer = new float[samples];
        double phase = 0;
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / (double)SampleRate;
            double freq = 1500.0 - 1200.0 * Math.Sin(Math.PI * t / (2.0 * 0.08));
            phase += 2.0 * Math.PI * freq / SampleRate;
            if (phase > 2.0 * Math.PI) phase -= 2.0 * Math.PI;

            float sample = (float)Math.Sin(phase);

            float env = 1.0f;
            if (i < 240) env = i / 240.0f;
            else if (i > samples - 240) env = (samples - i) / 240.0f;

            buffer[i] = sample * env * 0.12f;
        }
        return buffer;
    }

    private float[] GenerateAlienKeyUpChime()
    {
        int samples = SampleRate * 100 / 1000;
        float[] buffer = new float[samples];
        double phase = 0;
        var rand = new Random();
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / (double)SampleRate;
            double freq = 400.0 + 1600.0 * (t / 0.10);
            phase += 2.0 * Math.PI * freq / SampleRate;
            if (phase > 2.0 * Math.PI) phase -= 2.0 * Math.PI;

            float noise = (float)(rand.NextDouble() * 2.0 - 1.0);
            float sample = (float)(Math.Sin(phase) * (0.6 + 0.4 * noise));

            float env = 1.0f - ((float)i / (float)samples);
            buffer[i] = sample * env * 0.15f;
        }
        return buffer;
    }

    private float[] GenerateVintageKeyDownChime()
    {
        int samples = SampleRate * 40 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / (double)SampleRate;
            float sample = (float)(Math.Sin(2.0 * Math.PI * 150.0 * t) * Math.Exp(-t * 80.0));

            float env = 1.0f;
            if (i < 96) env = i / 96.0f;
            else if (i > samples - 96) env = (samples - i) / 96.0f;

            buffer[i] = sample * env * 0.3f;
        }
        return buffer;
    }

    private float[] GenerateVintageKeyUpChime()
    {
        int samples = SampleRate * 80 / 1000;
        float[] buffer = new float[samples];
        var rand = new Random();
        var lp = new BiquadFilter();
        var hp = new BiquadFilter();
        lp.SetLpCoefficients(1200, SampleRate);
        hp.SetHpCoefficients(800, SampleRate);

        for (int i = 0; i < samples; i++)
        {
            float noise = (float)(rand.NextDouble() * 2.0 - 1.0);
            noise = lp.Process(noise);
            noise = hp.Process(noise);

            if (rand.NextDouble() < 0.02)
            {
                noise += (float)(rand.NextDouble() * 2.0 - 1.0) * 0.5f;
            }

            float env = 1.0f - ((float)i / (float)samples);
            buffer[i] = noise * env * 0.25f;
        }
        return buffer;
    }

    private float[]? LoadCustomChimeFile(string filePath)
    {
        try
        {
            if (!System.IO.File.Exists(filePath)) return null;

            using var reader = new AudioFileReader(filePath);
            var monoProvider = new MonoSampleProvider(reader);
            
            ISampleProvider finalProvider = monoProvider;
            if (reader.WaveFormat.SampleRate != 48000)
            {
                finalProvider = new WdlResamplingSampleProvider(monoProvider, 48000);
            }

            var samples = new List<float>();
            float[] buffer = new float[1024];
            int read;
            while ((read = finalProvider.Read(buffer, 0, buffer.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    samples.Add(buffer[i]);
                }
            }
            return samples.ToArray();
        }
        catch (Exception ex)
        {
            LogService.Error($"Failed to load custom chime file {filePath}", ex);
            return null;
        }
    }

    private class MonoSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        public MonoSampleProvider(ISampleProvider source)
        {
            _source = source;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            int sourceChannels = _source.WaveFormat.Channels;
            if (sourceChannels == 1)
            {
                return _source.Read(buffer, offset, count);
            }

            float[] temp = new float[count * sourceChannels];
            int read = _source.Read(temp, 0, count * sourceChannels);
            int samplesRead = read / sourceChannels;
            for (int i = 0; i < samplesRead; i++)
            {
                float sum = 0;
                for (int c = 0; c < sourceChannels; c++)
                {
                    sum += temp[i * sourceChannels + c];
                }
                buffer[offset + i] = sum / sourceChannels;
            }
            return samplesRead;
        }
    }

    public void RegenerateHailChimes()
    {
        lock (_lock)
        {
            string profile = _hailRingtoneProfile;
            if (_config != null)
            {
                profile = _config.Config.HailRingtoneProfile;
            }

            switch (profile?.ToLowerInvariant())
            {
                case "aegis":
                    _outgoingHailChime = GenerateAegisOutgoingHailChime();
                    _incomingHailChime = GenerateAegisIncomingHailChime();
                    _hailConnectedChime = GenerateAegisHailConnectedChime();
                    _hailDisconnectedChime = GenerateAegisHailDisconnectedChime();
                    break;
                case "anvil":
                    _outgoingHailChime = GenerateAnvilOutgoingHailChime();
                    _incomingHailChime = GenerateAnvilIncomingHailChime();
                    _hailConnectedChime = GenerateAnvilHailConnectedChime();
                    _hailDisconnectedChime = GenerateAnvilHailDisconnectedChime();
                    break;
                case "drake":
                    _outgoingHailChime = GenerateDrakeOutgoingHailChime();
                    _incomingHailChime = GenerateDrakeIncomingHailChime();
                    _hailConnectedChime = GenerateDrakeHailConnectedChime();
                    _hailDisconnectedChime = GenerateDrakeHailDisconnectedChime();
                    break;
                case "origin":
                    _outgoingHailChime = GenerateOriginOutgoingHailChime();
                    _incomingHailChime = GenerateOriginIncomingHailChime();
                    _hailConnectedChime = GenerateOriginHailConnectedChime();
                    _hailDisconnectedChime = GenerateOriginHailDisconnectedChime();
                    break;
                case "rsi":
                default:
                    _outgoingHailChime = OutgoingHailChime;
                    _incomingHailChime = IncomingHailChime;
                    _hailConnectedChime = HailConnectedChime;
                    _hailDisconnectedChime = HailDisconnectedChime;
                    break;
            }
        }
    }

    private static float[] GenerateAegisOutgoingHailChime()
    {
        int samples = 48000 * 600 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            double freq = 523.25;
            if (i >= 7200 && i < 14400) freq = 659.25;
            else if (i >= 14400) freq = 783.99;

            float sample = (float)Math.Sin(2 * Math.PI * freq * t);
            float env = 1.0f;
            if (i < 480) env = i / 480.0f;
            else if (i > samples - 960) env = (samples - i) / 960.0f;
            
            if (i >= 7000 && i < 7400) env *= Math.Abs(7200 - i) / 200.0f;
            if (i >= 14200 && i < 14600) env *= Math.Abs(14400 - i) / 200.0f;

            buffer[i] = sample * env * 0.15f;
        }
        return buffer;
    }

    private static float[] GenerateAegisIncomingHailChime()
    {
        int samples = 48000 * 400 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = 0f;
            if (i < 7200)
            {
                sample = (float)Math.Sin(2 * Math.PI * 880.0 * t);
                float env = 1.0f;
                if (i < 240) env = i / 240.0f;
                else if (i > 6960) env = (7200 - i) / 240.0f;
                sample *= env;
            }
            else if (i >= 9600)
            {
                double t2 = (double)(i - 9600) / 48000.0;
                sample = (float)Math.Sin(2 * Math.PI * 987.77 * t2);
                float env = 1.0f;
                int elapsed = i - 9600;
                if (elapsed < 240) env = elapsed / 240.0f;
                else if (i > samples - 240) env = (samples - i) / 240.0f;
                sample *= env;
            }
            buffer[i] = sample * 0.15f;
        }
        return buffer;
    }

    private static float[] GenerateAegisHailConnectedChime()
    {
        int samples = 48000 * 300 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            double freq = 523.25;
            if (i >= 3600 && i < 7200) freq = 659.25;
            else if (i >= 7200 && i < 10800) freq = 783.99;
            else if (i >= 10800) freq = 1046.50;

            float sample = (float)Math.Sin(2 * Math.PI * freq * t);
            float env = 1.0f;
            if (i < 240) env = i / 240.0f;
            else if (i > samples - 480) env = (samples - i) / 480.0f;

            buffer[i] = sample * env * 0.15f;
        }
        return buffer;
    }

    private static float[] GenerateAegisHailDisconnectedChime()
    {
        int samples = 48000 * 300 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            double freq = 783.99;
            if (i >= 4800 && i < 9600) freq = 659.25;
            else if (i >= 9600) freq = 523.25;

            float sample = (float)Math.Sin(2 * Math.PI * freq * t);
            float env = 1.0f;
            if (i < 240) env = i / 240.0f;
            else if (i > samples - 480) env = (samples - i) / 480.0f;

            buffer[i] = sample * env * 0.15f;
        }
        return buffer;
    }

    private static float[] GenerateAnvilOutgoingHailChime()
    {
        int samples = 48000 * 600 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float s1 = (float)Math.Sin(2 * Math.PI * 220.0 * t);
            float s2 = (float)Math.Sin(2 * Math.PI * 277.18 * t);
            float sample = (s1 + s2) * 0.5f;

            float env = 1.0f;
            if (i < 480) env = i / 480.0f;
            else if (i > samples - 960) env = (samples - i) / 960.0f;

            buffer[i] = sample * env * 0.2f;
        }
        return buffer;
    }

    private static float[] GenerateAnvilIncomingHailChime()
    {
        int samples = 48000 * 400 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float s1 = (float)Math.Sin(2 * Math.PI * 329.63 * t);
            float s2 = (float)Math.Sin(2 * Math.PI * 415.30 * t);
            float sample = (s1 + s2) * 0.5f;

            float env = 1.0f;
            if (i < 480) env = i / 480.0f;
            else if (i > samples - 480) env = (samples - i) / 480.0f;

            buffer[i] = sample * env * 0.2f;
        }
        return buffer;
    }

    private static float[] GenerateAnvilHailConnectedChime()
    {
        int samples = 48000 * 400 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = 0f;
            if (i < 4800)
            {
                sample = (float)Math.Sin(2 * Math.PI * 440.0 * t);
            }
            else if (i >= 7200 && i < 12000)
            {
                sample = (float)Math.Sin(2 * Math.PI * 440.0 * t);
            }
            else if (i >= 14400 && i < 19200)
            {
                sample = (float)Math.Sin(2 * Math.PI * 440.0 * t);
            }

            float env = 1.0f;
            if (i < 240) env = i / 240.0f;
            else if (i > samples - 240) env = (samples - i) / 240.0f;

            buffer[i] = sample * env * 0.15f;
        }
        return buffer;
    }

    private static float[] GenerateAnvilHailDisconnectedChime()
    {
        int samples = 48000 * 300 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float s1 = (float)Math.Sin(2 * Math.PI * 220.0 * t);
            float s2 = (float)Math.Sin(2 * Math.PI * 110.0 * t);
            float sample = (s1 + s2) * 0.5f;

            float env = 1.0f - ((float)i / samples);
            buffer[i] = sample * env * 0.2f;
        }
        return buffer;
    }

    private static float[] GenerateDrakeOutgoingHailChime()
    {
        int samples = 48000 * 600 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = Math.Sin(2 * Math.PI * 300.0 * t) >= 0 ? 1.0f : -1.0f;
            float env = 1.0f;
            if (i < 480) env = i / 480.0f;
            else if (i > samples - 960) env = (samples - i) / 960.0f;
            buffer[i] = sample * env * 0.08f;
        }
        return buffer;
    }

    private static float[] GenerateDrakeIncomingHailChime()
    {
        int samples = 48000 * 400 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = 0f;
            if (i < 7200 || (i >= 9600 && i < 16800))
            {
                float s1 = Math.Sin(2 * Math.PI * 440.0 * t) >= 0 ? 1.0f : -1.0f;
                float s2 = Math.Sin(2 * Math.PI * 460.0 * t) >= 0 ? 1.0f : -1.0f;
                sample = (s1 + s2) * 0.5f;
            }
            float env = 1.0f;
            if (i < 480) env = i / 480.0f;
            else if (i > samples - 480) env = (samples - i) / 480.0f;
            buffer[i] = sample * env * 0.08f;
        }
        return buffer;
    }

    private static float[] GenerateDrakeHailConnectedChime()
    {
        int samples = 48000 * 200 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = 0f;
            if (i < 3600 || (i >= 4800 && i < 8400))
            {
                sample = Math.Sin(2 * Math.PI * 600.0 * t) >= 0 ? 1.0f : -1.0f;
            }
            float env = 1.0f;
            if (i < 240) env = i / 240.0f;
            else if (i > samples - 240) env = (samples - i) / 240.0f;
            buffer[i] = sample * env * 0.08f;
        }
        return buffer;
    }

    private static float[] GenerateDrakeHailDisconnectedChime()
    {
        int samples = 48000 * 300 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = Math.Sin(2 * Math.PI * 200.0 * t) >= 0 ? 1.0f : -1.0f;
            float env = 1.0f - ((float)i / samples);
            buffer[i] = sample * env * 0.08f;
        }
        return buffer;
    }

    private static float[] GenerateOriginOutgoingHailChime()
    {
        int samples = 48000 * 800 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = 0f;
            
            if (i >= 0) sample += (float)(Math.Sin(2 * Math.PI * 440.0 * t) * Math.Exp(-t * 6));
            if (i >= 2400) sample += (float)(Math.Sin(2 * Math.PI * 554.37 * (t - 0.05)) * Math.Exp(-(t - 0.05) * 5));
            if (i >= 4800) sample += (float)(Math.Sin(2 * Math.PI * 659.25 * (t - 0.10)) * Math.Exp(-(t - 0.10) * 4));
            if (i >= 7200) sample += (float)(Math.Sin(2 * Math.PI * 880.0 * (t - 0.15)) * Math.Exp(-(t - 0.15) * 3));

            float env = 1.0f;
            if (i < 480) env = i / 480.0f;
            else if (i > samples - 1920) env = (samples - i) / 1920.0f;

            buffer[i] = sample * env * 0.12f;
        }
        return buffer;
    }

    private static float[] GenerateOriginIncomingHailChime()
    {
        int samples = 48000 * 500 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = 0f;
            if (i >= 0) sample += (float)(Math.Sin(2 * Math.PI * 880.0 * t) * Math.Exp(-t * 8));
            if (i >= 2400) sample += (float)(Math.Sin(2 * Math.PI * 1109.0 * (t - 0.05)) * Math.Exp(-(t - 0.05) * 7));
            if (i >= 4800) sample += (float)(Math.Sin(2 * Math.PI * 1318.5 * (t - 0.10)) * Math.Exp(-(t - 0.10) * 6));

            float env = 1.0f;
            if (i < 480) env = i / 480.0f;
            else if (i > samples - 960) env = (samples - i) / 960.0f;

            buffer[i] = sample * env * 0.12f;
        }
        return buffer;
    }

    private static float[] GenerateOriginHailConnectedChime()
    {
        int samples = 48000 * 500 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = 0f;
            if (i >= 0) sample += (float)(Math.Sin(2 * Math.PI * 523.25 * t) * Math.Exp(-t * 12));
            if (i >= 1200) sample += (float)(Math.Sin(2 * Math.PI * 659.25 * (t - 0.025)) * Math.Exp(-(t - 0.025) * 10));
            if (i >= 2400) sample += (float)(Math.Sin(2 * Math.PI * 783.99 * (t - 0.05)) * Math.Exp(-(t - 0.05) * 8));
            if (i >= 3600) sample += (float)(Math.Sin(2 * Math.PI * 1046.5 * (t - 0.075)) * Math.Exp(-(t - 0.075) * 6));
            if (i >= 4800) sample += (float)(Math.Sin(2 * Math.PI * 1318.5 * (t - 0.10)) * Math.Exp(-(t - 0.10) * 5));

            float env = 1.0f;
            if (i < 240) env = i / 240.0f;
            else if (i > samples - 480) env = (samples - i) / 480.0f;

            buffer[i] = sample * env * 0.12f;
        }
        return buffer;
    }

    private static float[] GenerateOriginHailDisconnectedChime()
    {
        int samples = 48000 * 400 / 1000;
        float[] buffer = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / 48000.0;
            float sample = 0f;
            if (i >= 0) sample += (float)(Math.Sin(2 * Math.PI * 659.25 * t) * Math.Exp(-t * 8));
            if (i >= 2400) sample += (float)(Math.Sin(2 * Math.PI * 523.25 * (t - 0.05)) * Math.Exp(-(t - 0.05) * 6));

            float env = 1.0f;
            if (i < 240) env = i / 240.0f;
            else if (i > samples - 480) env = (samples - i) / 480.0f;

            buffer[i] = sample * env * 0.12f;
        }
        return buffer;
    }
}

internal class AudioPacket
{
    public ushort SequenceNumber { get; set; }
    public byte AudioType { get; set; }
    public byte[] OpusData { get; set; } = Array.Empty<byte>();
    public bool ApplyRadioEffect { get; set; }
    public ProximityMetadata? Metadata { get; set; }
    public double Distance { get; set; }
    public string SpeakerZone { get; set; } = string.Empty;
    public string ListenerZone { get; set; } = string.Empty;
    public bool IsIntercom { get; set; }
}

public class SpeakerTelemetry
{
    public string PlayerName { get; set; } = string.Empty;
    public byte AudioType { get; set; }
    public bool IsIntercom { get; set; }
    public float[] SpectralBands { get; set; } = new float[8];
}

/// <summary>
/// Per-speaker jitter buffer ordered by 16-bit sequence number (wraparound aware).
/// Late packets whose slot was already played or concealed are discarded, packet loss
/// concealment is limited to a few consecutive frames, short bursts start playing after a
/// bounded wait, and the stream state is reset after a period without packets.
/// </summary>
internal class JitterBuffer
{
    private readonly SortedList<ushort, AudioPacket> _packets = new(new SequenceNumberComparer());
    private readonly object _lock = new();
    private readonly Func<long> _clockMs;
    private ushort? _expectedSeq;
    // Oldest sequence number that may still be played. Older packets are stale.
    private ushort? _nextPlayableSeq;
    private bool _isBuffering = true;
    private long _bufferingStartMs = -1;
    private long _lastEnqueueMs = -1;
    private int _consecutivePlc;
    private int _consecutiveStale;

    private const int MaxBufferSize = 50;
    private const int TargetDelayFrames = 3;

    /// <summary>Maximum number of consecutive concealed frames before skipping to the next buffered packet.</summary>
    internal const int MaxConsecutivePlcFrames = 4;

    /// <summary>Maximum time a buffered packet waits for the prebuffer to fill before playback starts.</summary>
    internal const int MaxBufferingWaitMs = 80;

    /// <summary>Time without any packet after which the stream state is forgotten.</summary>
    internal const int StreamIdleResetMs = 500;

    /// <summary>Number of consecutive stale packets that is treated as a sender sequence restart.</summary>
    internal const int StaleRestartThreshold = 25;

    public JitterBuffer() : this(() => Environment.TickCount64)
    {
    }

    internal JitterBuffer(Func<long> clockMs)
    {
        _clockMs = clockMs ?? throw new ArgumentNullException(nameof(clockMs));
    }

    public int Count
    {
        get { lock (_lock) return _packets.Count; }
    }

    /// <summary>Number of late packets discarded since creation.</summary>
    public int DroppedStalePackets
    {
        get { lock (_lock) return _droppedStale; }
    }
    private int _droppedStale;

    public void Enqueue(AudioPacket packet)
    {
        lock (_lock)
        {
            long now = _clockMs();
            ResetIfIdle(now);
            _lastEnqueueMs = now;

            ushort seq = packet.SequenceNumber;
            if (_nextPlayableSeq.HasValue && CompareSequenceNumbers(seq, _nextPlayableSeq.Value) < 0)
            {
                _consecutiveStale++;
                if (_consecutiveStale < StaleRestartThreshold)
                {
                    // Its slot was already played or concealed: playing it now would rewind the stream
                    _droppedStale++;
                    return;
                }

                // A long run of "old" packets means the sender restarted its sequence numbers
                ResetStream();
            }
            _consecutiveStale = 0;

            if (_packets.ContainsKey(seq))
            {
                return;
            }

            if (_packets.Count >= MaxBufferSize)
            {
                _packets.RemoveAt(0);
            }

            if (_packets.Count == 0 && _isBuffering)
            {
                _bufferingStartMs = now;
            }

            _packets.Add(seq, packet);
        }
    }

    public AudioPacket? Dequeue(out bool isPlcNeeded)
    {
        isPlcNeeded = false;
        lock (_lock)
        {
            long now = _clockMs();
            ResetIfIdle(now);

            if (_packets.Count == 0)
            {
                _expectedSeq = null;
                _isBuffering = true;
                _consecutivePlc = 0;
                return null;
            }

            if (_isBuffering)
            {
                // Short bursts (fewer packets than the prebuffer target) start after a bounded
                // wait or as soon as their end-of-transmission marker is buffered
                if (_packets.Count >= TargetDelayFrames ||
                    ContainsEndOfTransmission() ||
                    (_bufferingStartMs >= 0 && now - _bufferingStartMs >= MaxBufferingWaitMs))
                {
                    _isBuffering = false;
                }
                else
                {
                    return null;
                }
            }

            if (!_expectedSeq.HasValue)
            {
                _expectedSeq = _packets.Keys[0];
                _nextPlayableSeq = _expectedSeq;
            }

            ushort currentExpected = _expectedSeq.Value;

            if (_packets.TryGetValue(currentExpected, out var packet))
            {
                _packets.Remove(currentExpected);
                return Release(packet);
            }

            // Every buffered packet is newer than the expected one (older packets are rejected on enqueue)
            if (_consecutivePlc < MaxConsecutivePlcFrames)
            {
                _consecutivePlc++;
                isPlcNeeded = true;
                _expectedSeq = (ushort)(currentExpected + 1);
                _nextPlayableSeq = _expectedSeq;
                return null;
            }

            // Concealment budget exhausted: skip the gap and play the oldest buffered packet
            var next = _packets.Values[0];
            _packets.RemoveAt(0);
            return Release(next);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            ResetStream();
        }
    }

    private AudioPacket Release(AudioPacket packet)
    {
        _consecutivePlc = 0;
        _expectedSeq = (ushort)(packet.SequenceNumber + 1);
        _nextPlayableSeq = _expectedSeq;
        if (_packets.Count == 0)
        {
            _expectedSeq = null;
            _isBuffering = true;
            _bufferingStartMs = -1;
        }
        return packet;
    }

    private bool ContainsEndOfTransmission()
    {
        foreach (var p in _packets.Values)
        {
            if (p.OpusData.Length == 0) return true;
        }
        return false;
    }

    private void ResetIfIdle(long now)
    {
        if (_lastEnqueueMs >= 0 && now - _lastEnqueueMs > StreamIdleResetMs)
        {
            ResetStream();
        }
    }

    private void ResetStream()
    {
        _packets.Clear();
        _expectedSeq = null;
        _nextPlayableSeq = null;
        _isBuffering = true;
        _bufferingStartMs = -1;
        _lastEnqueueMs = -1;
        _consecutivePlc = 0;
        _consecutiveStale = 0;
    }

    public static int CompareSequenceNumbers(ushort a, ushort b)
    {
        if (a == b) return 0;
        ushort diff = (ushort)(a - b);
        if (diff < 32768)
            return 1;
        else
            return -1;
    }

    private class SequenceNumberComparer : IComparer<ushort>
    {
        public int Compare(ushort x, ushort y)
        {
            return CompareSequenceNumbers(x, y);
        }
    }
}
