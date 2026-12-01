# 🖥️ XuruVOIP Server Hosting & Configuration Guide

Welcome to the **XuruVOIP Server Guide**! This guide is written to help you set up, run, and customize your own voice server for you and your friends, without requiring any background in computer programming.

---

## 🌟 What is the XuruVOIP Server?

The **XuruVOIP Server** is a helper program that runs in the background (either on your gaming computer or on a separate machine). It behaves like a traffic controller:
1. It listens to client applications sending player positions, helmets, and volume settings.
2. It groups players together who are in the same zone or inside the same spaceship.
3. It relays voice data between nearby players and handles the radio repeaters.
4. It can optionally connect to Discord to bridge your in-game chat to a Discord channel.

---

## 🚀 Step 1: Starting the Server

The server is lightweight and does not have a complex interface.

1. **Download the Server:**
   * From the [GitHub releases page][releases], download `xuruvoip-server-windows-x64.exe` (Windows) or `xuruvoip-server-linux-x64` (Linux), and put it in a folder of your choice.
   * Optionally check the download: every release ships a `SHA256SUMS` file and a signed build provenance attestation (see [Verifying a download](#verifying-a-download)).
2. **Launch the Server:**
   * Double-click `xuruvoip-server-windows-x64.exe` (or run `./xuruvoip-server-linux-x64` on Linux).
   * A command window (black screen with text) will open. This means the server is running!
   * Keep this window open. If you close it, the server will shut down and disconnect everyone.
   * The server stores its data (`.env`, `xuruvoip.db`, `cert.pem`/`key.pem`, logs and recordings) in the folder it is started from, or in the folder set by the `XURUVOIP_DATA_DIR` environment variable.
   * On Linux, to run the server permanently in the background, see [Running as a Linux service (systemd)](#running-as-a-linux-service-systemd).

### Verifying a download

Each release includes a `SHA256SUMS` file covering all release assets, and GitHub [build provenance attestations][attestations] proving the files were built by the project's release workflow.

* Checksum (Linux): `sha256sum --check --ignore-missing SHA256SUMS`
* Checksum (Windows PowerShell): compare `(Get-FileHash .\xuruvoip-server-windows-x64.exe -Algorithm SHA256).Hash` with the matching line of `SHA256SUMS`.
* Provenance (requires the [GitHub CLI][gh-cli]): `gh attestation verify xuruvoip-server-linux-x64 --repo XuruDragon/XuruVOIP`

### Running as a Linux service (systemd)

The repository ships a hardened unit file, `server/xuruvoip.service`. It runs the server as a dedicated unprivileged `xuruvoip` user, with a read-only system and the data stored in `/var/lib/xuruvoip`.

```bash
# 1. Create the service account (no login shell, no home directory)
sudo useradd --system --no-create-home --home-dir /var/lib/xuruvoip --shell /usr/sbin/nologin xuruvoip

# 2. Install the binary (owned by root, not writable by the service)
sudo install -D -o root -g root -m 0755 xuruvoip-server-linux-x64 /opt/xuruvoip/xuruvoip-server-linux-x64

# 3. Install and start the service (systemd creates /var/lib/xuruvoip on first start)
sudo install -o root -g root -m 0644 xuruvoip.service /etc/systemd/system/xuruvoip.service
sudo systemctl daemon-reload
sudo systemctl enable --now xuruvoip

# 4. Check the status and the logs (the first start prints the generated tokens and the TLS fingerprint)
systemctl status xuruvoip
journalctl -u xuruvoip -f
```

* The settings file is `/var/lib/xuruvoip/.env`. Edit it with `sudo -u xuruvoip nano /var/lib/xuruvoip/.env` (or as root), then run `sudo systemctl restart xuruvoip`.
* The unit sets `XURUVOIP_DATA_DIR=/var/lib/xuruvoip`, which takes precedence over the `XURUVOIP_DATA_DIR` line of the `.env` file.
* To upgrade, replace `/opt/xuruvoip/xuruvoip-server-linux-x64` with the new release and run `sudo systemctl restart xuruvoip`. Your data in `/var/lib/xuruvoip` is kept.
* The default ports `8888` and `8889` need no special privilege. If you change them to a port below `1024`, add `AmbientCapabilities=CAP_NET_BIND_SERVICE` and `CapabilityBoundingSet=CAP_NET_BIND_SERVICE` to the unit.
* If you previously ran the server as `root` from `/opt/xuruvoip/server`, move its data files (`.env`, `xuruvoip.db`, `cert.pem`, `key.pem`, `recordings/`) to `/var/lib/xuruvoip` and run `sudo chown -R xuruvoip:xuruvoip /var/lib/xuruvoip` before starting the new unit.

---

## ⚙️ Step 2: Customizing Settings (The `.env` File)

You can customize how your server behaves by editing a simple settings file named `.env`.

### How to edit the settings:
1. Locate the file named `.env` in the server data folder (the folder the server was started from, `XURUVOIP_DATA_DIR` if set, or `/var/lib/xuruvoip` for the Linux service).
2. Right-click the `.env` file, select **Open With**, and choose **Notepad** (or any text editor).
3. Change the settings you want (see the list below).
4. Save the file (`Ctrl + S`) and close Notepad.
5. **Important:** Restart the server program for the changes to take effect.

### Key Settings Explained:

* **`XURUVOIP_PORT`** (default: `8888`): The main port number players will enter in their clients to connect.
* **`XURUVOIP_AUDIO_PORT`** (default: `8889`): The port used specifically for transmitting voice data.
* **Public mode from the admin portal:** clearing the server password from the admin portal makes the server public and saves `XURUVOIP_PUBLIC_SERVER=1`, so it stays public after a restart. Setting a password again switches it back to private.
* **`XURUVOIP_SERVER_PASSWORD`**: If you want to make your server private, write a password here. Anyone trying to connect will need to enter this password in their client app. /!\ You will also have to set the `XURUVOIP_PUBLIC_SERVER` variable to `0` to make the server private and the `XURUVOIP_SERVER_PASSWORD` variable usable.
* **`XURUVOIP_ADMIN_SERVER_PASSWORD`**: A separate password used exclusively to log in to the administrator web dashboard.
* **`XURUVOIP_SPATIAL_AUDIO`** (`1` = On, `0` = Off): Enables 3D audio. When on, voices are automatically panned left/right and sound quieter the further away players are from you in-game.
* **`XURUVOIP_ENABLE_INTERCOM`** (`1` = On, `0` = Off): Enables deck intercoms. When on, crew members inside the same spaceship can hear each other clearly even if they are in different rooms or lack line-of-sight.
* **`XURUVOIP_ENABLE_EVA_MUTING`** (`1` = On, `0` = Off): Vacuum muting. When on, if a player goes out into the vacuum of space (EVA) without putting their space suit helmet on, their microphone will be automatically muted to simulate lack of air for sound transmission.
* **`XURUVOIP_ENABLE_DISCORD_BRIDGE`** (`1` = On, `0` = Off): Toggles the Discord voice connection gateway.
* **`XURUVOIP_ENABLE_RADIO_REPEATERS`** (`1` = On, `0` = Off): Enables or disables the multi-hop radio repeater beacon system.
* **`XURUVOIP_ENABLE_SHIP_PA`** (`1` = On, `0` = Off): Enables or disables the ship-wide Public Address (PA) broadcast system.
* **`XURUVOIP_ENABLE_AAR_RECORDING`** (`1` = On, `0` = Off): Enforce global AAR voice recording capability (disabled by default). When enabled, administrators can toggle recording of specific proximity/channels/profiles via the Admin Dashboard.

---

## 🎙️ Step 3: Setting Up the Discord Voice Bridge

The server includes an optional feature called the **Discord Voice Bridge**. When enabled, players in-game can have their radio voices linked to a Discord voice channel, allowing players out-of-game to listen and communicate.

### How to configure it (Step-by-Step):

1. **Create a Discord Bot:**
   * Go to the [Discord Developer Portal](https://discord.com/developers/applications).
   * Click **New Application** and give it a name (e.g. `XuruVOIP Bridge`).
   * Go to the **Bot** tab on the left, click **Add Bot**, and confirm.
   * Under the bot settings, find **Token** and click **Copy**. Save this token!
   * Scroll down to **Privileged Gateway Intents** and enable **Guild Members Intent** and **Message Content Intent**.
2. **Invite the Bot to your Discord Server:**
   * Go to the **OAuth2** tab, then **URL Generator**.
   * Under **Scopes**, check `bot`.
   * Under **Bot Permissions**, check `Connect`, `Speak`, `Use Voice Activity`, and `Send Messages`.
   * Copy the URL at the bottom, paste it into your web browser, and invite the bot to your Discord server.
3. **Configure the Server Settings:**
   * Open your `.env` settings file in Notepad.
   * Set **`XURUVOIP_ENABLE_DISCORD_BRIDGE`** to `1`.
   * Paste your bot token into **`DISCORD_BOT_TOKEN`**.
   * Copy your Discord Server's ID (Right-click your server icon in Discord, click **Copy Server ID**) and paste it into **`DISCORD_GUILD_ID`**.
   * Set **`DISCORD_CHANNEL_MAPPINGS`** to define which radio channels map to which Discord voice channels.
     * *Example format:* `General:123456789012345678,SquadA:876543210987654321` (where the numbers are the Discord Voice Channel IDs).
   * Optionally, configure **Dynamic Frequency Tracking**:
     * Set **`XURUVOIP_DISCORD_DYNAMIC_TRACKING`** to `1` (enabled) or `0` (disabled, default).
     * Set **`XURUVOIP_DISCORD_LEADER_USERNAME`** to the in-game username of the leader you wish to track. When the leader (or any player with the `Command` or `Leader` profile) changes their active radio channel, the Discord voice bridge will dynamically move the bot/relay to mirror their new active frequency.
4. **Save and Restart:**
   * Save the `.env` file and restart the server program. The bot should now appear online in your Discord server and join voice channels automatically!

---

## 👑 Step 4: Accessing and Using the Admin Web Portal

The server hosts a web-based **Admin Portal** that allows administrators to manage channels, players, and enforce rules through a web browser.

### How to access the Admin page:
1. Open any web browser (Chrome, Edge, Firefox, etc.) on your PC.
2. In the address bar, type:
   * **`http://localhost:8888/admin`** (if you are on the same computer hosting the server).
   * **`http://[Your-Server-IP]:8888/admin`** (if you are accessing it from another computer).
   * *(Replace `8888` with the custom port number you specified in the `.env` file under `XURUVOIP_PORT` if you changed it)*.
3. **Log in:**
   * **Username & Password:** Enter your admin credentials. *(A default administrator account is created the first time the server is run. The credentials will be displayed in the server console window. to reset the admin password, you will have to edit or remove the server's database file `xuruvoip.db`.)*.
   * **Server Password:** Enter the token matching the **`XURUVOIP_ADMIN_SERVER_PASSWORD`** in your `.env` settings file.

### Admin Portal Capabilities:

Once logged in, the dashboard gives you complete control over your voice server:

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
  * **Ban Player:** Permanently block a player. You can choose to ban them by their username, their network **IP Address**, or their hardware **HWID** (preventing them from bypassing the ban by changing their account/IP).
  * **Delete Account:** Remove user profiles from the server database completely.
  * **Toggle Anonymous Mode:** Turn on global anonymous mode to hide usernames and protect player identities during open matches.
* **Admin Management:**
  * Create new administrator logins, remove existing ones, or update admin passwords.
  * Deleting an administrator or changing an administrator's password signs that administrator out of every open session, including your own if you change your own password.
  * If the admin portal runs behind a reverse proxy, the proxy must forward the original `Host` header; the live dashboard connection is refused when the browser origin does not match it.
* **AAR Archives (Mission Recording & Timeline):**
  * **Recording Controls:** Toggle voice recording dynamically for Proximity Chat, specific Radio Channels, or Audio Profiles.
  * **Interactive Voice Timeline:** Visually trace speaking blocks for each player on a graphical time canvas.
  * **Audio Segment Playback & 3D Playback Canvas:** Click on any timeline block or browse the segments list to play back `.ogg` voice clips directly in the browser, or permanently delete recordings from disk. You can also open the **▶ 3D Replay** visualizer to watch player movements and speaker pulses animated in real-time on an interactive 2D Canvas map, fully synchronized with the recorded audio.

## 📞 Ship-to-Ship Hailing & Calling Protocol

The server handles hailing and private calling automatically at the protocol level, requiring no additional `.env` settings:
* **Range Rule:** A call can only start, and only stays connected, while both players are in the same zone and within 5,000 meters of each other. Otherwise the server ends the call and sends `out_of_range` to both clients.
* **Busy States:** If the target is already dialing or in an active call, the server rejects the request with a `busy` status. A player who is already ringing or in a call cannot start another hail, and hailing yourself is refused.
* **Ring Timeout:** An unanswered hail ends automatically after 30 seconds.
* **Audio Routing:** The UDP audio server directly routes voice frames marked as `AudioTypeHail (0x04)` between calling peers, bypassing standard radio channels and proximity logic.

---

## ❓ Troubleshooting (FAQ)

### My friends cannot connect to my server!
* **Check your IP Address:** Make sure you gave them your public IP address (you can find it by searching "what is my IP" on Google).
* **Firewall blocks:** Ensure that ports `8888` (TCP and UDP) and `8889` (UDP) are allowed through your Windows Defender Firewall. UDP `8888` is only used by the network diagnostics.
* **Port Forwarding:** If you are hosting the server from home, you must configure your home router to forward TCP port `8888`, UDP port `8888` and UDP port `8889` to the local IP address of your gaming PC.

### Players get "client version not supported"
* The server only accepts clients that speak a compatible network protocol version. Players must update XuruVOIP to the version matching the server. If the message says the *server* is outdated, update the server instead.

### A player's name is refused
* Player names must be 3 to 32 characters long and may only contain letters (`A-Z`, `a-z`), digits, `_` and `-`. Names are not case-sensitive: `alice` and `Alice` are the same account.

### Players see a "server certificate changed" warning
* The client remembers your server's certificate the first time it connects. If you regenerated `cert.pem`/`key.pem` or moved the server, players will see this warning once.
* The server prints the certificate fingerprint at startup (`TLS certificate SHA-256 fingerprint`). Share it with your players so they can compare it with the one shown in the warning before accepting it.

### The Discord Bot is online but won't join channels.
* Ensure the bot has permission to see and join the specific voice channels you mapped in the settings.
* Verify that the Voice Channel IDs in your mappings are correct (Right-click the voice channel name in Discord and click **Copy ID**).
* Check the black server window for any error messages starting with `[Discord Bridge]`.

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
[gh-cli]: https://cli.github.com/
[attestations]: https://docs.github.com/en/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds
