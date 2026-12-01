# 🎮 XuruVOIP Client User Guide

Welcome to the **XuruVOIP Client Guide**! This guide is designed to help you set up and use the voice client while playing Star Citizen, even if you are not a computer expert.

Go back to the [README](../README.md). Related guides: [Features Guide](functionnalities.md), [Server Guide](server_guide.md), [Stream Deck Guide](streamdeck_guide.md).

---

## 🌟 What is the XuruVOIP Client?

The **XuruVOIP Client** is a Windows application that runs on your gaming computer. It works in the background to:
1. Capture your voice from your microphone.
2. Read your in-game position from the Star Citizen debug overlay on screen (OCR[^ocr]), and confirm your game session with `Game.log`.
3. Apply realistic sound effects (like making you sound like you are inside a space suit helmet or broadcasting your voice ship-wide).
4. Send your voice to other players near you or on your radio channels.

---

## 📦 Installing the Client

Requirements: Windows 10 or 11 (x64). The installer and executables are not digitally signed, so Windows SmartScreen may block them at first.

* **Option A: Windows Package Manager ([winget][winget])**
  ```powershell
  winget install XuruDragon.XuruVOIPClient
  ```
  Only final releases are published to winget. Pre-releases (for example `1.0.0-RC2`) are never sent to winget: install them with option B or C.
* **Option B: MSI Installer**
  1. Download `XuruVoipClient-win-x64.msi` from the [releases page][releases].
  2. Right-click the file, select **Properties**, check **Unblock** at the bottom of the *General* tab, then click **Apply**.
  3. Double-click the file and follow the installer. Windows shows an "Unknown Publisher" prompt: click **Yes** or **Run**.
* **Option C: Portable ZIP**
  1. Download `XuruVoipClient-win-x64.zip` from the [releases page][releases].
  2. Extract it to any folder (for example `C:\Games\XuruVoip`).
  3. Right-click `XuruVoipClient.exe`, select **Properties**, check **Unblock**, then click **Apply**.
  4. Double-click `XuruVoipClient.exe` to run the client without installing it.

Every release also ships a `SHA256SUMS` file to check the downloads (see [Verifying a download](server_guide.md#verifying-a-download)).

Your settings are stored in `%APPDATA%\XuruVoip\config.json`; the speech-to-text model, when downloaded, is stored in `%APPDATA%\XuruVoip\models`.

**Building from source:** install the [.NET 9 SDK][dotnet9], then run `dotnet run` in the `client` folder.

---

## 🔄 Compatibility and Upgrading from 1.0.0-RC1

* **Update everything together:** 1.0.0-RC2 and later use network protocol v2 and cannot talk to 1.0.0-RC1 servers or clients. Update your client, the server and the Stream Deck plugin to the same release (see the [server guide](server_guide.md#-compatibility-and-upgrading-from-100-rc1)).
* **Settings are migrated automatically on the first start:**
  * The server password, the player password and the Companion access token are encrypted in `config.json` with Windows DPAPI[^dpapi] ([Microsoft documentation][dpapi]). They can only be read by your Windows account on this computer.
  * The position source is switched once to the **OCR Screen Scanner**, because Star Citizen 4.10 no longer writes your coordinates to `Game.log`. Make sure the debug overlay is visible (see [Position Tracking](#-position-tracking-star-citizen-410)).
  * **Confirm the position with Game.log** is enabled.
  * **Hotkeys only when Star Citizen is focused** is enabled.
  * The Companion App only accepts connections from the same PC. Phones and tablets need **Allow access from the local network (phone)** and a new scan of the QR code.
* **First connection:** the client remembers the server certificate (trust on first use[^tofu]) and warns you if it changes later.
* **Player name:** 3 to 32 characters, letters, digits, `_` and `-` only.

---

## 🗂️ Settings Window Overview

The **Settings** window has ten tabs:

| Tab | Main settings |
| :--- | :--- |
| **General** | Client language, HUD & app theme, optional `Game.log` path (**Browse**, **Auto-Detect**), client logging, Discord Rich Presence |
| **Connection** | Server address, position and audio ports, username, user password, server password, hardware ID, network diagnostics |
| **OCR** | Position tracking source, **Confirm the position with Game.log**, monitor, OCR interval, scan region, last OCR output |
| **Devices & Levels** | Input and output devices, input gain, output volume, proximity/radio/profile volumes, proximity transmission mode (PTT or VAD), VAD sensitivity, 5-second microphone test |
| **Comms & Acoustics** | 3D spatial audio, HRTF, environmental acoustics, planetary atmosphere, radio degradation and delay, radio chimes (profile, custom files, chime designer), noise gate, PTT latch, **Hotkeys only when Star Citizen is focused**, text-to-speech relay and hailing ringtone, wake-word engine |
| **Voice Modulation** | Whisper Mode and its hotkey, microphone loopback, helmet modulator, voice changer, custom vocal modulator |
| **Overlay** | HUD overlay, mini-radar and its range, screen corner, speech-to-text captions, translation subtitles, spectrogram |
| **Integrations** | Voice commands and calibration wizard, Companion App (port, QR code, local network access, access token, tactical map), UDP telemetry, G-force/exertion distortion (unavailable since Star Citizen 4.10), radio repeaters, ship PA, intercom degradation |
| **Voice Macros** | Custom voice-triggered key sequences |
| **Hotkeys** | Push-to-talk, voice command, helmet, radio cycle, hail, mute keys, and the keys used by voice-activated ship controls |

---

## 📍 Position Tracking (Star Citizen 4.10)

Positional audio, the radar and ship-to-ship calls need your in-game position.

* **Source:** since Star Citizen 4.10, the game no longer writes player coordinates to `Game.log`. The **OCR Screen Scanner** (Settings > **OCR** > **Position Tracking Source**) is the default and the only source that works on 4.10. The **Game.log Reader (GRTPR)** only works with Star Citizen 4.9 and earlier.
* **Debug overlay:** the OCR reads the `Zone: ... Pos: ...` lines of the in-game debug overlay (`r_DisplayInfo` console variable). The overlay must stay visible on screen while you play.
* **Capture region:** by default the capture region is anchored to the top-right corner of the game window, where the overlay is drawn. If your overlay is elsewhere (other resolution or UI scale), click **Define Scan Region** in the **OCR** tab and select it again. Each capture is read several times with different contrast thresholds, and only consistent readings are used.
* **Location panel:** its title shows the active source: **Location (OCR)** or **Location (Game.log)**. It also shows the game server shard when it is known.

### Game.log confirmation (shard and leaving the game)
* Setting: **Confirm the position with Game.log** (Settings > **OCR**, under the source selector). Enabled by default.
* It only works when a `Game.log` is available (the path set in **General**, or the one detected next to the running game). Positional audio never requires it: OCR alone is enough.
* **Shard:** the client reads the game server shard from `Game.log` (also when it is started after you joined, by scanning the end of the existing log) and sends it with your position. Players on different shards do not hear each other in proximity and cannot hail each other, even at the same coordinates. When either side has no shard (setting disabled, no `Game.log`, older client), nothing is filtered.
* **Leaving the game:** when `Game.log` shows that you left the game world (server disconnect, quit) or joined another server, your position is cleared if no new position is read within 10 seconds: you leave proximity on the server (radio is unaffected) and the location panel shows its waiting text. The next position restores everything.
* With the setting disabled, no shard is sent and the position is never cleared from `Game.log`.

### Players in neighbouring zones
* The 4.10 overlay shows several zone lines (local zone, planet or object container, solar system, root). The client sends the local position and, in addition, the position in the enclosing frame (the planet or object container line, else the solar system line).
* Players in the same zone are compared with their local coordinates. Players in different zones of the same planet or container are compared with their positions in that enclosing frame, so they can hear each other across a zone boundary. In that case the distance is exact but the direction of the voice is approximate. Players without a shared frame are not in proximity.
* The HUD radar, the companion tactical map and the nearest-player search for calls apply the same rule, so they show exactly the players you can hear in proximity (same shard, same zone or same enclosing frame).

---

## 🛠️ Step 1: Initial Audio Setup

When you open the client for the first time, open **Settings** > **Devices & Levels** and select your audio devices.

1. **Select your Microphone:** choose it in **Input Device (Microphone)**.
2. **Select your Headphones/Speakers:** choose them in **Output Device**.
3. **Adjust Volume & Boost:**
   * **Input Gain** (-20 to +20 dB): If your friends say you are too quiet, drag this slider to the right. If you are too loud, drag it to the left.
   * **Output Volume:** Adjusts how loud other players sound in your ears.
   * **Channel Volumes:** Adjust the playback volume of each communication channel:
     * **Proximity Channel Volume:** localized 3D voice chat.
     * **Radio Channel Volume:** radio communications.
     * **Profile Channel Volume:** custom profile channels.

---

## 🎤 Step 2: Choosing How to Talk (PTT vs. VAD)

You can choose between two methods to transmit your proximity voice (**Proximity Transmission Mode** in **Devices & Levels**):

### Method A: Push-to-Talk (PTT)
* **What it is:** You only transmit your voice when holding down a specific key.
* **How to use it:**
  1. Select **PTT (Push-To-Talk)**.
  2. Click in the key binding box for the channel you want (**PTT Proximity Key** for people close to you, **PTT Radio Key** or **PTT Profile Key** in the **Hotkeys** tab). Defaults: `CapsLock`, `NumPad1`, `NumPad2`.
  3. Press the key you want to use.
  4. Hold that key down while speaking, and release it when you are done.

### Method B: Voice Activation (VAD)
* **What it is:** The application listens to your voice and automatically transmits when it detects you speaking.
* **How to use it:**
  1. Select **VAD (Voice Detection)**.
  2. Adjust the **VAD Sensitivity** slider.
     * **High Sensitivity:** Captures quiet whispers, but might accidentally transmit background noises (like keyboard clicks or fan noise).
     * **Low Sensitivity:** Prevents background noise, but you will need to speak louder to trigger it.
  3. Transmission stays open for a short moment after you stop speaking, so the ends of words are not cut.

---

## 🚀 Immersive Features & How to Configure Them

XuruVOIP includes special features that make voice communication match your gameplay. The [Features Guide](functionnalities.md) explains how each one works.

### 🪖 1. Space Suit Helmet Modulation
* **What it does:** When your helmet is on, your voice sounds like a suit radio transmission, with subtle breathing and suit fan sounds.
* **How to configure it:**
  * **Enable Helmet/Suit Comms Modulator** in **Voice Modulation** (enabled by default).
  * Toggle the helmet state manually with the **Helmet Toggle Key** (default `H`).
  * When a `Game.log` is available, the client also detects when you equip or remove your helmet and updates the state automatically.

### 🤢 2. G-Force & Physical Exertion voice distortion
> **Unavailable since Star Citizen 4.10:** the game no longer writes G-force or stamina values to `Game.log`, so this option is greyed out in Settings > **Integrations** ("Unavailable since Star Citizen 4.10"). The voice effect is kept: it still reacts to the manual G-force/exertion values of the Companion App sliders and the Stream Deck dial.

* **What it does:** Simulates physical strain on your character's voice: a trembling, deeper voice under G-force and heavy breathing when exhausted.
* **How to configure it:** a value already saved in `config.json` is kept and can still be toggled from the Companion App.

### 📢 3. Ship Public Address (PA) System
* **What it does:** Allows ship captains or crew members to broadcast a ship-wide message to everyone inside the same spaceship.
  * PA broadcasts bypass local proximity mutes (so everyone on board hears you).
  * Plays a sci-fi chime alert before you start speaking.
  * Adds a megaphone filter to make it sound like it is coming from ceiling speakers.
* **How to configure it:**
  * Check **Enable Ship PA System** in **Integrations** (the server must also have `XURUVOIP_ENABLE_SHIP_PA=1`).
  * Set the **PA Broadcast Hotkey** (default `P`).
  * Press and hold the key to make a ship-wide announcement.

### 📡 4. Tactical Radio Repeaters
* **What it does:** If you are too far away from someone to reach them directly over the radio, players acting as repeater beacons can relay the signal.
* **How to configure it:**
  * Check **Enable Radio Repeaters (Multi-hop Routing)** in **Integrations**.
  * To act as a repeater for your team, check **Act as Radio Repeater Beacon**.

### ⚡ 5. Dynamic Intercom Degradation (Ship Damage/Status)
* **What it does:** Simulates communication interference on the ship intercom (the `Intercom_` channel you automatically join when boarding a ship).
  * **Shield Hits Effect:** a burst of static and crackles for 2.5 seconds.
  * **Critical Power Effect:** an electrical hum, a lower voice pitch and saturation.
  * **Quantum Travel Effect:** a flanger/phaser sweep and a high-frequency whine.
* **How to configure it:**
  * Check **Enable Intercom Degradation (Ship Status)** in **Integrations** (disabled by default).
  * Toggle the individual sub-effects (**Shield Hits**, **Critical Power**, **Quantum Travel**).
  * When active, the HUD overlay shows `⚡ INTERCOM: STATIC BURST`, `⚡ INTERCOM: POWER LOSS` or `⚡ INTERCOM: QUANTUM WAVE`.
* **How it is detected (Star Citizen 4.10):**
  * **Quantum Travel:** `Game.log` only records the arrival of a jump. The start is detected from the OCR position: when the speed in the planet or star system frame exceeds 5,000 km/s on two consecutive captures, quantum travel begins. It ends on the `Quantum Drive Arrived` line of `Game.log`, or when the speed stays below 1,000 km/s on two consecutive captures, after a 10-minute safety timeout, or when you leave the game world. Without the OCR source (or when the overlay shows no planet/system line) no quantum start is detected.
  * **Shield Hits / Critical Power:** these effects still rely on `Game.log` patterns that are **not verified on Star Citizen 4.10**.

### 🎙️ 6. Offline Voice Commands (Hands-Free PTT)
* **What it does:** Hold a dedicated key and speak a command (helmet visor, mutes, radio channel, voice changer, ship controls, macros) without other players hearing you.
  * **Suppressed Transmit:** Holding the Voice Command key silences your proximity and radio voice streams.
  * **Offline Transcription:** Uses an offline Whisper speech-to-text model.
  * **Confidence Threshold:** A slider adjusts how strictly your speech must match a command.
  * **Supported Languages:** English, French, German, Spanish, Portuguese, Japanese and Chinese.
* **How to configure it:**
  * Check **Enable Voice Commands (Hands-Free PTT)** in **Integrations** (disabled by default).
  * *The first activation downloads the Whisper model (about 75 MB) in the background. The download is checked (size and SHA-256) before use; a partial or corrupt file is downloaded again.*
  * Assign the **Voice Command Key (PTT)** in **Hotkeys** (default `V`).
  * Hold the key, speak (e.g. *"Computer, toggle visor"*, French: *"Ordinateur, basculer le casque"*, German: *"Kanal auf Alpha"*), and release it to execute.
  * The full command list is in the [Features Guide](functionnalities.md#8-hands-free-ptt-voice-commands).

### 📞 7. Ship-to-Ship Hailing & Calling
* **What it does:** Places a private call to another player within 5,000 meters (same shard, same zone or same planet/system frame). During the call your voice is sent automatically when you speak, without a push-to-talk key.
* **How to configure it:**
  1. In **Hotkeys**, bind **Initiate Hail Key**, **Accept Hail Key** and **Decline/End Hail Key** (not bound by default).
  2. **Initiate Hail** calls the nearest player within 5,000 meters (same shard, same zone or same planet/system frame). You hear a dialing tone; the target hears a ringtone and sees a HUD notification.
  3. The target presses **Accept** to answer or **Decline** to refuse. **Decline** also hangs up an active call. An unanswered call ends after 30 seconds.

### 🔤 8. Visor HUD Real-Time Translation Subtitles
* **What it does:** Transcribes incoming voices with the offline Whisper model and translates common military/flight phrases into your client language, shown on the HUD with the source and target languages (e.g. `[FR -> EN] Subtitle text`).
* **How to configure it:**
  1. Check **Enable Real-Time HUD Translation Subtitles** in **Overlay** (disabled by default).
  2. If the Whisper model is not present yet, a warning appears and the model downloads in the background.

### 🔌 9. External Hardware Telemetry (Sim-Pit UDP Sync)
* **What it does:** Broadcasts your VoIP and helmet states as JSON to `127.0.0.1` every 100 ms, for sim-pit LEDs, Arduino or Raspberry Pi boards and other external displays.
* **How to configure it:**
  1. Check **Enable Telemetry Broadcast (UDP)** in **Integrations** (disabled by default).
  2. Set the **Telemetry Broadcast Port** (default `8895`).

### 🪐 10. Planetary Atmosphere Density Simulation
* **What it does:** Scales your proximity voice range and muffles voices outdoors on thin-atmosphere moons (for example Cellin). Pressurized interiors (ship cabins, stations, facilities) are not affected.
* **How to configure it:** Check **Enable Planetary Atmosphere Simulation (Muffling & Range)** in **Comms & Acoustics** (disabled by default). It uses the zone name from your position.

### 🎧 11. Binaural HRTF Spatial Audio
* **What it does:** Simulates head and ear effects to give 3D cues over ordinary stereo headphones.
* **How to configure it:** Check **Enable HRTF Binaural Rendering (Headphones)** in **Comms & Acoustics** (disabled by default), or toggle it from the Companion App or the Stream Deck.

### 📊 12. Visor HUD 3D Spectrogram
* **What it does:** Shows a small frequency spectrum next to each speaking player on the HUD.
* **How to configure it:** Check **Enable Visor HUD 3D Spectrogram** in **Overlay** (disabled by default).

### 🎙️ 13. Voice-Activated Ship Controls
* **What it does:** Speaking a command such as "open doors" or "landing gear" presses the matching Star Citizen key for you.
* **How to configure it:**
  1. In **Hotkeys**, check the **Voice-Activated Ship Controls (Simulated Keys)** section and set each key to match your Star Citizen bindings.
  2. Enable voice commands (feature 6), hold the **Voice Command Key (PTT)**, speak the command, and release the key.

### 🎛️ 14. Custom Vocal Preset Modulator Editor
* **What it does:** Design your own sci-fi voice instead of using the presets.
* **How to configure it:**
  1. Check **Enable Custom Vocal Modulator (Overrides presets)** in **Voice Modulation**.
  2. Tweak the parameters:
     * **Pitch Shift:** 0.5x (deep) to 2.0x (high-pitched).
     * **Ring Modulator Frequency & Mix:** metallic, robotic textures.
     * **Flanger Depth, Rate & Feedback:** floating/phaser sweeps.
     * **Custom Bitcrusher:** 2 to 16 bits.

### 🪐 15. Planetary Distance-Based Radio Delay
* **What it does:** Adds a radio delay based on distance (about 3.3 ms per kilometer, up to 3 seconds).
* **How to configure it:** Check **Enable Planetary Distance-Based Radio Delay** in **Comms & Acoustics**.

### 📁 16. Custom Radio PTT Chime Files
* **What it does:** Replaces the radio key-down and key-up chimes with your own WAV or MP3 files.
* **How to configure it:**
  1. Place `radio_key_down.wav` (or `.mp3`) and `radio_key_up.wav` (or `.mp3`) in the `Resources/` folder next to the client executable.
  2. Check **Enable Custom PTT Chimes** in **Comms & Acoustics**. The files are converted to the client audio format on load.

### 🛸 17. HUD 3D Radar Elevation Indicators
* **What it does:** When a speaking player is 2 meters or more above or below you, the mini-radar shows an arrow and the height difference (e.g. `Bob (▲ 12m)`).
* **How to configure it:** Automatic when the overlay and the mini-radar are enabled and your position is tracked.

### 💬 18. In-App Speech Caption Logs Viewer
* **What it does:** The **SPEECH CAPTIONS** tab of the main window lists the last 30 captions and voice commands with time and sender.
* **How to configure it:** Automatic when captions, translation subtitles or voice commands are active.

### 🎙️ 19. Whisper Voice Command Calibration Wizard
* **What it does:** Lets you test voice commands safely: while calibration runs, no simulated key or client action is executed.
* **How to configure it:**
  * In **Integrations**, find the **Whisper Calibration Wizard** panel under the voice command settings.
  * Click **Start Calibration** and speak a command (e.g. *"computer, toggle visor"*).
  * The panel shows the **Detected Text**, the **Confidence Score** and the **Matched Command**.
  * Click **Stop Calibration** when done.

### 🤫 20. Whisper Mode (Stealth Comms)
* **What it does:** Limits your proximity voice to **10 meters** (applied by the client and the server) and optimizes the microphone for quiet speech.
* **How to configure it:**
  * Toggle it with the **Whisper Mode Toggle Hotkey** (default `Alt + W`) or the **Whisper Mode (Stealth Comms)** checkbox in **Voice Modulation**.
  * The client event log shows `Whisper Mode: ACTIVATED` or `Whisper Mode: DEACTIVATED`.

### 📸 21. Voice-Triggered In-Game Screenshot Capturer
* **What it does:** Captures the Star Citizen window when you speak a screenshot command (e.g. `"take screenshot"`, `"capturer ecran"`) and flashes a green border on the HUD overlay.
* **How to configure it:**
  * Enable voice commands (feature 6), hold the **Voice Command Key (PTT)**, speak the command, and release it.
  * Captures are saved as `sc_screenshot_<date>_<time>.png` in `Pictures\XuruVOIP` (your Windows Pictures folder). If that folder is unavailable or not writable, they go to `%LOCALAPPDATA%\XuruVoip\Screenshots`.

### 🎙️ 22. Visor HUD Microphone Clipping Indicator
* **What it does:** Shows a red border on the HUD overlay while your microphone clips (held for 800 ms after the last clipped sample).
* **How to configure it:** Automatic when the overlay is enabled. Lower your **Input Gain** in **Devices & Levels** if it appears.

### 📻 23. Custom Radio Squelch & Tone Generator
* **What it does:** Chooses the radio chime profile and lets you design your own chime.
* **How to configure it:** In **Comms & Acoustics**:
  * Select a **Radio Chime Profile** (Military, Industrial, Alien, Vintage or Custom).
  * Adjust **Chime Tone Frequency**, **Chime Tone Duration** and **Squelch Tail Duration**.
  * With the Custom profile, the **Custom PTT Chime Designer** sets the waveform, start/end frequency and attack/decay, with **Play Preview**.

### 🎙️ 24. Local Voice Loopback Diagnostic Mode
* **What it does:** Plays your own processed voice back in your headphones with a **200 ms delay** to test voice changers and levels.
* **How to configure it:** Check **Enable Microphone Loopback Diagnostic (200ms delay)** in **Voice Modulation**.

### 🔊 25. Noise Gate DSP
* **What it does:** Silences your microphone below a volume threshold, to avoid sending background noise.
* **How to configure it:** Check **Enable Microphone Noise Gate** in **Comms & Acoustics** and adjust the threshold (-60 dB to 0 dB, default -45 dB; higher values cut more).

### 🎙️ 26. Push-to-Talk (PTT) Latch Mode
* **What it does:** Turns push-to-talk into a toggle.
* **How to configure it:** Check **Enable Push-To-Talk Latch Mode** in **Comms & Acoustics**. Press your Proximity or Radio PTT key once to open the channel, and again to close it.

### ⌨️ Hotkey Behavior
* **Game focus:** With **Hotkeys only when Star Citizen is focused** (Settings > **Comms & Acoustics**, on by default), hotkeys such as mutes, helmet, radio cycling, calls, Whisper Mode and voice commands are ignored while another application is in the foreground. Push-to-talk always works.
* **Key repeat:** Holding a toggle key triggers it once, not in a loop.
* **Macro and joystick tools:** Keys sent by tools such as AutoHotkey, Joystick Gremlin or VoiceAttack trigger hotkeys. To ignore them, set `"AllowInjectedHotkeys": false` in `config.json`. Keys sent by XuruVOIP itself (voice commands, macros) never trigger its own hotkeys.

### 🗣️ 27. Text-To-Speech (TTS) Accessibility Relay
* **What it does:** Reads call notifications and voice subtitles aloud, locally, with Windows speech synthesis.
  * **Game chat:** no longer available since Star Citizen 4.10 (chat messages are not written to `Game.log`). The setting description in the client says so.
* **How to configure it:** Check **Enable Text-To-Speech (TTS) Accessibility Relay** in **Comms & Acoustics**.

### 🤖 28. Voice Macro Sequence Executor
* **What it does:** Runs a sequence of simulated key presses from one spoken phrase. Two built-in macros exist (`"prepare for landing"` and `"prepare for combat"`), and you can create your own.
* **How to configure it:**
  * In **Voice Macros**, click **Add Macro**, set a **Trigger Phrase**, then add steps (**Simulated Key** and **Delay (ms)**).
  * Enable voice commands, hold your **Voice Command Key (PTT)**, and speak the trigger phrase.

### 📞 29. Manufacturer-Specific Hailing Ringtone Profiles
* **What it does:** Plays a ringtone in the style of a ship manufacturer (Aegis, Anvil, Drake, Origin, RSI) for incoming calls.
* **How to configure it:** Select it in **Hailing Ringtone Profile** in **Comms & Acoustics** (default Aegis). The list works whether or not the TTS relay is enabled; the Companion App also offers the selection.

### 🎙️ 30. Interactive Audio Calibration Wizard
* **What it does:** Records 5 seconds of your microphone (input gain, Whisper Mode boost and noise gate applied) and plays it back locally through your current voice changer, as heard in proximity, on the radio or over the PA (megaphone). Nothing is transmitted while the test records.
* **How to configure it:**
  1. Connect to a server (the microphone is only open while connected).
  2. In **Devices & Levels**, under **Microphone Test**, choose **Play back as** (Proximity, Radio or PA), click **Test microphone (5 s)** and speak until the playback starts.
  3. Adjust **Input Gain**, the noise gate or the voice changer, click **Save** (gain changes apply to the microphone on save), and test again.

### 📊 31. Companion App Network Graph
* **What it does:** Plots latency, jitter, packet loss and an estimated signal strength on the **Network** tab of the Companion App.
* **How to configure it:** Open the Companion App and select **Network**, then run the network diagnostics (from that tab or from Settings > **Connection**).

### 🎙️ 32. Voice Wake-Word Engine
* **What it does:** Runs voice commands without holding a key: when your transcribed speech starts with a wake word, the rest is treated as a command.
* **How to configure it:** Check **Enable Voice Wake-Word Engine (Hands-Free Commands)** in **Comms & Acoustics** (it also requires the Whisper model). The wake words are fixed: `aegis`, `computer`, `ordinateur` and `computadora` (e.g. *"Computer, open cargo doors"*).

---

## 📱 Using the Companion App

The Companion App allows you to control XuruVOIP from your smartphone, tablet, or a browser on a second monitor.

1. **Enable it:** In Settings > **Integrations**, check **Enable Companion HTTP Server** and set a port (default: `8891`).
2. **Enable Tactical Map Mode (Optional):** Check **Enable Tactical Co-Pilot Map (MFD)** (disabled by default) to send your position to the map tab.
3. **On the same PC:** open `http://localhost:8891` in a browser.
4. **Allow your phone (optional):** By default the Companion App only accepts connections from the same PC (for example the Stream Deck plugin). To use a phone or tablet, check **Allow access from the local network (phone)** and save the settings.
5. **Connect your phone:** Click **Show QR** next to the port field and scan the QR code with your phone (connected to the same network). The QR code contains your **Access token**, which devices on the local network must present. If you click **Regenerate** next to the token, every phone has to scan the new QR code.
6. **Features & Layout:**
   * **🎛️ Controls Tab:** microphone and audio mutes, channel volumes (Proximity, Radio, Profile), helmet, acoustics options, hailing ringtone, active radio channel, voice changer, radio chime, manual G-force/exertion values, repeater beacon and PA.
   * **📺 HUD Tab:** HUD theme, position and visible elements (radar, speakers, channel).
   * **🗺️ Map Tab (MFD):** a radar centered on your position showing the players you can hear in proximity, with speaking rings, **HEADING-UP** and **NORTH-UP** orientation, and a range from 10 to 1000 meters.
   * **📡 Network Tab:** a live graph of latency, jitter, packet loss and estimated signal strength, with a button to run the network diagnostics.
   * **🌙 OLED Theme:** the **OLED** button in the header switches to a pure black theme, remembered by the browser.

---

## ❓ Troubleshooting (FAQ)

### My friends cannot hear me!
* Make sure **Input Device (Microphone)** matches your active microphone.
* If using **PTT**, make sure you are holding the correct key and that the microphone level bar lights up when you speak.
* If using **VAD**, try increasing the **VAD Sensitivity** so it triggers more easily.
* Check that you are not muted and, for proximity, that your position is tracked (see below).

### The space suit helmet mode does not toggle automatically.
* Automatic helmet detection needs `Game.log`. Verify the path in **General** (click **Auto-Detect**: it checks LIVE first, then PTU and EPTU). You can always toggle the helmet with the **Helmet Toggle Key**.

### Location stays on "Waiting for SC..." / no proximity audio
* Select **OCR Screen Scanner** as the **Position Tracking Source** (Settings > **OCR**). Existing installations are switched to OCR automatically once.
* Make sure the debug overlay (`r_DisplayInfo`) is visible on screen, and that the scan region covers it (see [Position Tracking](#-position-tracking-star-citizen-410)).
* The location goes back to the waiting text 10 seconds after you leave the game world (disconnect, quit) or join another server, unless a new position is read in the meantime.

### My hotkeys do nothing
* Hotkeys other than push-to-talk only work while Star Citizen is the active window. Uncheck **Hotkeys only when Star Citizen is focused** in Settings > **Comms & Acoustics** to use them everywhere.

### My settings were reset or my passwords are empty
* If `config.json` cannot be read, the client keeps a copy named `config.json.corrupt-<date>` next to it and starts with default settings.
* Server password, player password and the Companion token are encrypted for your Windows account (DPAPI). A `config.json` copied from another computer or account loses these values: enter the passwords again (the Companion token is regenerated).

### "Client version not supported" when connecting
* The server requires a newer version of XuruVOIP. Update the client (the app offers to open the update for you), then connect again.
* If the message says the server is outdated, the server administrator must update the server.

### My name is refused by the server
* Use 3 to 32 characters: letters, digits, `_` and `-` only (no spaces). Your Star Citizen handle usually fits these rules.

### "Server certificate changed" warning
* XuruVOIP remembers the server's security certificate the first time you connect. If it changes later, the client blocks the connection and shows the old and new fingerprints.
* Ask your server administrator whether the certificate was renewed, and compare the fingerprint they give you with the one shown. Only accept the new certificate if they match.

### The overlay is blocking my clicks in the game.
* The HUD overlay is click-through, but make sure Star Citizen is running in **Borderless Windowed** mode (not Exclusive Fullscreen) for the best results.

[^ocr]: Optical character recognition: reading text from an image, here a capture of the game screen.
[^dpapi]: Data Protection API: a Windows service that encrypts data with a key tied to the Windows user account.
[^tofu]: Trust on first use: the first certificate seen for a server is trusted and pinned; any later change is treated as a possible interception.

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
[winget]: https://learn.microsoft.com/en-us/windows/package-manager/winget/
[dotnet9]: https://dotnet.microsoft.com/download/dotnet/9.0
[dpapi]: https://learn.microsoft.com/en-us/dotnet/standard/security/how-to-use-data-protection
