# 🎛️ XuruVOIP Stream Deck Plugin User Guide

Welcome to the **XuruVOIP Stream Deck Plugin Guide**! This guide is written to help you set up physical buttons on your Elgato Stream Deck device to control your voice settings and telemetry feeds while playing Star Citizen.

Go back to the [README](../README.md). Related guide: [Client User Guide](client_guide.md).

---

## 🌟 What is the Stream Deck Plugin?

The **XuruVOIP Stream Deck Plugin** links your physical Elgato Stream Deck hardware to the XuruVOIP Client running on the same PC. Once set up, you can touch a physical button on your desk to:
1. Mute or unmute your microphone.
2. Mute or unmute other players' voices.
3. Open or close your space suit helmet visor.
4. Broadcast to the ship's Public Address (PA) system.
5. Toggle Radio Repeater / Beacon relay modes.
6. Send voice command text to the client (e.g., "open hangar", "request landing").
7. Monitor the ship intercom degradation status and cycle simulation states.
8. Read your current zone and X, Y, Z coordinates on a key display.

**How it works:** the plugin polls the client's local Companion HTTP API every second (`GET /api/status`) and sends each key press as a `POST /api/action` request (see the [Companion API](protocol.md#4-companion-api-local-http)). Nothing goes through the voice server.

**Requirements:** Windows 10 or later, Stream Deck software 7.4 or later (the plugin runs on the Node.js 24 runtime provided by the Stream Deck software), and the XuruVOIP client from the same release.

---

## 🔄 Compatibility and Upgrading from 1.0.0-RC1

* Install the plugin from the same release as your client. Since 1.0.0-RC2 the client's local API refuses requests without the `X-XuruVoip-Client` header, which the RC1 plugin does not send, so an RC2+ client refuses its requests (HTTP `401`).
* The plugin runs on the same PC as the client, so it never needs the Companion **Access token** nor the **Allow access from the local network** option.

---

## 🚀 Step 1: Installing the Plugin

1. **Download the Plugin:**
   * Download `com.xurudragon.xuruvoip.streamDeckPlugin` from the [releases page][releases].
2. **Install:**
   * Double-click the downloaded file.
   * The Stream Deck software opens and asks if you want to install it. Click **Install**.
3. **Verify:**
   * In the Stream Deck app, look at the list of actions on the right side.
   * Scroll down until you see a category named **XuruVOIP** containing 32 actions.

---

## 🔌 Step 2: Connecting to your XuruVOIP Client

The plugin talks to your voice client through the client's local Companion HTTP server. Enable it in the client:

1. Open your **XuruVOIP Client**.
2. Click the **Settings** gear icon.
3. In the **Integrations** tab, check **Enable Companion HTTP Server**.
4. Check the port number (default is `8891`).
5. Click **Save & Close** to apply.

---

## ⚙️ Step 3: Dragging Actions & Configuration

1. **Drag and Drop:**
   * Select any action from the **XuruVOIP** list on the right.
   * Drag it onto one of the empty squares representing your Stream Deck buttons (dial actions go on the dials of a Stream Deck + or + XL).
2. **Configure (Property Inspector):**
   * Click on the button you just placed to highlight it.
   * Look at the **Property Inspector** panel at the bottom of the Stream Deck window.
   * Configure the parameters:
     * **Companion Port:** Enter the port matching your client settings (default is **`8891`**, accepted values 1 to 65535).
     * **Voice Command** *(Voice Command Macro action only)*: Enter the text command to send (e.g., `open visor`, `request landing`). The text goes through the same matcher as spoken commands, so it only acts if it matches a known voice command or one of your **Voice Macros** trigger phrases. A key with an empty command shows an alert and sends nothing.

---

## 🎮 Available Actions & Visual Feedback

The plugin features dynamic icons and text that change in real-time based on the client state. Below is the list of all 32 actions (28 keys and 4 dials) and their icon states. Action names are those shown in the Stream Deck app.

### 🎤 Microphone Mute & Range Keys
Controls microphone mute status and range for various communication levels.

| Action | UUID | Icon (Unmuted / On) | Icon (Muted / Off) | Visual Feedback & Use |
| :--- | :--- | :---: | :---: | :--- |
| **Proximity Mute** | `com.xurudragon.xuruvoip.action.proximity-mute` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/proximity_unmuted.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/proximity_mute.svg" width="32" height="32" /> | Toggle local proximity mic. |
| **Radio Mute** | `com.xurudragon.xuruvoip.action.radio-mute` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/radio_unmuted.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/radio_mute.svg" width="32" height="32" /> | Toggle radio mic. |
| **Profile Mute** | `com.xurudragon.xuruvoip.action.profile-mute` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/profile_unmuted.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/profile_mute.svg" width="32" height="32" /> | Toggle profile mic. |
| **Toggle Whisper Mode** | `com.xurudragon.xuruvoip.action.toggle-whisper` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/whisper_on.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/whisper_off.svg" width="32" height="32" /> | Toggle stealth whisper mode (10 m proximity limit). |

### 🔊 Audio Playback Mute Keys
Controls whether you hear audio from specific communication channels.

| Action | UUID | Icon (Active) | Icon (Muted) | Visual Feedback & Use |
| :--- | :--- | :---: | :---: | :--- |
| **Audio Proximity Mute** | `com.xurudragon.xuruvoip.action.audio-proximity-mute` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/audio_proximity_unmuted.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/audio_proximity_mute.svg" width="32" height="32" /> | Toggle hearing proximity voices. |
| **Audio Radio Mute** | `com.xurudragon.xuruvoip.action.audio-radio-mute` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/audio_radio_unmuted.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/audio_radio_mute.svg" width="32" height="32" /> | Toggle hearing radio voices. |
| **Audio Profile Mute** | `com.xurudragon.xuruvoip.action.audio-profile-mute` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/audio_profile_unmuted.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/audio_profile_mute.svg" width="32" height="32" /> | Toggle hearing profile voices. |

### 🪖 Helmet Visor Toggle
Controls space suit helmet visor state.

| Action | UUID | Icon (Open) | Icon (Closed) | Visual Feedback & Use |
| :--- | :--- | :---: | :---: | :--- |
| **Toggle Helmet** | `com.xurudragon.xuruvoip.action.toggle-helmet` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/helmet_up.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/helmet_down.svg" width="32" height="32" /> | Toggle visor open (red icon) or closed (green icon). |

### 🔄 Active Radio Channel
Manages channel frequencies with real-time feedback.

| Action | UUID | Icon (Ready) | Visual Feedback & Use |
| :--- | :--- | :---: | :--- |
| **Cycle Radio** | `com.xurudragon.xuruvoip.action.cycle-radio` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/cycle_radio.svg" width="32" height="32" /> | Cycles active channels. Displays the channel name (e.g., `General`) on the key. |

### 📢 PA Broadcast & Beacon Relay
Ship-wide communications and beacons.

| Action | UUID | Icon (Idle) | Icon (Active) | Visual Feedback & Use |
| :--- | :--- | :---: | :---: | :--- |
| **PA Broadcast (PTT)** | `com.xurudragon.xuruvoip.action.pa-broadcast` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/pa_idle.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/pa_active.svg" width="32" height="32" /> | Hold to broadcast on the ship Public Address (cyan equalizer). |
| **Beacon Mode** | `com.xurudragon.xuruvoip.action.beacon-repeater` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/repeater_inactive.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/repeater_active.svg" width="32" height="32" /> | Toggles Radio Repeater / Beacon mode (active waves). |

### 🎙️ Voice Control & Command Macros
Speech recognition and macro execution.

| Action | UUID | Icon (Ready / Off) | Icon (Listening / On) | Visual Feedback & Use |
| :--- | :--- | :---: | :---: | :--- |
| **Voice Command Macro** | `com.xurudragon.xuruvoip.action.voice-command` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/voice_ready.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/voice_listening.svg" width="32" height="32" /> | Sends the configured command text (title `LISTENING` while voice recognition listens). **Clipping Alert:** the key shows `CLIP!` while the microphone clips. |
| **Toggle Voice Commands** | `com.xurudragon.xuruvoip.action.toggle-voice-commands` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/voice_ready.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/voice_listening.svg" width="32" height="32" /> | Toggles the offline voice commands (green badge when active). |

