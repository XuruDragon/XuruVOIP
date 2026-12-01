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
  <b>Übersetzungen:</b><br/>
  <a href="../README.md">English</a> •
  <a href="README.fr.md">Français</a> •
  <a href="README.de.md">Deutsch</a> •
  <a href="README.es.md">Español</a> •
  <a href="README.pt-BR.md">Português (Brasil)</a> •
  <a href="README.pt-PT.md">Português (Portugal)</a> •
  <a href="README.ja.md">日本語</a> •
  <a href="README.zh.md">简体中文</a>
</p>

<p align="center">
  <img src="../logo.png" alt="XuruVoip Logo" width="400" height="400" />
</p>

XuruVoip ist eine sichere, räumliche **3D-Sprachkommunikationssuite (VoIP)**, die speziell für **Star Citizen** entwickelt wurde. Sie besteht aus einem Go-Server und einem Windows-Client (WPF) mit integrierter Companion App (lokale Weboberfläche) sowie einem Elgato-Stream-Deck-Plugin.

### 🎯 Projektziel
Ziel von XuruVoip ist es, Star-Citizen-Events, Rollenspiel-Organisationen und taktischen Trupps ein **bisher unerreichtes Maß an akustischer Immersion und Bedienkomfort** zu bieten. Der Client liest Ihre Position aus dem Debug-Overlay, das das Spiel auf dem Bildschirm anzeigt (OCR[^ocr]), und bestätigt Ihre Sitzung, Ihren Helm und Quantum-Ereignisse anhand von `Game.log`. XuruVoip ordnet die Stimmen der Spieler anschließend im 3D-Raum an, simuliert Planetenatmosphären und Vakuum und leitet Schiffs- und taktische Kommunikation automatisch weiter.

---

### 🗺️ Inhaltsverzeichnis

| Abschnitt | Beschreibung |
| :--- | :--- |
| [📖 Ausführlicher Funktionsleitfaden](../doc/functionnalities.md) | Technische und anwenderbezogene Erklärung der 40 implementierten Funktionen. |
| [📖 Nichttechnische Benutzerhandbücher](#-nichttechnische-benutzerhandbücher) | Schritt-für-Schritt-Anleitungen für Client, Server und Stream Deck sowie die Protokollreferenz. |
| [🔄 Kompatibilität und Upgrade](#-kompatibilität-und-upgrade-von-100-rc1) | Was sich beim Upgrade von 1.0.0-RC1 ändert. |
| [📸 Screenshots und Benutzeroberfläche](#-screenshots-und-benutzeroberfläche) | Client-Fenster, Admin-Portal und Einstellungen. |
| [🗂️ Projektstruktur](#️-projektstruktur) | Aufbau des Repositorys und Aufgaben der Ordner. |
| [⚙️ Systemarchitektur](#️-systemarchitektur) | Wie Client, Server und externe Geräte miteinander kommunizieren. |
| [💡 Überblick über die Kernfunktionen](#-überblick-über-die-kernfunktionen) | Zusammenfassung der 40 Raumklang-, Funk- und Integrationsfunktionen. |
| [🛠️ Client installieren](#️-client-installieren) | Installation über winget, MSI und portables ZIP. |
| [🖥️ XuruVoip-Server (Go)](#️-xuruvoip-server-go) | Schnellstart des Servers, Ports und Links zum Hosting-Leitfaden. |
| [📱 Companion App und Stream Deck](#-integration-von-companion-app-und-stream-deck) | Smartphone-Dashboard und Stream-Deck-Plugin. |

---

## 📖 Nichttechnische Benutzerhandbücher

Wenn Sie keine Informatikkenntnisse haben, erklären Ihnen diese Anleitungen alles Schritt für Schritt:

* 📖 **[Ausführlicher Funktionsleitfaden](../doc/functionnalities.md)**: Wie jede Funktion arbeitet, wie Sie sie verwenden und wofür sie nützlich ist.
* 🎮 **[Client-Handbuch](../doc/client_guide.md)**: Installation des Clients, Positionserfassung unter Star Citizen 4.10, Audiogeräte, Push-to-Talk, Registerkarten der Einstellungen, Companion App und Fehlerbehebung.
* 🖥️ **[Server-Konfigurationshandbuch](../doc/server_guide.md)**: Hosten eines Servers, Firewall-Ports, Linux- und Windows-Dienste, die Einstellungsdatei `.env`, die Discord-Sprachbrücke und das Admin-Portal.
* 🎛️ **[Stream-Deck-Plugin-Handbuch](../doc/streamdeck_guide.md)**: Installation des Plugins, die 32 Aktionen und die vorgefertigten Profile.
* 🔌 **[Netzwerkprotokoll](../doc/protocol.md)**: Übertragungsformat zwischen Client und Server (Positions-WebSocket, UDP-Audiopakete, Versionsaushandlung, Zertifikatsvertrauen) und die lokale Companion-API.

---

## 🔄 Kompatibilität und Upgrade von 1.0.0-RC1

Version 1.0.0-RC2 und neuer verwenden das **Netzwerkprotokoll v2**, das nicht mit 1.0.0-RC1 kompatibel ist:

* **Aktualisieren Sie Server, alle Clients und das Stream-Deck-Plugin gemeinsam.** Ein Server weist Clients mit einer anderen Protokollversion ab (`unsupported_version`), und ein Client meldet `server_outdated`, wenn der Server älter ist. Das Stream-Deck-Plugin von RC1 wird von neueren Clients abgelehnt.
* **Vorabversionen sind nicht über winget verfügbar.** Installieren Sie 1.0.0-RC2 und andere Vorabversionen von der [Release-Seite][releases] (MSI oder ZIP).
* **Die Client-Einstellungen werden automatisch migriert:** Passwörter und das Companion-Token werden mit Windows DPAPI[^dpapi] verschlüsselt, die Positionsquelle wird einmalig auf OCR umgestellt (Star Citizen 4.10 schreibt keine Koordinaten mehr in `Game.log`), und Smartphones müssen den Zugriff aus dem lokalen Netzwerk erneut aktivieren und den neuen QR-Code scannen.
* **Die Serverdaten bleiben erhalten** (`.env`, Datenbank, Zertifikat, Aufnahmen). Der Linux-Dienst läuft jetzt unter einem eigenen Benutzer mit seinen Daten in `/var/lib/xuruvoip`, und Audio verwendet UDP `8889` (TCP `8889` wird nicht mehr genutzt).
* **Spielernamen** müssen 3 bis 32 Zeichen lang sein: Buchstaben, Ziffern, `_` und `-`.

Details: [Client-Handbuch](../doc/client_guide.md#-compatibility-and-upgrading-from-100-rc1), [Server-Handbuch](../doc/server_guide.md#-compatibility-and-upgrading-from-100-rc1), [Stream-Deck-Handbuch](../doc/streamdeck_guide.md#-compatibility-and-upgrading-from-100-rc1).

---

## 📸 Screenshots und Benutzeroberfläche

Die Client-Screenshots stammen aus einer früheren Version: Das aktuelle Einstellungsfenster hat zehn Registerkarten (siehe [Client-Handbuch](../doc/client_guide.md#️-settings-window-overview)) und verwendet standardmäßig die Positionsquelle OCR.

<details>
<summary>📸 Klicken Sie hier, um die Screenshots anzuzeigen</summary>

### 1. Hauptfenster des Clients
![Hauptfenster des Clients](../screenshots/main.png)

### 2. Registerkarte Audio (Steuerung des 3D-Raumklangs)
![Registerkarte Audio](../screenshots/audio.png)

### 3. Registerkarte Allgemein (Sprache und Auswahl von Game.log)
![Registerkarte Allgemein](../screenshots/general.png)

### 4. Registerkarte Verbindung
![Registerkarte Verbindung](../screenshots/connection.png)

### 5. Registerkarte Tastenkürzel
![Registerkarte Tastenkürzel](../screenshots/hotkeys.png)

### 6. Registerkarte Overlay (Vulkan- und DirectX-HUD)
![Registerkarte Overlay](../screenshots/overlay.png)

### 7. Registerkarte OCR (Positionsquelle; gezeigt mit dem Game.log-Leser, der nur bis Star Citizen 4.9 funktioniert)
![Registerkarte OCR](../screenshots/ocr.png)

### 8. Anmeldeseite des Admin-Webportals
![Anmeldeseite des Admin-Webportals](../screenshots/admin_login.png)

### 9. Dashboard des Admin-Webportals
![Dashboard des Admin-Webportals](../screenshots/admin_dashboard.png)

### 10. Spieler im Admin-Webportal
![Spieler im Admin-Webportal](../screenshots/admin_players_list.png)

### 11. Administratorliste im Admin-Webportal
![Administratorliste im Admin-Webportal](../screenshots/admin_admin_list.png)

### 12. Sperrliste im Admin-Webportal
![Sperrliste im Admin-Webportal](../screenshots/admin_ban_list.png)

</details>

---

## 🗂️ Projektstruktur

- **/server**: Go-Server. `voip/core` (Zustand, Näheregel, Konfiguration, Sicherheit), `voip/position` (sicherer WebSocket für Positionen), `voip/audio` (UDP-Audio-Relay, Discord-Brücke, Aufnahmen), `voip/admin` (Admin-Portal; seine Seiten in `voip/admin/web` werden mit `go:embed` eingebettet). `xuruvoip.service` ist die gehärtete systemd-Unit.
- **/client**: Windows-WPF-Client (.NET 9). `Composition/AppComposition.cs` ist der Composition Root, der die Dienste und Controller erzeugt; `Controllers/` enthält Positionserfassung, Tastenkürzel, Rufe (Hails), Funk und den Zustand entfernter Spieler; `Services/` enthält Audio, OCR, Netzwerk, Companion-Server und weitere Dienste; `Resources/Companion/dashboard.html` ist das Companion-Dashboard, das in die ausführbare Datei eingebettet ist.
- **/streamdeck**: Stream-Deck-Plugin (TypeScript) und Profilgenerator.
- **/doc**: Benutzerhandbücher und Protokollreferenz.

---

## ⚙️ Systemarchitektur

Der Client sendet Positionen über einen sicheren WebSocket und Sprache über UDP. Das Stream-Deck-Plugin und das Smartphone-Dashboard kommunizieren ausschließlich mit dem lokalen HTTP-Server des Clients.

```mermaid
graph TB
    subgraph GAME ["Star Citizen (gleicher PC)"]
        OVL["Debug-Overlay r_DisplayInfo"]
        LOG["Game.log"]
    end

    subgraph CLIENT ["XuruVoip-WPF-Client"]
        direction TB
        subgraph POS ["Positionserfassung"]
            OCR["Tesseract-OCR, mehrere Durchläufe"]
            GLC["Game.log-Bestätigung: Shard, Verlassen des Spiels, Helm, Quantum-Ankunft"]
            QT["Quantensprung-Erkennung"]
            PTC["Controller für die Positionserfassung"]
        end
        subgraph CAP ["Aufnahme"]
            MIC["Mikrofon"] --> VAD["PTT oder WebRTC-VAD mit Nachlaufzeit"]
            VAD --> FX["Noise Gate, Stimmverzerrer, Helm- und Flüsterfilter"]
            FX --> ENC["Opus-Encoder"]
        end
        subgraph PLAY ["Wiedergabe"]
            JB["Jitter-Puffer und Opus-Decoder"] --> DSP["Funk-, Okklusions-, Hall-, PA- und Intercom-Effekte"]
            DSP --> SPA["3D-Panning oder HRTF, Distanzdämpfung"]
            SPA --> MIX["Mixer und Limiter"]
            MIX --> OUT["Ausgabegerät"]
        end
        HUD["HUD-Overlay: Radar, Untertitel, Whisper-Spracherkennung"]
        COMP["Companion-HTTP-Server, 127.0.0.1:8891"]
        TEL["UDP-Telemetrie, 127.0.0.1:8895"]
        WS["Positions-WebSocket-Client"]
        UDP["Audio-UDP-Client"]
    end

    subgraph SERVER ["XuruVoip-Go-Server"]
        HUB["Positions-Hub: Authentifizierung, Näheregel, Rufe, Intercoms"]
        AUD["UDP-Audio-Relay"]
        DB["SQLite-Datenbank"]
        ADM["Admin-Webportal /admin"]
        DBR["Discord-Sprachbrücke"]
    end

    OVL -->|"Bildschirmaufnahme"| OCR
    LOG -->|"Log-Verfolgung"| GLC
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
    DISC["Discord-Sprachkanal"] <--> DBR
    SD["Stream-Deck-Plugin"] -->|"HTTP-Abfrage jede Sekunde"| COMP
    PHONE["Smartphone-Browser"] -->|"HTTP mit Zugriffstoken, nach Freigabe"| COMP
    BROWSER["Browser des Administrators"] -->|"HTTPS, TCP 8888"| ADM
    TEL --> SIM["Sim-Pit-Hardware"]
```

* **Positionsquelle:** OCR des Overlays `r_DisplayInfo` ist unter Star Citizen 4.10 die einzige Positionsquelle. `Game.log` bestätigt die Sitzung (Shard, Verlassen der Spielwelt) und liefert Helm- und Quantum-Ankunftsereignisse; der Game.log-Positionsleser funktioniert nur bis Star Citizen 4.9.
* **Näheregel:** Der Server vergleicht Spieler auf demselben Shard, in derselben Zone oder im selben Planeten- bzw. Systembezugssystem ([Protokollreferenz](../doc/protocol.md#proximity-rule)). Radar, Companion-Karte und Anrufziele verwenden dieselbe Regel.
* **Interner Aufbau des Clients:** `AppComposition` erzeugt alle Dienste und Controller per Konstruktorinjektion; das Haupt-ViewModel hält den UI-Zustand und delegiert an die Controller.

---

## 💡 Überblick über die Kernfunktionen

Der [Ausführliche Funktionsleitfaden](../doc/functionnalities.md) beschreibt jede Funktion; das [Client-Handbuch](../doc/client_guide.md) erklärt, wo Sie sie aktivieren.

### 1. 3D-Raumklang in Echtzeit
* **Dynamisches Stereo-Panning:** Projiziert die Koordinaten des entfernten Sprechers auf die Richtungsvektoren Vorwärts und Rechts des Zuhörers, um das Links/Rechts-Panning mit einer Formel konstanter Leistung zu berechnen.
* **Auflösung der Vorne-Hinten-Mehrdeutigkeit:** Senkt die Lautstärke um 25 %, wenn ein Sprecher hinter dem Zuhörer steht.
* **Distanzabfall:** Näherungsstimmen werden mit zunehmender Entfernung linear leiser (bis null bei 50 Metern, im Flüstermodus bei 10 Metern).
* **Zonenhierarchie und Shards:** Spieler in benachbarten Zonen desselben Planeten oder Systems werden in diesem gemeinsamen Bezugssystem verglichen; Spieler auf unterschiedlichen Spielserver-Shards sind nie in Hörweite.

### 2. Ortsabhängige Akustik und Okklusion in Schiffen und Bunkern
* **Okklusion durch Decks und Wände:** Befinden sich Spieler auf unterschiedlichen Decks (z. B. Carrack, Hercules) oder in unterschiedlichen Räumen (z. B. Bunker), werden ein Tiefpassfilter (Grenzfrequenzen von 300 Hz bis 900 Hz) und eine Lautstärkedämpfung angewendet.
* **Umgebungshall:** Nutzt Schlüsselwörter im Zonennamen, um Halleinstellungen für **Höhlen**, **Bunker** und **Hangars** anzuwenden.

### 3. Atmosphärensimulation für Helm und EVA
* **Stummschaltung bei EVA:** Der Server leitet keine Näherungssprache mehr für Spieler weiter, deren Zone als offener Weltraum erkannt wird, sodass diese Funkkanäle verwenden müssen.
* **Visier-Atemgerät:** Simuliert den Luftdruck bei geschlossenem Visier: Ein tieffrequentes Atemgeräusch und das Brummen des Anzuglüfters auf zwei Frequenzen (50 Hz + 100 Hz) werden dem Mikrofonsignal hinzugefügt.
* **Automatische Visiersynchronisation:** Liest die Helmzeilen in `Game.log` (die Star Citizen 4.10 weiterhin schreibt), um zu erkennen, wann ein Helm aufgesetzt oder abgenommen wird. Eine Schaltfläche **Erkennen** in der Registerkarte **Allgemein** findet Ihre Star-Citizen-`Game.log` (LIVE, dann PTU und EPTU).

### 4. Sci-Fi-Stimmverzerrer und Anzugmodulatoren
* **Echtzeit-DSP-Filter:** Tonhöhenverschiebung im Zeitbereich, Flanger, Ringmodulation, weiche tanh-Sättigung und Bitcrushing.
* **Atmosphärische Voreinstellungen:** Stimmprofile **Alien**, **Cyborg**, **Robotic** oder **Pitch Shift** (0,5x bis 2,0x).
* **Eigene Modulator-Schieberegler:** Feineinstellung von Tonhöhe, Frequenz und Mischung der Ringmodulation, Tiefe, Rate und Rückkopplung des Flangers sowie der Bitcrush-Einstellungen.

### 5. Immersive Funkverschlechterung und Signaltöne
* **Bandpassfilterung:** Bildet Funkfilter mit unterer und oberer Grenzfrequenz auf Funkkanälen oder bei geschlossenem Anzugvisier nach.
* **Verschlechterung des Funksignals:** Verengt das Frequenzband und mischt Rauschen bei, je näher die Entfernung an die Grenze der Funkreichweite kommt.
* **Akustische Funksignaltöne:** Spielt beim Senden auf Funkkanälen Signaltöne beim Drücken und Loslassen der Taste, mit vier Profilen (Military, Industrial, Alien, Vintage) und einem eigenen Designer.
* **Funkverzögerung abhängig von planetaren Entfernungen:** Simuliert die Signallaufzeit ($\approx 3.3\text{ ms}$ pro Kilometer, bis zu 3000 ms).
* **Eigene PTT-Signaltöne:** Verwendet Ihre eigenen WAV/MP3-Dateien (`radio_key_down` und `radio_key_up`) aus dem Ordner `Resources/`.

### 6. Automatisches Schiffs-Intercom
* **Fahrzeug-Intercom-Kanäle:** Beim Einsteigen in ein Fahrzeug werden Spieler automatisch für einen dynamischen Funkkanal `Intercom_<ContainerID>` angemeldet.
* **Pilotenvorrang (Ducking):** Sendet ein Spieler in einem Cockpit oder auf einem Fahrersitz über das Intercom, wird anderes Näherungsaudio um 85 % abgesenkt.
* **Dynamische Intercom-Verschlechterung:** Intercom-Kanäle verschlechtern sich je nach Fahrzeugzustand (standardmäßig deaktiviert, jeder Teileffekt lässt sich einzeln schalten):
  * **Schildtreffer:** Rauschstöße und Knistern (2,5 Sekunden).
  * **Kritische Energie:** Niederspannungsbrummen, Soft-Clipping-Verzerrung und tiefere Tonhöhe.
  * **Quantensprung:** Kammfilter-Flanger/Phaser-Sweep und hochfrequentes Pfeifen.
  * *Star Citizen 4.10: Der Quantensprung beginnt, wenn die per OCR ermittelte Geschwindigkeit im Planeten- oder Sternsystem-Bezugssystem bei zwei aufeinanderfolgenden Aufnahmen 5.000 km/s übersteigt, und endet mit der Game.log-Zeile `Quantum Drive Arrived` (Rückfallebenen: Geschwindigkeit wieder unter 1.000 km/s, 10-Minuten-Timeout, Verlassen der Spielwelt). Die Log-Muster für Schildtreffer und kritische Energie sind unter Star Citizen 4.10 nicht verifiziert.*
* **Aufräumverzögerung:** Der Server löscht einen Intercom-Kanal 5 Minuten, nachdem der letzte Spieler das Schiff verlassen hat.

### 7. Vulkan-kompatibles HUD-Overlay und taktisches 2D-Radar
* **Klickdurchlässiges Win32-Overlay:** Ein randloses HUD-Overlay mit VoIP-Verbindungen, Kanälen und Sprechstatus (Star Citizen im randlosen Fenstermodus).
* **Interaktive HUD-Anpassung:** Design (Aegis, Anvil, Drake, RSI, Origin), Position und sichtbare Elemente (Mini-Radar, Sprecherliste, Verbindungskopfzeile) über die Einstellungen oder die Companion App.
* **Intercom-Statusanzeige:** Zeigt `⚡ INTERCOM: STATIC BURST`, `⚡ INTERCOM: POWER LOSS` oder `⚡ INTERCOM: QUANTUM WAVE`, solange ein Intercom-Effekt aktiv ist.
* **Taktisches Mini-Radar:** Ein nach Ihrer Blickrichtung ausgerichtetes Radar mit den Spielern, die Sie in der Nähe hören, und pulsierenden Ringen um die Sprecher.
* **3D-Höhenanzeigen:** Zeigt vertikale Richtungspfeile und Höhenunterschiede (z. B. `Bob (▲ 12m)`), wenn der vertikale Abstand 2 Meter oder mehr beträgt.
* **Untertitel per Spracherkennung:** Transkribiert eingehendes Audio mit einem Offline-Whisper-Modell (`ggml-tiny.bin`) zu HUD-Untertiteln.

### 8. Freihändige PTT-Sprachbefehle
* **Drücken zum Befehlen:** Solange Sie die **Sprachbefehl-Taste (PTT)** gedrückt halten, wird Ihre ausgehende Stimme unterdrückt und der Befehl aufgezeichnet; beim Loslassen wird er lokal mit dem Whisper-Modell transkribiert.
* **Unterstützte Befehle:** Visier/Helm, Mikrofon-Stummschaltungen, Auswahl des Funkkanals, Voreinstellungen des Stimmverzerrers, 34 simulierte Schiffssteuerungen, Screenshot und Sprachmakros. Die vollständige Liste steht in der [Sprachbefehlsreferenz](../doc/functionnalities.md#voice-commands-reference).
* **Mehrsprachige Schlüsselworterkennung:** Englisch, Französisch, Deutsch, Spanisch, Portugiesisch, Japanisch und Chinesisch.
* **Konfidenzschwellenfilter:** Ein Schieberegler filtert Treffer mit geringer Konfidenz heraus.
* *Standardmäßig deaktiviert; beim Aktivieren wird das Offline-Whisper-Modell (ca. 75 MB) heruntergeladen und vor der Verwendung anhand von Größe und SHA-256 geprüft.*

### 9. Companion App und REST-API
* **Lokaler HTTP-Webserver:** Stellt das Dashboard auf einem konfigurierbaren Port bereit (standardmäßig `8891`, standardmäßig deaktiviert), nur auf `127.0.0.1`, sofern der Zugriff aus dem lokalen Netzwerk nicht aktiviert ist.
* **Zugriff per Smartphone:** Nur nach ausdrücklicher Freigabe; Geräte im lokalen Netzwerk müssen das Zugriffstoken der Installation vorlegen, das im vom Client angezeigten QR-Code enthalten ist.
* **Dashboard:** Registerkarten Steuerung, HUD, Karte und Netzwerk, um Stummschaltungen, Kanäle, Helm, Stimmverzerrer und mehr von einem Smartphone oder einem zweiten Bildschirm aus zu schalten.
* **REST-API:** `GET /api/status` und `POST /api/action`, mit dem Header `X-XuruVoip-Client` bei jeder Anfrage ([Companion-API](../doc/protocol.md#4-companion-api-local-http)).

### 10. Stream-Deck-Plugin
* **Stream-Deck-Aktionspaket:** 32 Aktionen (28 Tasten und 4 Drehregler für Stream Deck +) für Mikrofon- und Audio-Stummschaltungen, Helm, Funkkanäle, PA, Rufe, Umschalter und Telemetrie.
* **Dynamische Tastensymbole:** Das Plugin fragt jede Sekunde die lokale Companion-HTTP-API des Clients ab und aktualisiert die Tastenzustände; es läuft auf demselben PC und benötigt kein Zugriffstoken.
* **Live-Frequenztitel:** Zeigt den Namen des aktiven Funkkanals auf der Taste an.

### 11. Discord-Sprachbrücke
* **Bidirektionales Audio-Relay:** Leitet die Kommunikation zwischen einem Funkkanal des Servers und einem Discord-Sprachkanal weiter.
* **Zuordnung der Spitznamen:** Zeigt Discord-Sprecher im Spiel mit ihrem Spitznamen auf dem Discord-Server an.
* **Dynamische Frequenzverfolgung:** Folgt optional dem aktiven Kanal eines konfigurierten Anführers oder von Spielern mit dem Profil Command/Leader.

### 12. Sicherheit, Log-Rotation und Canvas-Radar im Admin-Bereich
* **Härtung des Servers:** Ratenbegrenzung, Sperre nach fehlgeschlagenen Anmeldungen, Spielerlimit, Schreibwarteschlangen pro Verbindung, Wiederherstellung nach Abstürzen, Eingabevalidierung und Admin-Sitzungen, die nach 2 Stunden ablaufen und widerrufen werden, wenn ein Administrator gelöscht wird oder sein Passwort ändert.
* **Vertrauenswürdige Verbindungen:** TLS mit Zertifikats-Pinning bei der ersten Verwendung[^tofu] im Client und Versionsaushandlung vor der Authentifizierung.
* **Tägliche Log-Rotation:** Archivierung der Logs beim Start, wobei nur die 5 neuesten Logs behalten werden.
* **Admin-Dashboard:** Echtzeit-Weboberfläche für Administratoren mit interaktiver 2D-Radarkarte (Zoom, Verschieben, Spielerspuren).

### 13. Stimmverzerrung durch G-Kräfte und körperliche Anstrengung
* **Seit Star Citizen 4.10 nicht verfügbar:** `Game.log` enthält keine G-Kraft- oder Ausdauerwerte mehr, daher ist die Einstellung im Client ausgegraut. Der Effekt selbst bleibt erhalten und reagiert weiterhin auf die manuellen Werte aus der Companion App und dem Stream-Deck-Drehregler.
* **Tremolo und Tonhöhenverschiebung:** Bei hohen G-Kräften wird das ausgehende Audio mit einem Tremolo (4 bis 10 Hz, bis zu 40 % Tiefe) moduliert und in der Tonhöhe abgesenkt (von 1,0 bis 0,85).
* **Schweres Atmen:** Überlagert ein Keuch- und Atemgeräusch, das dem Anstrengungsgrad folgt.

### 14. Taktisches Funk-Relay und Multi-Hop-Repeater-Baken
* **Multi-Hop-Signalweiterleitung:** Spieler können den Bakenmodus (**Als Funk-Repeater-Bake fungieren**) einschalten, um als Funk-Repeater zu dienen. Sind zwei Spieler außerhalb der direkten Funkreichweite (über 1500 m), berechnet der empfangende Client mit dem Dijkstra-Algorithmus den kürzesten Weg über die aktiven Repeater.
* **Verschlechterung nach dem schwächsten Hop:** Eine weitergeleitete Übertragung (bis zu 8000 m) wird nach ihrem schlechtesten Hop statt nach der Luftlinienentfernung verschlechtert.
* **Dynamischer Zustand:** Die Repeater-Zustände werden über den Positions-WebSocket des Servers synchronisiert.

### 15. Schiffsweite Durchsageanlage (PA)
* **Schiffsweite Audioübertragung:** Überträgt Sprachdurchsagen an alle Besatzungsmitglieder im selben Fahrzeug (`ContainerID`) und auf demselben Shard.
* **PA-DSP und Klaxon-Signal:** PA-Übertragungen umgehen lokale Nähe und Funk-Stummschaltungen, werden mittig wiedergegeben, beginnen mit einem Sci-Fi-Signalton und verwenden einen Megafonfilter mit Schiffshall.

### 16. Telemetrie für externe Hardware (Sim-Pit-UDP-Synchronisation)
* **UDP-Synchronisation in Echtzeit:** Wenn aktiviert, sendet der Client alle 100 ms seinen VoIP- und Helmzustand als JSON an `127.0.0.1:8895` (Port konfigurierbar).
* **Telemetrie-Nutzdaten:** Enthält Sendezustände (`IsTransmittingProximity`, `IsTransmittingRadio`), Empfangszustände (`IsReceivingProximity`, `IsReceivingRadio`), den Visierzustand (`HelmetVisorDown`), den aktiven Kanal und die aktuelle Zone.
* **Bereit für die Hardware-Integration:** Für Arduino-LEDs, Sim-Pit-Anzeigen und andere eigene Hardware.

### 17. Simulation der planetaren Atmosphärendichte
* **Skalierung der Reichweite:** Die Nähereichweiten werden anhand der Atmosphärendichte des Planeten skaliert (z. B. 3,5x schnellerer Abfall auf Cellin, 0,75x langsamerer Abfall auf Crusader), basierend auf dem Zonennamen.
* **Dämpfung in dünner Atmosphäre:** Im Freien auf Monden mit dünner Atmosphäre werden Stimmen mit einem Tiefpassfilter gedämpft (z. B. 800 Hz auf Cellin).
* **Ausnahme in Druckkabinen:** Wird in Schiffskabinen, Einrichtungen und Stationen umgangen. Standardmäßig deaktiviert.

### 18. Sprachaufzeichnung nach dem Einsatz und AAR-Portal
* **Ogg/Opus-Container ohne Mehraufwand:** Speichert Opus-Pakete direkt in im Browser abspielbaren `.ogg`-Dateien, ohne serverseitige Transkodierung.
* **Vom Administrator gezielte Aufnahme:** Nimmt nur die im Admin-Portal aktivierten Ziele (Nähe, Funkkanal oder Profil) auf (erfordert `XURUVOIP_ENABLE_AAR_RECORDING=1`).
* **Canvas-Aktivitätszeitleiste:** Zeigt Sendezeiträume auf einer Zeitleiste; Administratoren können Ausschnitte abspielen oder löschen.

### 19. Ruf- und Anrufsystem von Schiff zu Schiff
* **Privatanrufe:** Direkte private Anrufe zwischen Spielern innerhalb von 5.000 m (gleicher Shard, gleiche Zone oder gleiches Planeten- bzw. Systembezugssystem).
* **Freihändige Sprachübertragung im Anruf:** Während eines Anrufs wird die Stimme automatisch gesendet, ohne Push-to-Talk.
* **Wähltöne:** Synthetisierter Wählton, Klingeln sowie Verbindungs- und Trennungstöne.

### 20. Übersetzte Echtzeit-Untertitel im Visier-HUD
* **Dynamischer Phrasenübersetzer:** Übersetzt gängige Militär- und Flugphrasen eingehender Stimmen zwischen 7 Sprachen.
* **Präfix der HUD-Untertitel:** Zeigt den übersetzten Text im HUD an, mit dem Präfix `[FROM -> TO]`.
* **Whisper-Laden bei Bedarf:** Lädt das Whisper-Modell bei Bedarf im Hintergrund herunter.

### 21. Binauraler HRTF-Raumklang
* **Physikalische Ohrsimulation:** Simuliert die Abschattung durch den Kopf mithilfe von ITD (interauraler Laufzeitunterschied) und einer ILD-Tiefpassdämpfung (interauraler Pegelunterschied).
* **Stereokompatibilität:** 3D-Audiohinweise über gewöhnliche Stereokopfhörer.

### 22. 3D-Spektrogramm im Visier-HUD
* **FFT-Telemetrie-Overlay:** Berechnet in Echtzeit 64-Punkt-FFTs der eingehenden Stimmen.
* **Dynamische HUD-Visualisierung:** Zeigt 8 Spektralbänder neben den aktiven Sprechern im HUD an.

### 23. Sprachgesteuerte Schiffssteuerung
* **Umsetzung von Sprache in Tastenbelegungen:** Gleicht Sprachbefehle (z. B. „open doors“) mit Wörterbüchern in 7 Sprachen ab.
* **Direkte Tastenanschläge:** Simuliert Tastendrücke mit der Win32-API `keybd_event` (50 ms gehalten, mit Modifikatoren) und verwendet dabei die in der Registerkarte **Tastenkürzel** festgelegten Tasten.

### 24. Serverseitige 3D-Wiedergabe von AARs
* **Protokollierung der Koordinaten:** Während der Aufnahme protokolliert der Server alle 500 ms die Koordinaten und Zonen der Spieler in einer Datei `<session_id>_positions.jsonl`.
* **Synchronisierte WebGL-3D-Wiedergabe:** Zeigt den 3D-Pfad und Sprechimpulse in einer interaktiven Three.js-Ansicht, synchronisiert mit dem aufgezeichneten Audio.

### 25. Integrierte Anzeige des Untertitelverlaufs
* **Untertitel-Registerkarte:** Die Konsole des Hauptfensters hat neben der Systemkonsole eine Registerkarte **SPRACHUNTERTITEL**.
* **Untertitelverlauf:** Listet bis zu 30 frühere Untertitel und Sprachbefehle mit Zeitstempel und Absender auf.

### 26. Kalibrierungsassistent für Whisper-Sprachbefehle
* **Unterdrückte Simulation:** Während der Kalibrierung werden simulierte Tastenanschläge und Client-Aktionen blockiert, sodass Befehle gefahrlos getestet werden können.
* **Treffer in Echtzeit:** Zeigt den transkribierten Text, den Konfidenzwert und den erkannten Befehl im Einstellungsfenster an.

### 27. Flüstermodus (Tarnkommunikation) mit 10-m-Näherungsgrenze
* **Nähereichweite von 10 m:** Begrenzt die Nähereichweite auf Client und Server auf **10,0 m**.
* **Optimiertes Flüster-DSP:** Schaltet den VAD in seinen hochwertigen Modus, erhöht die Aufnahmeverstärkung um **+6 dB (2,0x)** und wendet einen **Hochpassfilter bei 400 Hz** an.
* **Umschalten:** Globales Tastenkürzel **Alt + W** (konfigurierbar), die Einstellungen, die Companion App oder das Stream Deck; das Ereignisprotokoll bestätigt die Änderung.

### 28. Sprachgesteuerte Screenshots im Spiel
* **Freihändiger Screenshot-Befehl:** Erkennt lokalisierte Screenshot-Befehle (z. B. englisch `"take screenshot"`, französisch `"capturer ecran"`).
* **Aufnahme des aktiven Fensters:** Nimmt das Star-Citizen-Fenster mit GDI+ `CopyFromScreen` auf.
* **Speichern und HUD-Blitz:** Speichert PNG-Dateien (`sc_screenshot_*.png`) unter `Bilder\XuruVOIP` (Ausweichordner `%LOCALAPPDATA%\XuruVoip\Screenshots`) und lässt einen grünen Rahmen im HUD-Overlay aufblitzen.

### 29. Anzeige für Mikrofonübersteuerung im Visier-HUD
* **Übersteuerungsprüfung in Echtzeit:** Untersucht die aufgenommenen Samples vor dem Begrenzen.
* **Haltezeit von 800 ms:** Bleibt 800 ms aktiv, nachdem ein Sample die 16-Bit-Grenzen erreicht hat.
* **Warnung im HUD-Overlay:** Zeigt einen roten Rahmen um das HUD-Overlay, solange sie aktiv ist (und `CLIP!` auf der Sprachbefehl-Taste des Stream Decks).

### 30. Eigener Funk-Squelch und Tongenerator
* **Signalton-Profile:** Funk-Signalton-Profile Military, Industrial, Alien, Vintage und Custom.
* **Synthetisierte Parameter:** Schieberegler für Tonfrequenz, Tondauer und Squelch-Dauer sowie ein Designer für eigene Signaltöne (Wellenform, Frequenz-Sweep, Attack/Decay).

### 31. Lokaler Diagnosemodus mit Sprachrückführung
* **Latenztestmodus:** Leitet Ihr verarbeitetes Mikrofonsignal zurück auf Ihre Kopfhörer.
* **Verzögerung von 200 ms:** Gibt es mit 200 ms Verzögerung wieder, um Netzwerklatenz zu simulieren und Rückkopplungen zu vermeiden.

### 32. OLED-Kontrastdesign der Companion App
* **Reiner Schwarzmodus:** Stellt das Companion-Dashboard auf ein flaches schwarzes Design (`#000000`) um.
* **Speicherung des Designs:** Speichert die Auswahl im `localStorage` des Browsers.

### 33. Noise-Gate-DSP
* **RMS-Schwellenwert:** Schaltet aufgenommene Audioframes unterhalb eines konfigurierbaren Schwellenwerts (standardmäßig -45 dB) vor der Übertragung stumm.

### 34. Einrastmodus für Push-to-Talk (PTT)
* **Senden per Umschalter:** Ein Druck auf die PTT-Taste öffnet die Übertragung, bis dieselbe Taste erneut gedrückt wird.

### 35. Barrierefreiheit durch Sprachausgabe (TTS)
* **Lokale Sprachsynthese:** Liest Untertitel und Anrufansagen lokal mit der Windows-Sprachsynthese vor.
* **Spiel-Chat:** Seit Star Citizen 4.10 nicht mehr verfügbar (Chatnachrichten werden nicht in Game.log geschrieben).

### 36. Ausführung von Sprachmakro-Sequenzen
* **Visueller Makro-Editor:** Eine Registerkarte in den Einstellungen (**Sprachmakros**), um Makros zu erstellen, simulierte Tasten aufzuzeichnen, Schritte neu anzuordnen und Verzögerungen zwischen den Schritten festzulegen. Zwei integrierte Makros: „prepare for landing“ und „prepare for combat“.

### 37. Herstellerspezifische Klingeltonprofile für Rufe
* **Klangwelten der Hersteller:** Synthetisierte Ruf-Klingeltöne im Stil von Aegis, Anvil, Drake, Origin und RSI.

### 38. Interaktiver Audio-Kalibrierungsassistent
* **5-Sekunden-Mikrofontest:** In **Geräte & Pegel** nimmt **Mikrofon testen (5 s)** Ihr Mikrofon auf (Verstärkung und Noise Gate angewendet, nichts wird übertragen) und spielt die Aufnahme lokal über Ihren Stimmverzerrer ab, wahlweise als Nähe, Funk oder Durchsage. Erfordert eine Serververbindung.

### 39. Netzwerkdiagramm der Companion App
* **Netzwerkdiagnose:** Stellt Latenz, Jitter, Paketverlust und eine geschätzte Signalstärke aus dem letzten Diagnoselauf dar, mit einer Schaltfläche zum Starten eines neuen Laufs.

### 40. Aktivierungswort-Engine
* **Freihändige Aktivierung:** Führt einen Sprachbefehl aus, wenn Ihre transkribierte Sprache mit einem Aktivierungswort beginnt (`aegis`, `computer`, `ordinateur` oder `computadora`).

---

## 🛠️ Client installieren

Voraussetzungen: Windows 10 oder 11 (x64). Das [Client-Handbuch](../doc/client_guide.md#-installing-the-client) enthält die ausführlichen Schritte, einschließlich der Freigabe der nicht signierten Dateien.

* **winget (nur finale Versionen):** `winget install XuruDragon.XuruVOIPClient`
* **MSI-Installer:** `XuruVoipClient-win-x64.msi` von der [Release-Seite][releases].
* **Portables ZIP:** `XuruVoipClient-win-x64.zip` von der [Release-Seite][releases].
* **Aus dem Quellcode:** Installieren Sie das .NET 9 SDK und führen Sie dann `dotnet run` im Ordner `client` aus.

Vorabversionen (zum Beispiel 1.0.0-RC2) sind nur als MSI und ZIP verfügbar. Jede Version enthält eine Datei `SHA256SUMS` und eine Build-Provenienz-Attestierung.

Öffnen Sie nach der Installation die **Einstellungen**: Die [Übersicht des Einstellungsfensters](../doc/client_guide.md#️-settings-window-overview) listet die zehn Registerkarten auf, und [Positionserfassung](../doc/client_guide.md#-position-tracking-star-citizen-410) erklärt die unter Star Citizen 4.10 erforderliche OCR-Einrichtung.

---

## 🖥️ XuruVoip-Server (Go)

Der Server koordiniert die Spielerpositionen, authentifiziert die Spieler und leitet Audiopakete anhand von Entfernung, Shards, Zonen und Funkkanälen weiter.

### Hauptfunktionen

* **Serverseitige Nähesteuerung:** Leitet Näherungsaudio nur an Spieler in Reichweite weiter (50 m, im Flüstermodus 10 m), die sich auf demselben Shard und in derselben Zone oder im selben Planeten- bzw. Systembezugssystem befinden.
* **Räumliche Konfiguration:** `XURUVOIP_SPATIAL_AUDIO` legt fest, ob die Positionen der Sprecher oder nur die Entfernungen an die Clients gesendet werden.
* **Mehrkanal-Funkrouting:** Spieler hören mehrere Funkkanäle ab und senden auf ihrem aktiven Kanal.
* **Audioprofilsystem:** Weist Spielern Audioprofile zu.
* **SQLite-Persistenz:** Speichert Konten, Kanäle, Profile und Sperren über Neustarts hinweg.
* **Schutz vor Umgehung:** Sperren nach Benutzername, IP und Hardware-Fingerabdruck (HWID/MachineGuid).
* **Web-Administrationsportal:** HTTPS-Portal mit Live-Dashboard, Logs, Kanal- und Profilverwaltung, Sperren, 2D-Radarkarte und AAR-Aufnahmen.
* **Log-Rotation beim Start:** Benennt `xuruvoip.log` beim Start in `xuruvoip.YYYY-MM-DD.log` um, wenn die Datei Einträge eines Vortags enthält, und behält die 5 neuesten Dateien.

### Schnellstart

1. Laden Sie `xuruvoip-server-windows-x64.exe` oder `xuruvoip-server-linux-x64` von der [Release-Seite][releases] herunter (prüfen Sie die Datei mit `SHA256SUMS`).
2. Starten Sie sie einmal: Sie erstellt die Einstellungsdatei `.env`, die Datenbank und ein selbstsigniertes TLS-Zertifikat und gibt das Haupt-Administratorkonto sowie den Fingerabdruck des Zertifikats aus.
3. Öffnen Sie die Ports: TCP `8888` (Positionen und Admin-Portal), UDP `8888` (Netzwerkdiagnose) und UDP `8889` (Audio).
4. Teilen Sie den Spielern Ihre Adresse, den Port und das Serverpasswort mit (`XURUVOIP_SERVER_PASSWORD` in `.env`, sofern der Server nicht öffentlich ist).
5. Öffnen Sie das Admin-Portal unter `https://<server>:8888/admin`.

Das [Server-Konfigurationshandbuch](../doc/server_guide.md) behandelt:
* [Betrieb als Linux-Dienst (systemd)](../doc/server_guide.md#running-as-a-linux-service-systemd) mit der gehärteten Unit `server/xuruvoip.service` (eigener Benutzer `xuruvoip`, Daten in `/var/lib/xuruvoip`) und [als Windows-Dienst (NSSM)](../doc/server_guide.md#running-as-a-windows-service-nssm).
* [Die Einstellungsdatei `.env`](../doc/server_guide.md#️-step-2-customizing-settings-the-env-file) mit jedem Schlüssel und seinem Standardwert.
* [Die Einrichtung der Discord-Sprachbrücke](../doc/server_guide.md#️-step-3-setting-up-the-discord-voice-bridge).
* [Kompilieren aus dem Quellcode](../doc/server_guide.md#building-from-source) (Go 1.26).

Die Versionsnummern folgen dem Git-Tag (`vX.Y.Z` oder `vX.Y.Z-PRE`, [Semantic Versioning][semver]).

---

## 📱 Integration von Companion App und Stream Deck

XuruVOIP enthält einen integrierten Companion-Webdienst und ein offizielles Stream-Deck-Plugin, um Sprachaktionen über Zweitgeräte oder physische Tasten zu überwachen und auszulösen.

### 1. Companion App
1. Öffnen Sie im Client **Einstellungen** > **Integrationen** und aktivieren Sie **Begleit-App HTTP-Server aktivieren** (Standardport `8891`). Aktivieren Sie optional **Taktische Co-Pilot-Karte (MFD) aktivieren** für die Kartenregisterkarte.
2. Öffnen Sie auf demselben PC `http://localhost:8891`.
3. Für ein Smartphone oder Tablet aktivieren Sie **Zugriff aus dem lokalen Netzwerk erlauben (Smartphone)**, klicken auf **QR zeigen** und scannen den QR-Code. Er enthält das Zugriffstoken, das Geräte im Netzwerk vorlegen müssen.

Die Registerkarten des Dashboards werden unter [Companion App verwenden](../doc/client_guide.md#-using-the-companion-app) beschrieben.

### 2. Stream-Deck-Plugin
1. Laden Sie `com.xurudragon.xuruvoip.streamDeckPlugin` von der [Release-Seite][releases] herunter und doppelklicken Sie darauf (Stream-Deck-Software 7.4 oder neuer).
2. Aktivieren Sie den Companion-HTTP-Server im Client (Schritt 1 oben). Das Plugin läuft auf demselben PC und benötigt kein Token.
3. Ziehen Sie Aktionen aus der Kategorie **XuruVOIP** auf Ihre Tasten und tragen Sie im Property Inspector den **Companion Port** ein, falls Sie ihn geändert haben.

Vorgefertigte Profile für Mini, Classic, XL, + und + XL werden als `XuruVOIP_<device>_<layout>.streamDeckProfile` veröffentlicht. Das [Stream-Deck-Plugin-Handbuch](../doc/streamdeck_guide.md) listet die 32 Aktionen und die Profil-Layouts auf.

---

## 👥 Credits

Entwickelt von **[@XuruDragon](https://github.com/XuruDragon)**.

[^ocr]: Optische Zeichenerkennung: das Auslesen von Text aus einem Bild, hier aus einer Aufnahme des Spielbildschirms.
[^dpapi]: Data Protection API: ein Windows-Dienst, der Daten mit einem an das Windows-Benutzerkonto gebundenen Schlüssel verschlüsselt.
[^tofu]: Vertrauen bei der ersten Verwendung (Trust On First Use): Das erste für einen Server gesehene Zertifikat wird als vertrauenswürdig gespeichert (Pinning); jede spätere Änderung wird als mögliches Abfangen der Verbindung behandelt.

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
[semver]: https://semver.org/
