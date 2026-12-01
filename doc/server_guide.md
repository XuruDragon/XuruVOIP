# 🖥️ XuruVOIP Server Hosting & Configuration Guide

Welcome to the **XuruVOIP Server Guide**! This guide is written to help you set up, run, and customize your own voice server for you and your friends, without requiring any background in computer programming.

Go back to the [README](../README.md). Related guides: [Client User Guide](client_guide.md), [Network Protocol](protocol.md).

---

## 🌟 What is the XuruVOIP Server?

The **XuruVOIP Server** is a helper program that runs in the background (either on your gaming computer or on a separate machine). It behaves like a traffic controller:
1. It receives the position, helmet state and channel settings sent by each client over a secure WebSocket connection.
2. It decides which players can hear each other: same shard, same zone or same planet/system frame, and within proximity range.
3. It relays voice packets (UDP) to the players who should hear them: proximity, radio channels, profiles, ship PA, intercoms and ship-to-ship calls.
4. It hosts the administrator web portal and can optionally bridge one radio channel to a Discord voice channel.

---

## 🔄 Compatibility and Upgrading from 1.0.0-RC1

Version 1.0.0-RC2 and later use **network protocol v2**, which is not compatible with 1.0.0-RC1 (protocol v1):

* An RC1 client connecting to an RC2+ server is rejected before authentication (`unsupported_version`); RC1 clients only show a generic connection error.
* An RC2+ client connecting to an RC1 server reports that the server is outdated and stops retrying.
* The Stream Deck plugin from RC1 does not send the header now required by the client's local API and is refused. Players must install the plugin from the same release as their client.

Update the server, every client and the Stream Deck plugin to the same release. The client and the plugin are not published to winget while they are pre-releases (see [Installing the Release Package](client_guide.md#-installing-the-client)).

Server-side changes to check when upgrading:

* **Data files are kept**: `.env`, `xuruvoip.db`, `cert.pem`/`key.pem` and `recordings/` are reused as they are. Keeping `cert.pem`/`key.pem` avoids the certificate warning on every client (see [Troubleshooting](#players-see-a-server-certificate-changed-warning)).
* **Firewall**: audio uses UDP `8889` and the network diagnostics use UDP `8888`; TCP `8889` is no longer used (see [Network and firewall](#network-and-firewall)).
* **Player names**: names must now be 3 to 32 characters (`A-Z`, `a-z`, digits, `_`, `-`). Accounts with other names cannot log in any more.
* **Linux service**: the systemd unit now runs as a dedicated `xuruvoip` user with its data in `/var/lib/xuruvoip`. If you ran an older unit as `root`, follow the migration step in [Running as a Linux service (systemd)](#running-as-a-linux-service-systemd).
* **Version numbers** come from the release tag (`vX.Y.Z` or `vX.Y.Z-PRE`, following [Semantic Versioning][semver]). A server built from source reports a development version and skips the update check.

---

## 🚀 Step 1: Starting the Server

The server is lightweight and does not have a complex interface.

1. **Download the Server:**
   * From the [GitHub releases page][releases], download `xuruvoip-server-windows-x64.exe` (Windows) or `xuruvoip-server-linux-x64` (Linux), and put it in a folder of your choice.
   * Optionally check the download: every release ships a `SHA256SUMS` file and a signed build provenance attestation (see [Verifying a download](#verifying-a-download)).
2. **Launch the Server:**
   * Double-click `xuruvoip-server-windows-x64.exe` (or run `./xuruvoip-server-linux-x64` on Linux).
   * A command window (black screen with text) will open. This means the server is running.
   * Keep this window open. If you close it, the server will shut down and disconnect everyone.
   * On the first start, the server creates its `.env` settings file, its database and a self-signed TLS certificate, and prints the **main administrator account** (`admin` and a generated password) and the **certificate fingerprint**. Write both down.
   * The server stores its data (`.env`, `xuruvoip.db`, `cert.pem`/`key.pem`, logs and recordings) in the folder it is started from, or in the folder set by the `XURUVOIP_DATA_DIR` environment variable.

### Verifying a download

Each release includes a `SHA256SUMS` file covering all release assets, and GitHub [build provenance attestations][attestations] proving the files were built by the project's release workflow.

* Checksum (Linux): `sha256sum --check --ignore-missing SHA256SUMS`
* Checksum (Windows PowerShell): compare `(Get-FileHash .\xuruvoip-server-windows-x64.exe -Algorithm SHA256).Hash` with the matching line of `SHA256SUMS`.
* Provenance (requires the [GitHub CLI][gh-cli]): `gh attestation verify xuruvoip-server-linux-x64 --repo XuruDragon/XuruVOIP`

### Network and firewall

Open the ports defined in your `.env` file on the host firewall (and forward them on your router if you host from home):

| Port | Protocol | Used for |
| :--- | :--- | :--- |
| `8888` (`XURUVOIP_PORT`) | TCP | Positions (secure WebSocket) and the admin web portal |
| `8888` (`XURUVOIP_PORT`) | UDP | Network diagnostics (ping) only |
| `8889` (`XURUVOIP_AUDIO_PORT`) | UDP | Voice audio |

* **Linux (UFW):**
  ```bash
  sudo ufw allow 8888/tcp
  sudo ufw allow 8888/udp
  sudo ufw allow 8889/udp
  sudo ufw reload
  ```
* **Linux (firewalld):**
  ```bash
  sudo firewall-cmd --zone=public --add-port=8888/tcp --permanent
  sudo firewall-cmd --zone=public --add-port=8888/udp --permanent
  sudo firewall-cmd --zone=public --add-port=8889/udp --permanent
  sudo firewall-cmd --reload
  ```
* **Windows:** allow the same ports in Windows Defender Firewall (inbound rules).

### Running as a Linux service (systemd)

The repository ships a hardened unit file, `server/xuruvoip.service`. It runs the server as a dedicated unprivileged `xuruvoip` user, with a read-only system and the data stored in `/var/lib/xuruvoip` (see the [systemd.exec][systemd-exec] documentation for the sandboxing options it uses).

```bash
# 1. Create the service account (no login shell, no home directory)
sudo useradd --system --no-create-home --home-dir /var/lib/xuruvoip --shell /usr/sbin/nologin xuruvoip

# 2. Install the binary (owned by root, not writable by the service)
sudo install -D -o root -g root -m 0755 xuruvoip-server-linux-x64 /opt/xuruvoip/xuruvoip-server-linux-x64

# 3. Install and start the service (systemd creates /var/lib/xuruvoip on first start)
sudo install -o root -g root -m 0644 xuruvoip.service /etc/systemd/system/xuruvoip.service
sudo systemctl daemon-reload
sudo systemctl enable --now xuruvoip

# 4. Check the status and the logs (the first start prints the generated admin account and the TLS fingerprint)
systemctl status xuruvoip
journalctl -u xuruvoip -f
```

* The settings file is `/var/lib/xuruvoip/.env`. Edit it with `sudo -u xuruvoip nano /var/lib/xuruvoip/.env` (or as root), then run `sudo systemctl restart xuruvoip`.
* The unit sets `XURUVOIP_DATA_DIR=/var/lib/xuruvoip`, which takes precedence over the `XURUVOIP_DATA_DIR` line of the `.env` file.
* To upgrade, replace `/opt/xuruvoip/xuruvoip-server-linux-x64` with the new release and run `sudo systemctl restart xuruvoip`. Your data in `/var/lib/xuruvoip` is kept.
* The default ports `8888` and `8889` need no special privilege. If you change them to a port below `1024`, add `AmbientCapabilities=CAP_NET_BIND_SERVICE` and `CapabilityBoundingSet=CAP_NET_BIND_SERVICE` to the unit.
* If you previously ran the server as `root` from `/opt/xuruvoip/server`, move its data files (`.env`, `xuruvoip.db`, `cert.pem`, `key.pem`, `recordings/`) to `/var/lib/xuruvoip` and run `sudo chown -R xuruvoip:xuruvoip /var/lib/xuruvoip` before starting the new unit.

### Running as a Windows service (NSSM)

To run the server as a background Windows service, you can use the [Non-Sucking Service Manager (NSSM)][nssm]:

1. Copy `xuruvoip-server-windows-x64.exe` to a dedicated folder (for example `C:\XuruVoipServer`).
2. Open PowerShell as administrator, run the server once to generate its files, then stop it with `Ctrl+C` once the startup finishes:
   ```powershell
   cd C:\XuruVoipServer
   .\xuruvoip-server-windows-x64.exe
   ```
   Customize the generated `.env` file if needed.
3. Install the service with NSSM:
   ```powershell
   .\nssm.exe install XuruVoipServer "C:\XuruVoipServer\xuruvoip-server-windows-x64.exe"
   ```
   In the NSSM window, set **Startup directory** to `C:\XuruVoipServer`, then click **Install service**.
4. Start the service:
   ```powershell
   Start-Service -Name XuruVoipServer
   ```

### Building from source

Requires [Go][go-dl] 1.26 or later.

```bash
cd server
go build -o xuruvoip-server .
./xuruvoip-server        # or: go run .
```

On Windows, use `go build -o xuruvoip-server.exe .`. To cross-compile, set `GOOS` (`linux` or `windows`) and `GOARCH=amd64` before `go build`. The admin web pages (`server/voip/admin/web/*.html`) are embedded into the binary at build time with [`go:embed`][go-embed], so the binary has no external files to deploy.

---

## ⚙️ Step 2: Customizing Settings (The `.env` File)

You can customize how your server behaves by editing a simple settings file named `.env`.

### How to edit the settings:
1. Locate the file named `.env` in the server data folder (the folder the server was started from, `XURUVOIP_DATA_DIR` if set, or `/var/lib/xuruvoip` for the Linux service).
2. Open it with Notepad (Windows) or any text editor.
3. Change the settings you want (see the list below).
4. Save the file.
5. **Important:** Restart the server program for the changes to take effect.

### Default `.env` file

At first startup, the server generates this file (the two passwords are random 32-character values):

```env
# Bind address and ports settings
# Leave IP empty to bind to all interfaces (0.0.0.0)
XURUVOIP_SERVER_IP=
XURUVOIP_PORT=8888
XURUVOIP_AUDIO_PORT=8889
XURUVOIP_DATA_DIR=.

# Server Capacity
XURUVOIP_MAX_PLAYERS=64

# Public server setting (1 = server password not required, 0 = required)
XURUVOIP_PUBLIC_SERVER=0

# Verbose logging level (0 = none, 1 = default, 2 = global frames per type, 3 = detailed channels/profiles)
XURUVOIP_VERBOSE_LOGS=1

# Server Password / Token for player connections
XURUVOIP_SERVER_PASSWORD=<generated>

# Admin Server Password / Token for admin portal connections
XURUVOIP_ADMIN_SERVER_PASSWORD=<generated>

# Security and Rate Limiting
XURUVOIP_LIMIT_RATE_POS=50.0
XURUVOIP_LIMIT_BURST_POS=100
XURUVOIP_LIMIT_RATE_AUDIO=60.0
XURUVOIP_LIMIT_BURST_AUDIO=120

# Brute-force Lockout settings (failures, window seconds, ban seconds)
XURUVOIP_LOCKOUT_ATTEMPTS=5
XURUVOIP_LOCKOUT_WINDOW=60
XURUVOIP_LOCKOUT_DURATION=600

# Spatial Audio (1 = enabled, 0 = disabled)
XURUVOIP_SPATIAL_AUDIO=1

# Dynamic Intercom and Immersion features (1 = enabled, 0 = disabled)
XURUVOIP_ENABLE_INTERCOM=1
XURUVOIP_ENABLE_EVA_MUTING=1
XURUVOIP_ENABLE_DISCORD_BRIDGE=1
XURUVOIP_ENABLE_RADIO_REPEATERS=1
XURUVOIP_ENABLE_SHIP_PA=1
XURUVOIP_ENABLE_AAR_RECORDING=0

# Discord Voice Bridge Frequency Tracking (1 = enabled, 0 = disabled)
XURUVOIP_DISCORD_DYNAMIC_TRACKING=0
XURUVOIP_DISCORD_LEADER_USERNAME=
```

The Discord credentials are not in the generated file: add them yourself (see [Step 3](#️-step-3-setting-up-the-discord-voice-bridge)).

### Key Settings Explained:

* **`XURUVOIP_SERVER_IP`**: Address to listen on. Leave empty to listen on all interfaces.
* **`XURUVOIP_PORT`** (default: `8888`): The main port number players enter in their clients. It also serves the admin portal.
* **`XURUVOIP_AUDIO_PORT`** (default: `8889`): The UDP port used for voice data.
* **`XURUVOIP_MAX_PLAYERS`** (default: `64`): Maximum number of connected players. Further players are refused with `server_full`.
* **`XURUVOIP_PUBLIC_SERVER`** (`1` = public, `0` = private): When `0`, players must enter `XURUVOIP_SERVER_PASSWORD` in their client. When `1`, no server password is needed (players still log in with their own player password).
* **Public mode from the admin portal:** clearing the server password from the admin portal makes the server public and saves `XURUVOIP_PUBLIC_SERVER=1`, so it stays public after a restart. Setting a password again switches it back to private.
* **`XURUVOIP_SERVER_PASSWORD`**: The server password players enter in their client when the server is private.
* **`XURUVOIP_ADMIN_SERVER_PASSWORD`**: A separate password required, in addition to the admin account, to log in to the administrator web portal.
* **`XURUVOIP_SPATIAL_AUDIO`** (`1` = On, `0` = Off): When on, the server sends the speaker position so clients can pan voices left/right; when off, only the distance is sent.
* **`XURUVOIP_ENABLE_INTERCOM`** (`1` = On, `0` = Off): Players inside the same vehicle (same container) automatically join a temporary `Intercom_<ContainerID>` radio channel, so the crew hears each other anywhere on board.
* **`XURUVOIP_ENABLE_EVA_MUTING`** (`1` = On, `0` = Off): Proximity voice is neither sent from nor delivered to a player whose zone is detected as open space (zone names containing `space`, `orbit` or `void`, excluding names that indicate an interior such as `ship`, `station` or `hangar`). Radio is not affected.
* **`XURUVOIP_ENABLE_DISCORD_BRIDGE`** (`1` = On, `0` = Off): Toggles the Discord voice bridge. It only starts when the Discord credentials are also set.
* **`XURUVOIP_ENABLE_RADIO_REPEATERS`** (`1` = On, `0` = Off): Enables or disables the multi-hop radio repeater beacon system.
* **`XURUVOIP_ENABLE_SHIP_PA`** (`1` = On, `0` = Off): Enables or disables the ship-wide Public Address (PA) broadcast system.
* **`XURUVOIP_ENABLE_AAR_RECORDING`** (`1` = On, `0` = Off, default `0`): Enables the voice recording capability. When enabled, administrators choose which proximity, radio channel or profile targets are recorded from the admin portal.
* **`XURUVOIP_LIMIT_RATE_POS` / `XURUVOIP_LIMIT_BURST_POS`**: Rate limit (messages per second and burst) for each position connection.
* **`XURUVOIP_LIMIT_RATE_AUDIO` / `XURUVOIP_LIMIT_BURST_AUDIO`**: Rate limit (packets per second and burst) for audio packets from each IP address.
* **`XURUVOIP_LOCKOUT_ATTEMPTS` / `XURUVOIP_LOCKOUT_WINDOW` / `XURUVOIP_LOCKOUT_DURATION`**: After this many failed logins within the window (seconds), the IP address is blocked for the duration (seconds). Applies to player logins and to the admin portal.
* **`XURUVOIP_VERBOSE_LOGS`** (`0` to `3`): Amount of detail written to the console and to `xuruvoip.log`.

### Built-in protections

These need no configuration:

* **Slow clients:** messages to each player are queued (256 messages, 5-second write deadline). A client that cannot keep up is disconnected instead of slowing down everyone else.
* **Crash isolation:** an unexpected error in one connection or background task is logged and recovered without stopping the server.
* **Input validation:** invalid positions, oversized messages and malformed audio packets are dropped (details in the [Network Protocol](protocol.md)).
* **Log rotation:** at startup, a `xuruvoip.log` file containing entries from a previous day is renamed to `xuruvoip.YYYY-MM-DD.log`; only the 5 most recent rotated files are kept.

---

## 🎙️ Step 3: Setting Up the Discord Voice Bridge

The server includes an optional **Discord Voice Bridge**. When enabled, one in-game radio channel is linked to one Discord voice channel, so players outside the game can listen and talk.

### How to configure it (Step-by-Step):

1. **Create a Discord Bot:**
   * Go to the [Discord Developer Portal][discord-dev] and sign in.
   * Click **New Application** and give it a name (e.g. `XuruVOIP Bridge`).
   * Open the **Bot** tab, click **Reset Token**, and copy the token. Keep it secret.
2. **Invite the Bot to your Discord Server:**
   * Go to the **OAuth2** tab, then **URL Generator**.
   * Under **Scopes**, check `bot`.
   * Under **Bot Permissions**, check `View Channels`, `Connect` and `Speak`.
   * Copy the URL at the bottom, open it in your web browser, select your Discord server and click **Authorize**.
3. **Get the Server (Guild) and Voice Channel IDs:**
   * In Discord, open **User Settings** > **Advanced** and enable **Developer Mode**.
   * Right-click your server icon and select **Copy Server ID**.
   * Right-click the target voice channel and select **Copy Channel ID**.
4. **Configure the Server Settings** (add these lines to `.env`):
   ```env
   XURUVOIP_ENABLE_DISCORD_BRIDGE=1
   XURUVOIP_DISCORD_TOKEN=<bot token>
   XURUVOIP_DISCORD_GUILD_ID=<server id>
   XURUVOIP_DISCORD_CHANNEL_ID=<voice channel id>
   XURUVOIP_DISCORD_BRIDGE_CHANNEL=General
   ```
   * `XURUVOIP_DISCORD_BRIDGE_CHANNEL` is the in-game radio channel relayed to Discord (default: `General`).
   * Discord speakers appear in game with their server nickname followed by `(Discord)`.
   * Optionally, configure **Dynamic Frequency Tracking**: set `XURUVOIP_DISCORD_DYNAMIC_TRACKING=1` and `XURUVOIP_DISCORD_LEADER_USERNAME` to the in-game name of the leader to follow. When that player, or any player with the `Command` or `Leader` profile, changes their active radio channel, the bridge follows the new channel.
5. **Save and Restart:**
   * Restart the server. The console shows `Discord Bridge: Starting for guild ...` and the bot joins the voice channel. If a credential is missing, it shows `Discord Bridge: Credentials missing, skipping bridge startup`.

---

## 👑 Step 4: Accessing and Using the Admin Web Portal

The server hosts a web-based **Admin Portal** that allows administrators to manage channels, players, and enforce rules through a web browser.

### How to access the Admin page:
1. Open any web browser (Chrome, Edge, Firefox, etc.).
2. In the address bar, type:
   * **`https://localhost:8888/admin`** (if you are on the same computer hosting the server).
   * **`https://[Your-Server-IP]:8888/admin`** (if you are accessing it from another computer).
   * *(Replace `8888` with the value of `XURUVOIP_PORT` if you changed it. The server prints the exact URL at startup.)*
   * The server uses a self-signed certificate, so the browser shows a security warning the first time. Compare the certificate fingerprint with the one printed by the server at startup before continuing.
3. **Log in:**
   * **Username & Password:** Enter your admin credentials. The main account `admin` and its generated password are printed in the server console on the very first start. To reset it if you lose it, you have to edit or remove the server's database file `xuruvoip.db` (removing it also deletes accounts, channels, profiles and bans).
   * **Server Password:** Enter the value of **`XURUVOIP_ADMIN_SERVER_PASSWORD`** from your `.env` file.

### Admin Portal Capabilities:

Once logged in, the dashboard gives you complete control over your voice server:

* **Live dashboard and radar:** connected players with their zone and shard, server logs, and a 2D radar map with zoom, pan, zone filter, player trails and speaking rings.
* **Channel Management:**
  * **Add Channel:** Create new radio frequency rooms (e.g. `SquadB`, `FlightLead`). Names starting with `Intercom_` are reserved for the automatic ship intercoms, which are never saved.
  * **Rename / Remove Channels:** Edit channel labels or delete them. If a channel is deleted, players currently in that channel are automatically moved back to the default `General` channel.
* **Voice Profiles:**
  * Define and manage specialized group audio settings.
* **Player Administration:**
  * **Force Move:** Manually shift a player into a different active radio frequency or select which frequencies they are allowed to listen to.
  * **Assign Profile:** Apply specific voice profiles to active users.
* **Moderation Tools:**
  * **Kick Player:** Instantly disconnect a player from the voice server.
  * **Reset Password:** Set a new password for user accounts if a player forgets theirs.
  * **Ban Player:** Block a player by username, network **IP Address**, or hardware **HWID** (preventing them from bypassing the ban by changing their account or IP).
  * **Delete Account:** Remove user profiles from the server database completely.
  * **Toggle Anonymous Mode:** Turn on global anonymous mode to hide usernames and protect player identities during open matches.
* **Admin Management:**
  * Create new administrator logins, remove existing ones, or update admin passwords. The main `admin` account and the last remaining administrator cannot be deleted.
  * Admin sessions last 2 hours. Deleting an administrator or changing an administrator's password signs that administrator out of every open session, including your own if you change your own password.
  * If the admin portal runs behind a reverse proxy, the proxy must forward the original `Host` header; the live dashboard connection is refused when the browser origin does not match it.
* **AAR Archives (Mission Recording & Timeline):** requires `XURUVOIP_ENABLE_AAR_RECORDING=1`.
  * **Recording Controls:** Toggle voice recording dynamically for Proximity Chat, specific Radio Channels, or Audio Profiles.
  * **Interactive Voice Timeline:** Visually trace speaking blocks for each player on a graphical time canvas.
  * **Audio Segment Playback & 3D Replay:** Click on any timeline block or browse the segments list to play back `.ogg` voice clips directly in the browser, or permanently delete recordings from disk. The **▶ 3D Replay** view animates player movements and speaker pulses in an interactive 3D view, synchronized with the recorded audio (the browser loads the Three.js library from a public CDN, so it needs internet access).

---

## 📞 Ship-to-Ship Hailing & Calling Rules

The server handles hailing and private calling automatically, with no `.env` setting:
* **Range Rule:** A call can only start, and only stays connected, while both players are within 5,000 meters of each other, measured with the same zone rule as proximity (same shard, then same zone or same planet/system frame; see the [proximity rule](protocol.md#proximity-rule)). Otherwise the server ends the call and sends `out_of_range` to both clients. A player whose position is cleared (left the game world) also ends the call.
* **Busy States:** If the target is already dialing or in an active call, the server rejects the request with a `busy` status. A player who is already ringing or in a call cannot start another hail, and hailing yourself is refused.
* **Ring Timeout:** An unanswered hail ends automatically after 30 seconds.
* **Audio Routing:** The UDP audio server routes voice frames of type `Hail (0x04)` directly between the two peers, bypassing radio channels and proximity.

---

## ❓ Troubleshooting (FAQ)

### My friends cannot connect to my server!
* **Check your IP Address:** Make sure you gave them your public IP address.
* **Firewall blocks:** Ensure that ports `8888` (TCP and UDP) and `8889` (UDP) are allowed through the firewall. UDP `8888` is only used by the network diagnostics.
* **Port Forwarding:** If you are hosting the server from home, configure your router to forward TCP `8888`, UDP `8888` and UDP `8889` to the local IP address of the server machine.

### Players get "client version not supported"
* The server only accepts clients that speak a compatible network protocol version. Players must update XuruVOIP to the version matching the server. If the message says the *server* is outdated, update the server instead. See [Compatibility and Upgrading from 1.0.0-RC1](#-compatibility-and-upgrading-from-100-rc1).

### A player's name is refused
* Player names must be 3 to 32 characters long and may only contain letters (`A-Z`, `a-z`), digits, `_` and `-`. Names are not case-sensitive: `alice` and `Alice` are the same account.

### Players see a "server certificate changed" warning
* The client remembers your server's certificate the first time it connects (trust on first use[^tofu]). If you regenerated `cert.pem`/`key.pem` or moved the server without them, players will see this warning once.
* The server prints the certificate fingerprint at startup (`TLS certificate SHA-256 fingerprint`). Share it with your players so they can compare it with the one shown in the warning before accepting it.

### The Discord Bot is online but won't join channels.
* Ensure the bot has the `View Channels` and `Connect` permissions on the voice channel set in `XURUVOIP_DISCORD_CHANNEL_ID`.
* Verify the guild and channel IDs (Right-click in Discord, then **Copy Server ID** or **Copy Channel ID**).
* Check the server console for messages starting with `Discord Bridge:`.

[^tofu]: Trust on first use: the first certificate seen for a server is trusted and pinned; any later change is treated as a possible interception.

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
[gh-cli]: https://cli.github.com/
[attestations]: https://docs.github.com/en/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds
[semver]: https://semver.org/
[systemd-exec]: https://www.freedesktop.org/software/systemd/man/latest/systemd.exec.html
[nssm]: https://nssm.cc/
[go-dl]: https://go.dev/dl/
[go-embed]: https://pkg.go.dev/embed
[discord-dev]: https://discord.com/developers/applications