### 📸 Diagnostics & Screenshots
Controls loopback diagnostics and quick screen capture.

| Action | UUID | Icon (On / Active) | Icon (Off / Inactive) | Visual Feedback & Use |
| :--- | :--- | :---: | :---: | :--- |
| **Toggle Mic Loopback** | `com.xurudragon.xuruvoip.action.toggle-loopback` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/loopback_on.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/loopback_off.svg" width="32" height="32" /> | Toggle the 200 ms microphone loopback diagnostic. |
| **Capture Screenshot** | `com.xurudragon.xuruvoip.action.capture-screenshot` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/screenshot.svg" width="32" height="32" /> | - | Captures a Star Citizen screenshot immediately. |

### 💬 Intercom Status (Multi-State)
Monitors intercom degradation states.

| Action | UUID | Icons (State 0 - 3) | Visual Feedback & Use |
| :--- | :--- | :---: | :--- |
| **Intercom Status** | `com.xurudragon.xuruvoip.action.intercom-status` | **NORMAL**: <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/intercom_normal.svg" width="28" height="28" /><br>**SHIELD HIT**: <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/intercom_shield.svg" width="28" height="28" /><br>**CRIT PWR**: <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/intercom_power.svg" width="28" height="28" /><br>**QUANTUM**: <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/intercom_quantum.svg" width="28" height="28" /> | Shows the current intercom state. Pressing the key cycles a simulated state (for testing the effects). |

### 🗺️ Location Telemetry
Live position telemetry.

| Action | UUID | Icon | Visual Feedback & Use |
| :--- | :--- | :---: | :--- |
| **Location Telemetry** | `com.xurudragon.xuruvoip.action.location-telemetry` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/telemetry.svg" width="32" height="32" /> | Read-only key displaying the active zone and coordinates $(X, Y, Z)$, or `NO GPS` without a position. |

### 📞 Ship-to-Ship Hailing Actions
Private ship-to-ship calls.

| Action | UUID | Icon | Visual Feedback & Use |
| :--- | :--- | :---: | :--- |
| **Initiate Hail** | `com.xurudragon.xuruvoip.action.hail-initiate` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/hail_initiate.svg" width="32" height="32" /> | Calls the nearest player within hail range. |
| **Accept Hail** | `com.xurudragon.xuruvoip.action.hail-accept` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/hail_accept.svg" width="32" height="32" /> | Accepts an incoming call. |
| **Decline/End Hail** | `com.xurudragon.xuruvoip.action.hail-decline` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/hail_decline.svg" width="32" height="32" /> | Rejects an incoming call or hangs up the active call. |

### 🔤 HUD Translation Subtitles
Real-time subtitle rendering settings.

| Action | UUID | Icon (Disabled) | Icon (Enabled) | Visual Feedback & Use |
| :--- | :--- | :---: | :---: | :--- |
| **HUD Translation Subtitles** | `com.xurudragon.xuruvoip.action.toggle-translation` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/translation_disabled.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/translation_enabled.svg" width="32" height="32" /> | Toggles the HUD translation subtitles. |

### 🎧 Spatial Audio & Visor Spectrogram
HUD immersive rendering controls.

| Action | UUID | Icon (Disabled) | Icon (Enabled) | Visual Feedback & Use |
| :--- | :--- | :---: | :---: | :--- |
| **Toggle HRTF** | `com.xurudragon.xuruvoip.action.toggle-hrtf` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/hrtf_off.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/hrtf_on.svg" width="32" height="32" /> | Toggle binaural HRTF spatial audio. |
| **Toggle Spectrogram** | `com.xurudragon.xuruvoip.action.toggle-spectrogram` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/spectrogram_off.svg" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/spectrogram_on.svg" width="32" height="32" /> | Toggle the HUD spectrogram. |

### 🎨 HUD Themes & Accent Styling
Manufacturer theme controls.

| Action | UUID | Icon | Visual Feedback & Use |
| :--- | :--- | :---: | :--- |
| **Cycle HUD Theme** | `com.xurudragon.xuruvoip.action.cycle-theme` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/telemetry.svg" width="32" height="32" /> | Cycles through manufacturer accent themes (Aegis, Anvil, Drake, RSI, Origin). Displays the active theme name. |

### ⚙️ Advanced Settings Toggles
Allows toggling advanced audio and voice options directly from your Stream Deck keys.

| Action | UUID | Icon (Disabled) | Icon (Enabled) | Visual Feedback & Use |
| :--- | :--- | :---: | :---: | :--- |
| **Toggle Noise Gate** | `com.xurudragon.xuruvoip.action.toggle-noise-gate` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/pluginIcon.png" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/pluginIcon.png" width="32" height="32" /> | Toggles the microphone noise gate. |
| **Toggle PTT Latch** | `com.xurudragon.xuruvoip.action.toggle-ptt-latch` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/pluginIcon.png" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/pluginIcon.png" width="32" height="32" /> | Toggles push-to-talk latch mode. |
| **Toggle TTS Relay** | `com.xurudragon.xuruvoip.action.toggle-tts` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/pluginIcon.png" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/pluginIcon.png" width="32" height="32" /> | Toggles the text-to-speech accessibility relay. |
| **Toggle Wake Word** | `com.xurudragon.xuruvoip.action.toggle-wake-word` | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/pluginIcon.png" width="32" height="32" /> | <img src="../streamdeck/com.xurudragon.xuruvoip.sdPlugin/icons/pluginIcon.png" width="32" height="32" /> | Toggles the voice wake-word engine. |

### 🎚️ Stream Deck + Dials
Dial actions for the Stream Deck + and Stream Deck + XL.

| Action | UUID | Rotate | Push / Touch | Display |
| :--- | :--- | :--- | :--- | :--- |
| **Radio Channel Dial** | `com.xurudragon.xuruvoip.action.cycle-radio-dial` | Select the active radio channel | Toggle the radio microphone mute | Active channel name, with `[MUTED]` when muted |
| **Adjust Exertion/G-Force** | `com.xurudragon.xuruvoip.action.adjust-exertion` | Adjust the manual G-force value (rotate while pressed: exertion value) | Toggle the exertion distortion effect | G-force and exertion values |
| **Voice Changer Dial** | `com.xurudragon.xuruvoip.action.voice-changer-dial` | Cycle voice changer profiles (None, Alien, Cyborg, Robotic, PitchShift) | Toggle the voice changer | Active profile or `Disabled` |
| **Theme Selector Dial** | `com.xurudragon.xuruvoip.action.theme-dial` | Cycle the HUD accent themes | Next theme | Active theme name |

