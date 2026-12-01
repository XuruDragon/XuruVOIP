# XuruVoip

<p align="center">
  <a href="https://github.com/XuruDragon/XuruVOIP/actions/workflows/tests.yml">
    <img src="https://github.com/XuruDragon/XuruVOIP/actions/workflows/tests.yml/badge.svg" alt="Tests Status" />
  </a>
  <a href="https://github.com/XuruDragon/XuruVOIP/releases">
    <img src="https://img.shields.io/github/v/release/XuruDragon/XuruVOIP?color=blue&logo=github" alt="Latest Release" />
  </a>
</p>

<p align="center">
  <b>Translations:</b><br/>
  <a href="README.md">English</a> •
  <a href="readmes/README.fr.md">Français</a> •
  <a href="readmes/README.de.md">Deutsch</a> •
  <a href="readmes/README.es.md">Español</a> •
  <a href="readmes/README.pt-BR.md">Português (Brasil)</a> •
  <a href="readmes/README.pt-PT.md">Português (Portugal)</a> •
  <a href="readmes/README.ja.md">日本語</a> •
  <a href="readmes/README.zh.md">简体中文</a>
</p>

<p align="center">
  <img src="logo.png" alt="XuruVoip Logo" width="400" height="400" />
</p>

XuruVoip is a secure, spatialized **3D voice communication (VoIP) suite** designed specifically for **Star Citizen**. It consists of a Go server and a Windows (WPF) client with a built-in Companion App (local web interface), plus an Elgato Stream Deck plugin.

### 🎯 Project Goal
The goal of XuruVoip is to provide Star Citizen gaming events, roleplay organizations, and tactical squads with an **unprecedented level of audio immersion and operational convenience**. The client reads your position from the game's debug overlay on screen (OCR[^ocr]) and confirms your session, helmet and quantum events from `Game.log`. XuruVoip then shapes player voices in 3D space, simulates planetary and vacuum atmospheres, and routes ship and tactical communications automatically.

---

### 🗺️ Navigation Directory

| Section | Description |
| :--- | :--- |
| [📖 Detailed Features Guide](doc/functionnalities.md) | Technical and user explanation of the 40 implemented functionalities. |
| [📖 Non-Technical User Guides](#-non-technical-user-guides) | Step-by-step guides for the Client, the Server and the Stream Deck, and the protocol reference. |
| [🔄 Compatibility & Upgrading](#-compatibility-and-upgrading-from-100-rc1) | What changes when upgrading from 1.0.0-RC1. |
| [📸 Screenshots & UI](#-screenshots--ui) | Client screens, admin portal, and settings. |
| [🗂️ Project Structure](#️-project-structure) | Repository layout and folder breakdown. |
| [⚙️ System Architecture](#️-system-architecture) | How the client, the server and the external devices communicate. |
| [💡 Core Features Overview](#-core-features-overview) | Summary of the 40 spatial, radio and integration features. |
| [🛠️ Installing the Client](#️-installing-the-client) | winget, MSI and portable ZIP installation. |
| [🖥️ XuruVoip Server (Go)](#️-xuruvoip-server-go) | Server quick start, ports and links to the hosting guide. |
| [📱 Companion App & Stream Deck](#-companion-app--stream-deck-integration) | Phone dashboard and Stream Deck plugin. |

---

## 📖 Non-Technical User Guides

If you do not have a background in computer science, these guides explain everything step by step:

* 📖 **[Detailed Features Guide](doc/functionnalities.md)**: How each feature works, how to use it, and why it is useful.
* 🎮 **[Client User Guide](doc/client_guide.md)**: Installing the client, position tracking on Star Citizen 4.10, audio devices, push-to-talk, settings tabs, Companion App and troubleshooting.
* 🖥️ **[Server Configuration Guide](doc/server_guide.md)**: Hosting a server, firewall ports, Linux and Windows services, the `.env` settings file, the Discord Voice Bridge and the admin portal.
* 🎛️ **[Stream Deck Plugin Guide](doc/streamdeck_guide.md)**: Installing the plugin, the 32 actions and the ready-made profiles.
* 🔌 **[Network Protocol](doc/protocol.md)**: Wire format between client and server (position WebSocket, UDP audio packets, version negotiation, certificate trust) and the local Companion API.

---

## 🔄 Compatibility and Upgrading from 1.0.0-RC1

Version 1.0.0-RC2 and later use **network protocol v2**, which is not compatible with 1.0.0-RC1:

* **Update the server, every client and the Stream Deck plugin together.** A server rejects clients with another protocol version (`unsupported_version`), and a client reports `server_outdated` when the server is older. The RC1 Stream Deck plugin is refused by newer clients.
* **Pre-releases are not on winget.** Install 1.0.0-RC2 and other pre-releases from the [releases page][releases] (MSI or ZIP).
* **Client settings are migrated automatically:** passwords and the Companion token are encrypted with Windows DPAPI[^dpapi], the position source is switched once to OCR (Star Citizen 4.10 no longer writes coordinates to `Game.log`), and phones must re-enable local network access and scan the new QR code.
* **Server data is kept** (`.env`, database, certificate, recordings). The Linux service now runs as a dedicated user with its data in `/var/lib/xuruvoip`, and audio uses UDP `8889` (TCP `8889` is no longer used).
* **Player names** must be 3 to 32 characters: letters, digits, `_` and `-`.

Details: [Client Guide](doc/client_guide.md#-compatibility-and-upgrading-from-100-rc1), [Server Guide](doc/server_guide.md#-compatibility-and-upgrading-from-100-rc1), [Stream Deck Guide](doc/streamdeck_guide.md#-compatibility-and-upgrading-from-100-rc1).

---

## 📸 Screenshots & UI

The client screenshots were taken with an earlier version: the current settings window has ten tabs (see the [Client Guide](doc/client_guide.md#️-settings-window-overview)) and uses the OCR position source by default.

<details>
<summary>📸 Click to view screenshots</summary>

### 1. Main Client Window
![Main Client Window](/screenshots/main.png)

### 2. Audio Settings Tab (3D Spatial Audio Control)
![Audio Settings Tab](/screenshots/audio.png)

### 3. General Settings Tab (Language & Game.log Selection)
![General Settings Tab](/screenshots/general.png)

### 4. Connection Settings Tab
![Connection Settings Tab](/screenshots/connection.png)

### 5. Hotkeys Settings Tab
![Hotkeys Settings Tab](/screenshots/hotkeys.png)

### 6. Overlay Settings Tab (Vulkan & DirectX HUD)
![Overlay Settings Tab](/screenshots/overlay.png)

### 7. OCR Settings Tab (Position Source; shown with the Game.log reader, which only works up to Star Citizen 4.9)
![OCR Settings Tab](/screenshots/ocr.png)

### 8. Admin Web Portal Login Page
![Admin Web Portal Login Page](/screenshots/admin_login.png)

### 9. Admin Web Portal Dashboard
![Admin Web Portal Dashboard](/screenshots/admin_dashboard.png)

### 10. Admin Web Portal Players
![Admin Web Portal Players](/screenshots/admin_players_list.png)

### 11. Admin Web Portal Admin List
![Admin Web Portal Admin List](/screenshots/admin_admin_list.png)

### 12. Admin Web Portal Ban List
![Admin Web Portal Ban List](/screenshots/admin_ban_list.png)

</details>

---

## 🗂️ Project Structure

- **/server**: Go server. `voip/core` (state, proximity rule, configuration, security), `voip/position` (secure WebSocket for positions), `voip/audio` (UDP audio relay, Discord bridge, recordings), `voip/admin` (admin portal; its pages in `voip/admin/web` are embedded with `go:embed`). `xuruvoip.service` is the hardened systemd unit.
- **/client**: Windows WPF client (.NET 9). `Composition/AppComposition.cs` is the composition root that builds the services and controllers; `Controllers/` holds position tracking, hotkeys, hails, radio and remote player state; `Services/` holds audio, OCR, networking, Companion server and other services; `Resources/Companion/dashboard.html` is the Companion dashboard, embedded in the executable.
- **/streamdeck**: Stream Deck plugin (TypeScript) and the profile generator.
- **/doc**: User guides and the protocol reference.

---

## ⚙️ System Architecture

The client sends positions over a secure WebSocket and voice over UDP. The Stream Deck plugin and the phone dashboard only talk to the client's local HTTP server.

```mermaid
graph TB
    subgraph GAME ["Star Citizen (same PC)"]
        OVL["Debug overlay r_DisplayInfo"]
        LOG["Game.log"]
    end

    subgraph CLIENT ["XuruVoip WPF Client"]
        direction TB
        subgraph POS ["Position tracking"]
            OCR["Tesseract OCR, multi-pass"]
            GLC["Game.log confirmation: shard, leaving the game, helmet, quantum arrival"]
            QT["Quantum travel detector"]
            PTC["Position tracking controller"]
        end
        subgraph CAP ["Capture"]
            MIC["Microphone"] --> VAD["PTT or WebRTC VAD with hangover"]
            VAD --> FX["Noise gate, voice changer, helmet and whisper filters"]
            FX --> ENC["Opus encoder"]
        end
        subgraph PLAY ["Playback"]
            JB["Jitter buffer and Opus decoder"] --> DSP["Radio, occlusion, reverb, PA and intercom effects"]
            DSP --> SPA["3D panning or HRTF, distance attenuation"]
            SPA --> MIX["Mixer and limiter"]
            MIX --> OUT["Output device"]
        end
        HUD["HUD overlay: radar, captions, Whisper speech-to-text"]
        COMP["Companion HTTP server, 127.0.0.1:8891"]
        TEL["UDP telemetry, 127.0.0.1:8895"]
        WS["Position WebSocket client"]
        UDP["Audio UDP client"]
    end

    subgraph SERVER ["XuruVoip Go Server"]
        HUB["Position hub: authentication, proximity rule, hails, intercoms"]
        AUD["UDP audio relay"]
        DB["SQLite database"]
        ADM["Admin web portal /admin"]
        DBR["Discord voice bridge"]
    end

    OVL -->|screen capture| OCR
    LOG -->|log tail| GLC
    OCR --> PTC
    OCR --> QT
    GLC --> PTC
    GLC --> QT
    PTC --> WS
    ENC --> UDP
    UDP --> JB
    JB -.-> HUD
    WS <-->|"wss, TCP 8888"| HUB
    UDP <-->|"UDP 8889"| AUD
    HUB --- AUD
    HUB --- DB
    ADM --- HUB
    DBR <--> AUD
    DISC["Discord voice channel"] <--> DBR
    SD["Stream Deck plugin"] -->|"HTTP polling every second"| COMP
    PHONE["Phone browser"] -->|"HTTP with access token, opt-in"| COMP
    BROWSER["Administrator browser"] -->|"HTTPS, TCP 8888"| ADM
    TEL --> SIM["Sim-pit hardware"]
```

* **Position source:** OCR of the `r_DisplayInfo` overlay is the only position source on Star Citizen 4.10. `Game.log` confirms the session (shard, leaving the game world) and provides helmet and quantum arrival events; the Game.log position reader only works up to Star Citizen 4.9.
* **Proximity rule:** the server compares players on the same shard, in the same zone or in the same planet/system frame ([protocol reference](doc/protocol.md#proximity-rule)). The radar, the Companion map and call targets use the same rule.
* **Client internals:** `AppComposition` creates every service and controller with constructor injection; the main view model keeps the UI state and delegates to the controllers.

---

## 💡 Core Features Overview

The [Detailed Features Guide](doc/functionnalities.md) describes each feature; the [Client Guide](doc/client_guide.md) explains where to enable it.

### 1. Real-Time 3D Spatial Audio
* **Dynamic Stereo Panning:** Projects remote speaker coordinates onto the listener's Forward and Right direction vectors to calculate left/right panning using a constant-power formula.
* **Front-Back Ambiguity Resolution:** Attenuates audio volume by 25% if a speaker is standing behind the listener.
* **Distance Roll-Off:** Fades out proximity voices linearly with distance (to zero at 50 meters, or 10 meters in Whisper Mode).
* **Zone Hierarchy & Shards:** Players in neighbouring zones of the same planet or system are compared in that shared frame; players on different game server shards are never in proximity.

### 2. Location-Aware Acoustics & Ship/Bunker Occlusion
* **Deck and Wall Occlusion:** If players are on different decks (e.g. Carrack, Hercules) or rooms (e.g. Bunkers), low-pass filtering (cutoff frequencies from 300Hz to 900Hz) and volume dampening are applied.
* **Environmental Reverb:** Uses keywords in the zone name to apply reverb settings for **Caves**, **Bunkers**, and **Hangars**.

### 3. Helmet & EVA Atmospheric Simulation
* **EVA Muting:** The server stops relaying proximity voice for players whose zone is detected as open space, forcing players to use radio channels.
* **Visor Respirator Overlay:** Simulates air pressure when the visor is down: a low-frequency breathing sound and a dual-frequency (50Hz + 100Hz) suit fan hum are added to the microphone feed.
* **Auto Visor Synchronization:** Reads the helmet lines of `Game.log` (still written by Star Citizen 4.10) to detect when a helmet is equipped or removed. An **Auto-Detect** button in General settings finds your Star Citizen `Game.log` (LIVE, then PTU and EPTU).

### 4. Sci-Fi Voice Changer & Suit Modulators
* **Real-Time DSP Filters:** Time-domain pitch shifting, flanging, ring modulation, soft-tanh saturation, and bitcrushing.
* **Atmospheric Presets:** Preset voice profiles **Alien**, **Cyborg**, **Robotic**, or **Pitch Shift** (0.5x to 2.0x).
* **Custom Modulator Sliders:** Fine-tune pitch, ring mod frequency/mix, flanger depth/rate/feedback, and bitcrush settings.

### 5. Immersive Radio Degradation & Chimes
* **Bandpass Filtering:** Models radio filters with low/high cutoffs on radio channels or when suit visors are down.
* **Radio Signal Degradation:** Narrows the band and blends in static noise as the distance approaches the radio range limit.
* **Acoustic Radio Chimes:** Plays key-down and key-up chimes when transmitting on radio channels, with four profiles (Military, Industrial, Alien, Vintage) and a custom designer.
* **Planetary Distance-Based Radio Delay:** Simulates signal propagation delay ($\approx 3.3\text{ ms}$ per kilometer, up to 3000ms).
* **Custom PTT Chimes:** Uses your own WAV/MP3 files (`radio_key_down` and `radio_key_up`) from the `Resources/` folder.

### 6. Automatic Ship Intercom System
* **Vehicle Intercom Channels:** Boarding a vehicle automatically subscribes players to a dynamic `Intercom_<ContainerID>` radio channel.
* **Pilot Priority Ducking:** When a player in a cockpit or driver seat transmits on the intercom, other proximity audio is ducked by 85%.
* **Dynamic Intercom Degradation:** Intercom channels degrade with the vehicle status (disabled by default, each sub-effect can be toggled):
  * **Shield Hits:** Static bursts and crackles (2.5 seconds).
  * **Critical Power:** Low-voltage hum, soft-clipping distortion, and lower pitch.
  * **Quantum Travel:** Comb-filter flanger/phaser sweep and high-frequency whine.
  * *Star Citizen 4.10: quantum travel starts when the OCR speed in the planet or star system frame exceeds 5,000 km/s on two consecutive captures, and ends on the Game.log `Quantum Drive Arrived` line (fallbacks: speed back below 1,000 km/s, 10-minute timeout, leaving the game world). The shield hit and critical power log patterns are not verified on Star Citizen 4.10.*
* **Cleanup Cooldown:** The server deletes an intercom channel 5 minutes after the last player leaves the ship.

### 7. Vulkan-Compatible HUD Overlay & 2D Tactical Radar
* **Win32 Click-Through Overlay:** A borderless HUD overlay showing VoIP connections, channels, and speaking states (Star Citizen in borderless windowed mode).
* **Interactive HUD Customizer:** Theme (Aegis, Anvil, Drake, RSI, Origin), position, and visible components (mini-radar, speakers list, connection header) from the settings or the Companion App.
* **Intercom Status Indicator:** Shows `⚡ INTERCOM: STATIC BURST`, `⚡ INTERCOM: POWER LOSS` or `⚡ INTERCOM: QUANTUM WAVE` while an intercom effect is active.
* **Tactical Mini-Radar:** A heading-aligned radar showing the players you can hear in proximity, with pulsating rings around speakers.
* **3D Elevation Indicators:** Shows vertical direction arrows and height deltas (e.g. `Bob (▲ 12m)`) when the vertical separation is 2 meters or more.
* **Speech-to-Text Subtitles:** Transcribes incoming audio to HUD subtitles with an offline Whisper model (`ggml-tiny.bin`).

### 8. Hands-Free PTT Voice Commands
* **Push to Command:** Holding the Voice Command key suppresses your outgoing voice and records the command; on release it is transcribed locally with the Whisper model.
* **Supported Commands:** Visor/helmet, microphone mutes, radio channel selection, voice changer presets, 34 simulated ship controls, screenshot and voice macros. The full list is in the [Voice Commands Reference](doc/functionnalities.md#voice-commands-reference).
* **Multi-Language Keyword Matching:** English, French, German, Spanish, Portuguese, Japanese, and Chinese.
* **Confidence Threshold Filter:** A slider filters out low-confidence matches.
* *Disabled by default; enabling it downloads the offline Whisper model (about 75 MB), checked by size and SHA-256 before use.*

### 9. Companion App & REST API
* **Local HTTP Web Server:** Serves the dashboard on a configurable port (default `8891`, disabled by default), on `127.0.0.1` only unless local network access is enabled.
* **Phone Access:** Opt-in; devices on the local network must present the installation access token, included in the QR code shown by the client.
* **Dashboard:** Controls, HUD, Map and Network tabs, to toggle mutes, channels, helmet, voice changer and more from a phone or a second screen.
* **REST API:** `GET /api/status` and `POST /api/action`, with the `X-XuruVoip-Client` header on every request ([Companion API](doc/protocol.md#4-companion-api-local-http)).

### 10. Stream Deck Plugin
* **Stream Deck Action Pack:** 32 actions (28 keys and 4 Stream Deck + dials) for microphone and audio mutes, helmet, radio channels, PA, hails, toggles and telemetry.
* **Dynamic Key Icons:** The plugin polls the client's local Companion HTTP API every second and updates the key states; it runs on the same PC and needs no access token.
* **Live Frequency Title:** Displays the active radio channel name on the key.

### 11. Discord Voice Bridge
* **Bidirectional Audio Relay:** Relays communications between one server radio channel and one Discord voice channel.
* **Nicknames Mapping:** Shows Discord speakers in game with their Discord server nickname.
* **Dynamic Frequency Tracking:** Optionally follows the active channel of a configured leader or of players with the Command/Leader profile.

### 12. Security, Log Rotation, and Admin Canvas Radar
* **Server Hardening:** Rate limits, login lockout, player limit, per-connection write queues, crash recovery, input validation, and admin sessions that expire after 2 hours and are revoked when an administrator is deleted or changes password.
* **Trusted Connections:** TLS with certificate pinning on first use[^tofu] in the client, and version negotiation before authentication.
* **Daily Log Rotation:** Startup log archiver retaining only the 5 most recent logs.
* **Admin Dashboard:** Real-time web admin panel with an interactive 2D radar map (zoom, pan, player trails).

### 13. G-Force & Physical Exertion Voice Distortion
* **Unavailable since Star Citizen 4.10:** `Game.log` no longer contains G-force or stamina values, so the setting is greyed out in the client. The effect itself is kept and still reacts to the manual values of the Companion App and the Stream Deck dial.
* **Tremolo & Pitch Shifting:** Under high G-forces, outgoing audio is modulated with a tremolo (4-10Hz, up to 40% depth) and pitched down (1.0 down to 0.85).
* **Heavy Breathing Overlay:** Overlays panting/breathing noise that follows the exertion level.

### 14. Tactical Radio Relay & Multi-Hop Repeater Beacons
* **Multi-Hop Signal Routing:** Players can toggle "Beacon Mode" to act as a radio repeater. If two players are out of direct radio range (beyond 1500m), the receiving client runs Dijkstra's shortest-path algorithm over the active repeaters.
* **Worst-Hop Quality Degradation:** A routed transmission (up to 8000m) is degraded according to its worst hop instead of the straight-line distance.
* **Dynamic State:** Repeater states are synchronized through the server's position WebSocket.

### 15. Ship Public Address (PA) Broadcast System
* **Ship-Wide Audio Broadcast:** Broadcasts voice announcements to all crew members in the same vehicle (`ContainerID`) and on the same shard.
* **PA DSP & Klaxon Chime:** PA transmissions bypass local proximity and radio mutes, play centered, start with a sci-fi chime, and use a megaphone filter with ship reverb.

### 16. External Hardware Telemetry (Sim-Pit UDP Sync)
* **Real-Time UDP Sync:** When enabled, the client broadcasts its VoIP and helmet states as JSON to `127.0.0.1:8895` (port configurable) every 100ms.
* **Telemetry Payload:** Includes transmission states (`IsTransmittingProximity`, `IsTransmittingRadio`), receiving states (`IsReceivingProximity`, `IsReceivingRadio`), visor state (`HelmetVisorDown`), active channel, and current zone.
* **Hardware Integration Ready:** For Arduino LEDs, sim-pit indicators and other custom hardware.

### 17. Planetary Atmosphere Density Simulation
* **Volume Range Scaling:** Proximity ranges are scaled by planetary atmosphere density (e.g. 3.5x faster decay on Cellin, 0.75x slower decay on Crusader), based on the zone name.
* **Thin Gas Muffling:** Outdoors on thin-atmosphere moons, voices are muffled with a low-pass filter (e.g. 800Hz on Cellin).
* **Interior Pressurization Bypasses:** Bypassed inside ship cabins, facilities, and stations. Disabled by default.

### 18. Post-Op Voice Recorder & AAR Portal
* **Zero-Overhead Ogg/Opus Container:** Saves Opus packets directly into browser-playable `.ogg` files, without server-side transcoding.
* **Admin-Targeted Recording:** Records only the proximity, radio channel, or profile targets enabled from the admin portal (requires `XURUVOIP_ENABLE_AAR_RECORDING=1`).
* **Canvas Activity Timeline:** Shows transmission periods on a timeline; admins can play back or delete clips.

### 19. Ship-to-Ship Hailing & Calling System
* **Private Calls:** Direct private calls between players within 5,000m (same shard, same zone or same planet/system frame).
* **Hands-Free Call Streaming:** Voice is sent automatically during calls, without push-to-talk.
* **Dialing Chimes:** Synthesized dial tone, ringing, connection, and disconnection chimes.

### 20. Visor HUD Real-Time Translation Subtitles
* **Dynamic Phrase Translator:** Translates common military/flight phrases of incoming voices between 7 languages.
* **HUD Subtitle Prefixing:** Displays translated text on the HUD, prefixed with `[FROM -> TO]`.
* **On-Demand Whisper Loader:** Downloads the Whisper model in the background if needed.

### 21. Binaural HRTF Spatial Audio
* **Physical Ear Simulation:** Simulates head shadow effects using ITD (Interaural Time Difference) and ILD (Interaural Level Difference) low-pass attenuation.
* **Stereo Compatibility:** 3D audio cues over standard stereo headphones.

### 22. Visor HUD 3D Spectrogram
* **FFT Telemetry Overlay:** Computes real-time 64-point FFTs on incoming voices.
* **Dynamic HUD Visualization:** Shows 8 spectral bands next to active speakers on the HUD.

### 23. Voice-Activated Ship Controls
* **Speech-to-Keybind Translation:** Matches voice commands (e.g. "open doors") against dictionaries in 7 languages.
* **Direct Keystrokes:** Simulates key presses with the Win32 `keybd_event` API (held for 50ms, with modifiers), using the keys set in the Hotkeys tab.

### 24. Server-Side AAR 3D Playback
* **Coordinates Logging:** The server logs player coordinates and zones to a `<session_id>_positions.jsonl` file every 500ms during recording.
* **Synchronized WebGL 3D Replay:** Shows the 3D path and speaking pulses on an interactive Three.js view, synchronized with the recorded audio.

### 25. In-App Speech Caption Logs Viewer
* **Captions Tab:** The main window console has a **SPEECH CAPTIONS** tab next to the system console.
* **Captions History:** Lists up to 30 past captions and voice commands with timestamps and sender.

### 26. Whisper Voice Command Calibration Wizard
* **Suppressed Simulation:** While calibration runs, simulated keystrokes and client actions are blocked, so commands can be tested safely.
* **Real-Time Matches:** Displays the transcribed text, confidence score, and matched command in the settings window.

### 27. Whisper Mode (Stealth Comms) with 10m Proximity Limit
* **10m Proximity Range:** Limits the proximity range to **10.0m** on both client and server.
* **Optimized Whisper DSP:** Switches the VAD to its high-quality mode, boosts capture gain by **+6dB (2.0x)**, and applies a **400Hz high-pass filter**.
* **Toggle:** Global hotkey **Alt + W** (configurable), the settings, the Companion App or the Stream Deck; the event log confirms the change.

### 28. Voice-Triggered In-Game Screenshot Capturer
* **Hands-Free Screenshot Command:** Recognizes localized screenshot commands (e.g. English `"take screenshot"`, French `"capturer ecran"`).
* **Active Client Capture:** Captures the Star Citizen window with GDI+ `CopyFromScreen`.
* **Saving & HUD Flash:** Saves PNG files (`sc_screenshot_*.png`) in `Pictures\XuruVOIP` (fallback `%LOCALAPPDATA%\XuruVoip\Screenshots`) and flashes a green border on the HUD overlay.

### 29. Visor HUD Microphone Clipping Indicator
* **Real-Time Overgain Check:** Examines captured samples before clamping.
* **800ms Hold:** Stays active for 800ms after a sample reaches the 16-bit limits.
* **HUD Overlay Alert:** Shows a red border around the HUD overlay while active (and `CLIP!` on the Stream Deck voice command key).

### 30. Custom Radio Squelch & Tone Generator
* **Chime Profiles:** Military, Industrial, Alien, Vintage and Custom radio chime profiles.
* **Synthesized Parameters:** Sliders for tone frequency, tone duration and squelch duration, plus a custom chime designer (waveform, frequency sweep, attack/decay).

### 31. Local Voice Loopback Diagnostic Mode
* **Latency Testing Mode:** Routes your processed microphone audio back to your headphones.
* **200ms Delay:** Plays it back with a 200ms delay to simulate network latency and avoid feedback.

### 32. Companion App OLED High-Contrast Theme
* **Absolute Black Mode:** Switches the companion dashboard to a flat black theme (`#000000`).
* **Theme State Memory:** Saves the choice in browser `localStorage`.

### 33. Noise Gate DSP
* **RMS Threshold Gating:** Silences captured audio frames below a configurable threshold (default -45 dB) before transmission.

### 34. Push-to-Talk (PTT) Latch Mode
* **Toggle Voice Transmit:** A PTT key press opens transmission until the same key is pressed again.

### 35. Text-To-Speech (TTS) Accessibility Relay
* **Local Speech Synthesizer:** Reads subtitles and call announcements aloud, locally, with Windows speech synthesis.
* **Game chat:** no longer available since Star Citizen 4.10 (chat messages are not written to Game.log).

### 36. Voice Macro Sequence Executor
* **Visual Macro Builder:** A settings tab to create macros, record simulated keys, reorder steps, and set step delays. Two built-in macros: "prepare for landing" and "prepare for combat".

### 37. Manufacturer-Specific Hailing Ringtone Profiles
* **Corporate Audioscapes:** Synthesized hailing ringtones in the style of Aegis, Anvil, Drake, Origin and RSI.

### 38. Interactive Audio Calibration Wizard
* **5-Second Microphone Test:** In **Devices & Levels**, **Test microphone (5 s)** records your microphone (gain and noise gate applied, nothing transmitted) and plays it back locally through your voice changer, as proximity, radio or PA. Requires a server connection.

### 39. Companion App Network Graph
* **Network Diagnostics:** Plots latency, jitter, packet loss and an estimated signal strength from the last diagnostics run, with a button to start a new run.

### 40. Voice Wake-Word Engine
* **Hands-Free Activation:** Runs a voice command when your transcribed speech starts with a wake word (`aegis`, `computer`, `ordinateur` or `computadora`).

---

## 🛠️ Installing the Client

Requirements: Windows 10 or 11 (x64). The [Client Guide](doc/client_guide.md#-installing-the-client) has the detailed steps, including how to unblock the unsigned files.

* **winget (final releases only):** `winget install XuruDragon.XuruVOIPClient`
* **MSI installer:** `XuruVoipClient-win-x64.msi` from the [releases page][releases].
* **Portable ZIP:** `XuruVoipClient-win-x64.zip` from the [releases page][releases].
* **From source:** install the .NET 9 SDK, then run `dotnet run` in the `client` folder.

Pre-releases (for example 1.0.0-RC2) are only available as MSI and ZIP. Every release ships a `SHA256SUMS` file and a build provenance attestation.

After installing, open **Settings**: the [Settings Window Overview](doc/client_guide.md#️-settings-window-overview) lists the ten tabs, and [Position Tracking](doc/client_guide.md#-position-tracking-star-citizen-410) explains the OCR setup required on Star Citizen 4.10.

---

## 🖥️ XuruVoip Server (Go)

The server coordinates player positions, authenticates players, and routes audio packets based on distance, shards, zones and radio channels.

### Key Features

* **Server-Side Proximity Control:** Relays proximity audio only to players within range (50m, or 10m in Whisper Mode) on the same shard and in the same zone or planet/system frame.
* **Spatial Configuration:** `XURUVOIP_SPATIAL_AUDIO` decides whether speaker positions or only distances are sent to clients.
* **Multi-Channel Radio Routing:** Players listen to several radio channels while transmitting on their active channel.
* **Audio Profile System:** Assigns audio profiles to players.
* **SQLite Persistence:** Stores accounts, channels, profiles and bans across restarts.
* **Anti-Bypass Security:** Bans by username, IP, and hardware fingerprint (HWID/MachineGuid).
* **Web Administration Portal:** HTTPS portal with live dashboard, logs, channel/profile management, bans, a 2D radar map and AAR recordings.
* **Startup Log Rotation:** Rotates `xuruvoip.log` to `xuruvoip.YYYY-MM-DD.log` at startup when it contains entries from a previous day, keeping the 5 most recent files.

### Quick Start

1. Download `xuruvoip-server-windows-x64.exe` or `xuruvoip-server-linux-x64` from the [releases page][releases] (check it with `SHA256SUMS`).
2. Run it once: it creates the `.env` settings file, the database and a self-signed TLS certificate, and prints the main admin account and the certificate fingerprint.
3. Open the ports: TCP `8888` (positions and admin portal), UDP `8888` (network diagnostics) and UDP `8889` (audio).
4. Give players your address, the port and the server password (`XURUVOIP_SERVER_PASSWORD` in `.env`, unless the server is public).
5. Open the admin portal at `https://<server>:8888/admin`.

The [Server Configuration Guide](doc/server_guide.md) covers:
* [Running as a Linux service (systemd)](doc/server_guide.md#running-as-a-linux-service-systemd) with the hardened unit `server/xuruvoip.service` (dedicated `xuruvoip` user, data in `/var/lib/xuruvoip`), and [as a Windows service (NSSM)](doc/server_guide.md#running-as-a-windows-service-nssm).
* [The `.env` settings file](doc/server_guide.md#️-step-2-customizing-settings-the-env-file) with every key and its default value.
* [The Discord Voice Bridge](doc/server_guide.md#️-step-3-setting-up-the-discord-voice-bridge) setup.
* [Building from source](doc/server_guide.md#building-from-source) (Go 1.26).

Release versions follow the Git tag (`vX.Y.Z` or `vX.Y.Z-PRE`, [Semantic Versioning][semver]).

---

## 📱 Companion App & Stream Deck Integration

XuruVOIP includes a built-in Companion App web service and an official Stream Deck plugin to monitor and trigger voice actions from secondary devices or physical keys.

### 1. Companion App
1. In the client, open **Settings** > **Integrations** and check **Enable Companion HTTP Server** (default port `8891`). Optionally check **Enable Tactical Co-Pilot Map (MFD)** for the map tab.
2. On the same PC, open `http://localhost:8891`.
3. For a phone or tablet, check **Allow access from the local network (phone)**, click **Show QR** and scan the QR code. It contains the access token that network devices must present.

See [Using the Companion App](doc/client_guide.md#-using-the-companion-app) for the dashboard tabs.

### 2. Stream Deck Plugin
1. Download `com.xurudragon.xuruvoip.streamDeckPlugin` from the [releases page][releases] and double-click it (Stream Deck software 7.4 or later).
2. Enable the Companion HTTP server in the client (step 1 above). The plugin runs on the same PC and needs no token.
3. Drag actions from the **XuruVOIP** category onto your keys, and set the **Companion Port** in the Property Inspector if you changed it.

Ready-made profiles for the Mini, Classic, XL, + and + XL are released as `XuruVOIP_<device>_<layout>.streamDeckProfile`. The [Stream Deck Plugin Guide](doc/streamdeck_guide.md) lists the 32 actions and the profile layouts.

---

## 👥 Credits

Developed by **[@XuruDragon](https://github.com/XuruDragon)**.

[^ocr]: Optical character recognition: reading text from an image, here a capture of the game screen.
[^dpapi]: Data Protection API: a Windows service that encrypts data with a key tied to the Windows user account.
[^tofu]: Trust on first use: the first certificate seen for a server is trusted and pinned; any later change is treated as a possible interception.

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
[semver]: https://semver.org/