Since Star Citizen 4.10 the game no longer provides G-force or stamina values, so the **Adjust Exertion/G-Force** dial is the only way to drive that effect (see the [Client Guide](client_guide.md#-2-g-force--physical-exertion-voice-distortion)).

---

## 🗺️ Stream Deck Layout Profiles

The release contains 15 ready-made profiles (5 devices × 3 layouts: Pilot, Infantry, Captain), named `XuruVOIP_<device>_<layout>.streamDeckProfile` (for example `XuruVOIP_classic_pilot.streamDeckProfile`). Double-click a file to import it into the Stream Deck software. They are generated by `streamdeck/generate_profiles.ps1` into `streamdeck/profiles/<device>/`.

Keys marked *Macro: "..."* are **Voice Command Macro** keys with the quoted text. The client runs the text through the same matcher as spoken commands (no wake word needed), so it only acts if it matches a built-in voice command or one of your Voice Macros trigger phrases; edit the text in the Property Inspector to fit your setup. Every text shipped in the profiles is a built-in English command, recognized whatever the client language. The *"set channel to alpha"* and *"set channel to beta"* keys need channels named `Alpha` and `Beta` on the server (a default server only has `General`). The intercom effects are simulated with the **Intercom Status** key, not with macros.

---

### 1. Stream Deck Mini (3x2 Grid)
Designed for compact setups, prioritizing the most critical buttons.

*   **Pilot:**
    *   **Row 1:** Proximity Mute, Radio Mute, Toggle Helmet
    *   **Row 2:** PA Broadcast, Intercom Status, Toggle Whisper Mode
*   **Infantry:**
    *   **Row 1:** Proximity Mute, Radio Mute, Toggle Helmet
    *   **Row 2:** Cycle Radio, *Macro: "wipe visor"*, Toggle Whisper Mode
*   **Captain:**
    *   **Row 1:** Proximity Mute, Radio Mute, PA Broadcast
    *   **Row 2:** Intercom Status, Cycle Radio, Toggle Whisper Mode

*Profile templates folder: [streamdeck/profiles/mini](../streamdeck/profiles/mini)*

---

### 2. Stream Deck Classic (5x3 Grid)
The standard layout for a 15-key Stream Deck device.

*   **Pilot:**
    | | Column 1 | Column 2 | Column 3 | Column 4 | Column 5 |
    | :---: | :---: | :---: | :---: | :---: | :---: |
    | **Row 1** | Proximity Mute | Radio Mute | Profile Mute | Cycle Radio | Toggle Helmet |
    | **Row 2** | PA Broadcast | Toggle Whisper Mode | Intercom Status | Initiate Hail | Accept Hail |
    | **Row 3** | Capture Screenshot | Audio Proximity Mute | Audio Radio Mute | Audio Profile Mute | Decline/End Hail |

*   **Infantry:**
    | | Column 1 | Column 2 | Column 3 | Column 4 | Column 5 |
    | :---: | :---: | :---: | :---: | :---: | :---: |
    | **Row 1** | Proximity Mute | Radio Mute | Toggle Helmet | Cycle Radio | *Macro: "wipe visor"* |
    | **Row 2** | Audio Proximity Mute | Audio Radio Mute | Beacon Mode | Toggle Whisper Mode | Capture Screenshot |
    | **Row 3** | Location Telemetry | *Macro: "set channel to alpha"* | *Macro: "set channel to beta"* | *Macro: "voice changer off"* | *Macro: "voice changer cyborg"* |

*   **Captain:**
    | | Column 1 | Column 2 | Column 3 | Column 4 | Column 5 |
    | :---: | :---: | :---: | :---: | :---: | :---: |
    | **Row 1** | Proximity Mute | Radio Mute | PA Broadcast | Intercom Status | Toggle Helmet |
    | **Row 2** | Audio Proximity Mute | Toggle Whisper Mode | Decline/End Hail | Initiate Hail | Accept Hail |
    | **Row 3** | Capture Screenshot | Cycle Radio | *Macro: "balance shields"* | *Macro: "balance power"* | *Macro: "quantum spool"* |

*Profile templates folder: [streamdeck/profiles/classic](../streamdeck/profiles/classic)*

---

### 3. Stream Deck XL (9x4 Grid)
Provides a high-density 36-key layout.

*   **Common Keypad Base:**
    | | Col 1 | Col 2 | Col 3 | Col 4 | Col 5 | Col 6 | Col 7 | Col 8 | Col 9 |
    | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
    | **Row 1** | Proximity Mute | Radio Mute | Profile Mute | Toggle Helmet | Cycle Radio | PA Broadcast | Beacon Mode | Intercom Status | Location Telemetry |
    | **Row 2** | Audio Proximity Mute | Audio Radio Mute | Audio Profile Mute | Initiate Hail | Accept Hail | Decline/End Hail | HUD Translation Subtitles | Toggle HRTF | Toggle Spectrogram |
    | **Row 3** | *(Role-Specific)* | *(Role-Specific)* | *(Role-Specific)* | *(Role-Specific)* | Toggle Whisper Mode | Toggle Mic Loopback | Capture Screenshot | Toggle Voice Commands | Cycle HUD Theme |
    | **Row 4** | *(Role-Specific)* | *(Role-Specific)* | *(Role-Specific)* | *(Role-Specific)* | Toggle Noise Gate | Toggle PTT Latch | Toggle TTS Relay | Toggle Wake Word | *(empty)* |

*   **Role-Specific Keys (Rows 3 and 4, columns 1 to 4):**
    *   **Pilot:**
        *   **Row 3:** *Macro: "open hangar"*, *Macro: "request landing"*, *Macro: "prepare for landing"*, *Macro: "toggle visor"*
        *   **Row 4:** *Macro: "power to shields"* (Col 1)
    *   **Infantry:**
        *   **Row 3:** *Macro: "wipe visor"*, *Macro: "mute proximity"*, *Macro: "unmute proximity"* (Cols 1 to 3)
        *   **Row 4:** *Macro: "set channel to alpha"*, *Macro: "set channel to beta"*, *Macro: "voice changer off"*, *Macro: "voice changer cyborg"*
    *   **Captain:**
        *   **Row 3:** *Macro: "power to shields"*, *Macro: "prepare for combat"* (Cols 1 and 2)
        *   **Row 4:** *Macro: "balance shields"*, *Macro: "balance power"*, *Macro: "quantum spool"* (Cols 1 to 3)

*Profile templates folder: [streamdeck/profiles/xl](../streamdeck/profiles/xl)*

---

### 4. Stream Deck + (4x2 Keypad + 4 Dials)
Combines physical keys with rotary encoders and a touch strip display.

*   **Keypad Grid:**
    | | Column 1 | Column 2 | Column 3 | Column 4 |
    | :---: | :---: | :---: | :---: | :---: |
    | **Row 1 (Pilot)** | Proximity Mute | Radio Mute | Profile Mute | Toggle Helmet |
    | **Row 2 (Pilot)** | PA Broadcast | Toggle Whisper Mode | Intercom Status | Capture Screenshot |
    | **Row 1 (Infantry)** | Proximity Mute | Radio Mute | Toggle Helmet | Toggle Whisper Mode |
    | **Row 2 (Infantry)** | Audio Proximity Mute | Audio Radio Mute | PA Broadcast | Capture Screenshot |
    | **Row 1 (Captain)** | Proximity Mute | Radio Mute | PA Broadcast | Intercom Status |
    | **Row 2 (Captain)** | Toggle Helmet | Capture Screenshot | Audio Proximity Mute | Toggle Whisper Mode |

*   **Dials** (see [Stream Deck + Dials](#️-stream-deck--dials) for their behavior):
    | Layout | Dial 1 | Dial 2 | Dial 3 | Dial 4 |
    | :--- | :--- | :--- | :--- | :--- |
    | **Pilot** | Radio Channel Dial | Adjust Exertion/G-Force | Voice Changer Dial | Theme Selector Dial |
    | **Infantry** | Radio Channel Dial | Voice Changer Dial | Adjust Exertion/G-Force | Theme Selector Dial |
    | **Captain** | Radio Channel Dial | Adjust Exertion/G-Force | Voice Changer Dial | Theme Selector Dial |

*Profile templates folder: [streamdeck/profiles/plus](../streamdeck/profiles/plus)*

---

### 5. Stream Deck + XL (9x4 Keypad + 6 Dials)
The full 36-key keypad of the XL along with 6 dials.

*   **Keypad Layout:** Identical to the **Stream Deck XL** layout of the same role.
*   **Dials:** Dial 1 Radio Channel Dial, Dial 2 Adjust Exertion/G-Force, Dial 3 Voice Changer Dial, Dial 4 Theme Selector Dial. Dials 5 and 6 are unassigned.

*Profile templates folder: [streamdeck/profiles/plus_xl](../streamdeck/profiles/plus_xl)*

---

## ❓ Troubleshooting (FAQ)

### My buttons show a yellow warning triangle!
* The client refused or could not run the action.
  1. Ensure the XuruVOIP client application is running.
  2. Verify that **Enable Companion HTTP Server** is checked in the client settings (**Integrations** tab).
  3. Check that the **Companion Port** in the Property Inspector (for that button) matches the port in the client settings (usually `8891`).
  4. Make sure the plugin and the client come from the same release (see [Compatibility](#-compatibility-and-upgrading-from-100-rc1)).

### My buttons show "OFFLINE"
* The plugin could not reach the XuruVOIP client three times in a row. Start the client (or check the port as above); the buttons recover automatically within a second once the client answers.

### The active radio frequency name or location coordinate is not appearing.
* Make sure you are connected to a XuruVOIP server and that your position is tracked (OCR source, debug overlay visible; see the [Client Guide](client_guide.md#-position-tracking-star-citizen-410)). Without a position the Location Telemetry key shows `NO GPS`.
* Check the port configuration in the button's properties.

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
