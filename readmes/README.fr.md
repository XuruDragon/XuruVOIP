#XuruVoip

<p align="center">
  <a href="https://github.com/XuruDragon/XuruVOIP/actions/workflows/tests.yml">
    <img src="https://github.com/XuruDragon/XuruVOIP/actions/workflows/tests.yml/badge.svg" alt="Tests Status" />
  </a>
  <a href="https://github.com/XuruDragon/XuruVOIP/releases">
    <img src="https://img.shields.io/github/v/release/XuruDragon/XuruVOIP?color=blue&logo=github" alt="Latest Release" />
  </a>
</p>

<p align="center">
  <b>Traductions :</b><br/>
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

XuruVoip est une suite de **communication vocale 3D (VoIP)** hautes performances, sécurisée et spatialisée de manière dynamique, conçue spécifiquement pour les intégrations de jeux personnalisées avec **Star Citizen**. Il se compose d'un serveur backend basé sur Go et d'un client C# WPF moderne avec une application Companion intégrée (interface Web) et une intégration Elgato Stream Deck.

### 🎯 Objectif du projet
L'objectif de XuruVoip est de fournir aux événements de jeu Star Citizen, aux organisations de jeu de rôle et aux équipes tactiques un **niveau sans précédent d'immersion audio et de commodité opérationnelle**. En lisant en temps réel les coordonnées, la visière et l'état du véhicule à partir du client du jeu, XuruVoip façonne dynamiquement les voix des joueurs dans l'espace 3D, simule les atmosphères planétaires/vide et achemine automatiquement les communications tactiques sans nécessiter de configuration manuelle du client.

---

### 🗺️ Annuaire de navigation

| Rubrique | Descriptif |
| :--- | :--- |
| [📖 Guide détaillé des fonctionnalités](../doc/functionnalities.md) | Explication technique et utilisateur de l'ensemble des 40+ fonctionnalités implémentées. |
| [📖 Guides de l'utilisateur non techniques](#-guides-dutilisation-non-techniques) | Guides étape par étape faciles à comprendre pour le client, le serveur et Stream Deck. |
| [📸 Captures d'écran et interface utilisateur](#-captures-décran-et-interface-utilisateur) | Vitrine visuelle des écrans clients, du portail d'administration et des paramètres. |
| [🗂️ Structure du projet](#️-project-structure) | Disposition du référentiel et répartition des dossiers. |
| [⚙️Architecture système](#️-system-architecture) | Le diagramme de flux de travail complet du client WPF, du serveur Go et des périphériques externes. |
| [💡 Aperçu des fonctionnalités principales](#-aperçu-des-fonctionnalités-principales) | Répartition détaillée des 40+ fonctionnalités spatiales et de réseau mises en œuvre. |
| [🖥️ Go Serveur (Go)](#️-xuruvoip-server-go) | Instructions de création, d'exécution, de déploiement et de configuration du serveur. |
| [🎛️ Pont vocal Discord](#️-discord-voice-bridge-setup-guide) | Connexion des chaînes radio du serveur Go à une chaîne vocale Discord. |
| [📱 Application compagnon et Stream Deck](#-intégration-de-lapplication-companion-et-du-stream-deck) | Contrôle des appareils à distance et configuration des touches physiques du Stream Deck. |
| [🛠️Client WPF (C#)](#-building--running-the-client) | Exigences du client, compilation et guides d'installation MSI/Portable. |

---

## 📖 Guides d'utilisation non techniques

Si vous n'avez pas de formation en informatique, nous avons rédigé des guides simples, étape par étape, pour vous aider à tout configurer et à tout faire fonctionner facilement :

* 📖 **[Guide détaillé des fonctionnalités](../doc/functionnalities.md)** : Explications approfondies de chaque fonctionnalité, de leur fonctionnement, de leur utilisation et de leur utilité.
* 🎮 **[Guide de l'utilisateur client](doc/client_guide.md)** : guide convivial sur le choix des microphones/haut-parleurs, la configuration de Push-to-Talk, l'utilisation de casques de combinaison spatiale et l'activation des effets vocaux d'effort.
* 🖥️ **[Guide de configuration du serveur](doc/server_guide.md)** : Explique comment héberger un serveur, ajuster les mots de passe/paramètres dans le fichier de paramètres `.env` et configurer le Discord Voice Bridge.
* 🎛️ **[Stream Deck Plugin Guide](doc/streamdeck_guide.md)** : Procédure pas à pas sur l'installation de boutons physiques pour la mise en sourdine, le basculement de la visière et l'affichage des canaux radio actifs.

---

## 📸 Captures d'écran et interface utilisateur

<details>
<summary>📸 Cliquez pour voir les captures d'écran</summary>

### 1. Fenêtre principale du client
![Fenêtre principale du client](/screenshots/main.png)

### 2. Onglet Paramètres audio (Contrôle audio spatial 3D)
![Onglet Paramètres audio](/screenshots/audio.png)

### 3. Onglet Paramètres généraux (sélection de la langue et du journal de jeu)
![Onglet Paramètres généraux](/screenshots/general.png)

### 4. Onglet Paramètres de connexion
![Onglet Paramètres de connexion](/screenshots/connection.png)

### 5. Onglet Paramètres des raccourcis clavier
![Onglet Paramètres des raccourcis clavier](/screenshots/hotkeys.png)

### 6. Onglet Paramètres de superposition (Vulkan et DirectX HUD)
![Onglet Paramètres de superposition](/screenshots/overlay.png)

### 7. Onglet Paramètres OCR (Tesseract OCR)
![Onglet Paramètres OCR](/screenshots/ocr.png)

### 8. Page de connexion au portail Web d'administration
![Page de connexion au portail Web d'administration](/screenshots/admin_login.png)

### 9. Tableau de bord du portail Web d'administration
![Tableau de bord du portail Web d'administration](/screenshots/admin_dashboard.png)

### 10. Lecteurs du portail Web d'administration
![Joueurs du portail Web d'administration](/screenshots/admin_players_list.png)

### 11. Liste des administrateurs du portail Web d'administration
![Liste des administrateurs du portail Web](/screenshots/admin_admin_list.png)

### 12. Liste des interdictions du portail Web d'administration
![Liste des interdictions du portail Web d'administration](/screenshots/admin_ban_list.png)

</details>

---

## 🗂️ Structure du projet

- **/server** : Backend Go hautes performances hébergeant les services de position, d'audio et d'administration.
- **/client** : client C# WPF moderne utilisant NAudio, WebRtcVad et Tesseract OCR ou Game.log tail pour le suivi automatisé de la localisation et l'analyse des journaux. L'application compagnon est également incluse dans ce projet.
- **/streamdeck** : plugin Stream Deck pour le client XuruVoIP.

---

## ⚙️Architecture système

Vous trouverez ci-dessous l'architecture réelle complète du système XuruVoip, illustrant les boucles de capture, de positionnement, de lecture et de rendu HUD à l'intérieur du client WPF, des hubs Websocket du serveur Go et des intégrations externes :```mermaid
graph TB
    subgraph STIM ["Environnement de jeu (Star Citizen)"]
        SC["Client citoyen étoile"]
        LOGS["Game.log (fichier journal)"]
        SCREEN["Sortie graphique (Vulkan/DX)"]
    end

    subgraph WPF ["Client WPF XuruVOIP"]
        direction TB
        subgraph CAPT ["Capture de microphone et DSP"]
            MIC["Entrée micro"] --> VAD["WebRTC VAD"]
            VAD -->|Speech Detected| VC["Changeur de voix (Alien/Cyborg/Robot)"]
            VC -->|Modulated PCM| GF_FIL["G-Force Pitch & Tremolo / Injection d'haleine d'effort"]
            GF_FIL --> HELM_OSC["Respiration du casque et superposition de bourdonnement d'aération"]
            HELM_OSC --> OPUS_ENC["Encodeur Opus"]
        end

        subgraph POS_TRACK ["Positionnement et suivi de l'état"]
            LOGS -->|Tail Scanner| LOG_PAR["Analyseur Game.log"]
            SCREEN -->|showlocations Capture| OCR["Moteur OCR Tesseract"]
            LOG_PAR -->|Equip/Visor Events| HELM_DET["Synchronisation automatique de l'état de la visière"]
            GF_DET["Suivi de la force G et de l'effort"]
            OCR -->|Parent-Frame Speed| QT_DET["Détecteur de voyage quantique"]
            LOG_PAR -->|Quantum Drive Arrived| QT_DET
            OCR -->|Coords| POS_SEL{"Sélecteur de source"}
            LOG_PAR -->|Coords & ContainerID| POS_SEL
        end

        subgraph PLAY ["Lecture spatiale et DSP"]
            OPUS_DEC["Décodeur d'opus"] --> PKT_TYPE{"Type de paquet ?"}
            PKT_TYPE -->|PA 0x03| PA_FIL["Megaphone DSP (HP/LP, distorsion tanh, réverbération navale)"]
            PKT_TYPE -->|Proximity/Radio| OCC_FIL["Occlusion du pont et de la pièce de Carrack/Hercules"]
            OCC_FIL --> REV_FIL["Réverbération géolocalisée (grottes/bunkers/hangars)"]
            REV_FIL --> RAD_FIL["Passe-bande radio et routage multi-sauts longue portée (Dijkstra)"]
            RAD_FIL --> CHIMES["Générateur de gazouillis de micro PTT et de queue de silencieux"]
            CHIMES --> PAN["Mathématiques de panoramique spatial 3D"]
            PAN --> VOL["Atténuation de la distance spatiale"]
            VOL --> MIXER["NMixeur audio"]
            PA_FIL --> MIXER
            MIXER --> SPK["Périphériques de sortie audio"]
        end

        subgraph HUD ["Superposition HUD (clic Win32)"]
            T_RAD["Mini-radar tactique 2D"]
            STT["Parole en texte Whisper.net"]
            OPUS_DEC -.->|Incoming Voice| STT
            STT -->|Subtitles| SUB["Sous-titres HUD en temps réel"]
        end

        subgraph COMP ["Serveur Web compagnon"]
            HTTP_SRV["Écouteur HTTP local (port personnalisé)"]
            DASH["Tableau de bord HTML/JS Glassmorphic"]
        end

        POS_SEL -->|Coordinates & Zone| POS_WS["Positionner le client WS"]
        HELM_DET -->|Visor State| POS_WS
        GF_DET -->|G-Force / Exertion| GF_FIL
        DASH -.->|Manual G-Force / Exertion| GF_DET
        OPUS_ENC -->|Audio Packets| AUD_WS["Client UDP audio"]
    end

    subgraph SERVER ["Serveur XuruVOIP Go"]
        direction TB
        WS_HUB["Hub de connexion Websocket"]
        POS_HUB["Positionnement spatial et hub de zones"]
        DB["Base de données SQLite et canaux persistants"]
        DISC_BRIDGE["Pont vocal Discord"]
        ADM_PORT["Portail Web d'administration (Canvas Live Radar)"]

        WS_HUB <--> POS_HUB
        POS_HUB <--> DB
        DISC_BRIDGE <--> WS_HUB
    end

    subgraph EXT ["Interfaces externes"]
        DISC["Chaîne vocale Discord"] <-->|Bidirectional Voice Bridge| DISC_BRIDGE
        SD["Application Stream Deck"] <-->|HTTP Polling / Port Setting| HTTP_SRV
        MOB["Contrôleur mobile"] <-->|REST API Status & Toggles| HTTP_SRV
    end

    POS_WS <-->|WS Port 8888| WS_HUB
    AUD_WS <-->|UDP Port 8889| WS_HUB
```
---

## 💡 Aperçu des fonctionnalités principales

### 1. Audio spatial 3D en temps réel
* **Panoramique stéréo dynamique :** PROJETE les coordonnées du haut-parleur distant sur les vecteurs de direction avant et droit de l'auditeur pour calculer le panoramique gauche/droite exact à l'aide d'une formule à puissance constante.
* **Résolution d'ambiguïté avant-arrière :** Atténue le volume audio de 25 % si un haut-parleur se tient derrière l'auditeur, résolvant ainsi les limitations standard de panoramique audio 2D.
* **Distance Roll-Off :** Atténue les voix de proximité de manière linéaire en fonction de la distance, garantissant des niveaux sonores naturels (fondu complètement jusqu'à zéro à 50 mètres, ou 5 mètres pour les chuchotements).

### 2. Acoustique géolocalisée et occlusion de navire/bunker
* **Occlusion des terrasses et des murs :** Détecte les limites internes à l'intérieur des espaces. Si les joueurs se trouvent sur différents ponts (par exemple Carrack, Hercules) ou salles (par exemple Bunkers), le filtrage passe-bas (fréquences de coupure de 300 Hz à 900 Hz) et l'amortissement du volume sont appliqués dynamiquement.
* **Réverbération environnementale :** Lit la zone hiérarchique du lecteur et applique automatiquement les paramètres personnalisés de mixage humide, de délai et de réverbération de feedback pour **Caves**, **Bunkers** et **Hangars**.

### 3. Simulation atmosphérique casque et EVA
* **EVA Muting :** Coupe automatiquement le son des communications vocales de proximité dans l'espace ou dans les zones de vide (EVA), obligeant les joueurs à utiliser les canaux radio pour communiquer.
* **Superposition du respirateur à visière :** Simule la pression de l'air lorsque la visière est abaissée. Synthétise un sifflement respiratoire à basse fréquence et un bourdonnement de ventilateur de ventilation à double fréquence (50 Hz + 100 Hz) sur le flux du micro capturé.
* **Synchronisation automatique de la visière :** Lit les journaux de pièces jointes dans `Game.log` pour détecter automatiquement lorsqu'un casque est équipé/retiré et met à jour l'état de la visière en temps réel. Un utilitaire de **détection automatique** dans les paramètres généraux résout automatiquement votre répertoire d'installation et de journal de Star Citizen.

### 4. Changeur de voix et modulateurs de combinaison de science-fiction
* **Filtres DSP en temps réel :** Changement de hauteur dans le domaine temporel, flanger, modulation en anneau, saturation soft-tanh et bitcrushing 8 bits.
* **Préréglages atmosphériques :** Chargez instantanément des profils vocaux prédéfinis, notamment **Alien**, **Cyborg**, **Robotic** ou **Custom Pitch Shift** (0,5x à 2,0x).
* **Curseurs de modulateur personnalisés :** Ajustez précisément la hauteur de ton, la fréquence/mixage de la modulation en anneau, la profondeur/taux/feedback du flanger, et le bitcrushing via les curseurs de paramètres.

### 5. Dégradation radio immersive et carillons
* **Filtrage passe-bande :** Modèles de filtres radio avec coupures basse/haute lors de l'utilisation de canaux radio ou lorsque les visières des combinaisons sont baissées.
* **Dégradation du signal radio :** Bandes de coupure étroites et mélanges de bruit statique filtré passe-bande à mesure que la distance entre les joueurs s'approche de la limite de l'émetteur radio.
* **Carillons radio acoustiques :** Joue des bips mécaniques à l'activation et à la désactivation lors de la transmission sur les canaux radio. Prend en charge quatre profils mathématiques distincts sélectionnables dans les paramètres ou l'application compagnon : Militaire (balayages sinusoïdaux), Industriel (cliquetis mécaniques), Extraterrestre (balayages modulés en anneau) et Vintage (cliquetis de relais analogiques).
* **Délai radio basé sur la distance planétaire :** Simule le délai de propagation du signal en utilisant la vitesse de la lumière ($\approx 3,3\text{ ms}$ par kilomètre, jusqu'à 3000 ms maximum) pour un décalage de communication réaliste.
* **Carillons PTT personnalisés :** Télécharge et rééchantillonne les fichiers WAV/MP3 personnalisés (`radio_key_down` et `radio_key_up`) depuis le dossier `Resources/` pour servir de carillons fournis par l'utilisateur.

### 6. Système d'interphone automatique pour navire
* **Canaux d'interphone des véhicules :** Monter à bord d'un véhicule abonne automatiquement les joueurs à un canal radio dynamique « Intercom_<ContainerID> ».
* **Pilote Priority Ducking :** Lorsqu'un joueur dans un cockpit ou un siège conducteur transmet sur l'interphone, l'audio de proximité de tous les autres joueurs est réduit de 85 % pour garantir la clarté des commandes de vol.
* **Dégradation dynamique de l'interphone :** Les canaux d'interphone se dégradent automatiquement selon l'état du véhicule :
  * **Impacts de bouclier (Shield Hits) :** Injecte temporairement des rafales de parasites et des craquements de volume (dure 2,5 secondes).
  * **Alimentation critique (Critical Power) :** Bourdonnement électrique basse tension, distorsion de saturation et baisse de hauteur de ton par rééchantillonnage.
  * **Voyage quantique (Quantum Travel) :** Balayage de filtre en peigne (flanger/phaser) et sifflement haute fréquence.
  * *Tous ces sous-effets peuvent être activés/désactivés individuellement dans les paramètres généraux et sont désactivés par défaut.*
  * *Star Citizen 4.10 : le voyage quantique démarre quand la vitesse mesurée par OCR dans le repère de la planète ou du système stellaire dépasse 5 000 km/s sur deux captures consécutives, et se termine sur la ligne `Quantum Drive Arrived` de Game.log (repli : vitesse repassée sous 1 000 km/s, délai de sécurité de 10 minutes, sortie du monde de jeu). Les motifs de log des impacts de bouclier et de l'alimentation critique ne sont pas vérifiés sur Star Citizen 4.10.*
* **Cooldown de nettoyage :** compte à rebours 5 minutes après que le dernier joueur ait quitté le navire avant de supprimer le canal intercom, maximisant ainsi les performances du serveur.

### 7. Superposition HUD et radar tactique 2D compatibles Vulkan
* **Superposition Click-Through Win32 :** Une superposition HUD sans bordure affichant les connexions VoIP, les fréquences et les états de parole. Compatible Vulkan et DirectX (fonctionnant en mode fenêtré sans bordure).
* **Personnaliseur de HUD interactif :** Permet de personnaliser en temps réel le thème (Aegis, Anvil, Drake, RSI, Origin), le positionnement (coins/centre) et la visibilité des composants (mini-radar, liste des haut-parleurs, en-tête de connexion) via les paramètres ou l'application compagnon.
* **Indicateur d'état de l'interphone :** Affiche des avertissements tels que `⚡ INTERCOM: DEGRADED` (avec détails du sous-état comme `[Power Loss]`, `[Quantum]` ou `[Static Pop]`) sur l'affichage tête haute (HUD) lorsque la dégradation de l'interphone est active.
* **Mini-radar tactique :** Comprend un radar HUD 2D aligné sur le cap qui affiche les joueurs parlant de manière relative, dessinant des anneaux sonores pulsés autour d'eux.
* **Indicateurs d'élévation 3D :** Ajoute des flèches de direction verticales et des écarts de hauteur de pont (ex: `Bob (▲ 12m)`) à côté des icônes du radar lorsque la séparation verticale dépasse 2 mètres.
* **Sous-titres parole-texte :** transcrit l'audio de radio/proximité entrant en sous-titres HUD localisés à l'aide d'un modèle Whisper léger et hors ligne (`ggml-tiny.bin`).
### 8. Commandes vocales PTT mains libres

* **Commandes vocales PTT mains libres :** Maintenir la touche dédiée aux commandes vocales désactive temporairement les flux vocaux de proximité/radio sortants et met en mémoire tampon l'audio du micro. Au relâchement, la voix est transcrite localement via le modèle Whisper pour déclencher des actions du vaisseau :
  * **Commandes prises en charge :** Bascule visière/casque, sourdine micro (proximité/radio/profil/tout), sélection du canal radio actif et préréglages du changeur de voix.
  * **Correspondance de mots-clés multilingue :** Prise en charge dans 8 langues (anglais, français, allemand, espagnol, portugais, japonais et chinois).
  * **Filtre de seuil de confiance :** Un curseur configurable permet de filtrer les correspondances à faible confiance ou les bruits de fond.
  * *Désactivé par défaut ; l'activer lancera le téléchargement en arrière-plan du modèle de transcription hors ligne Whisper (~140 Mo) s'il n'est pas déjà présent.*
  * **Liste de référence des commandes vocales :**
    Voici la liste de toutes les commandes vocales PTT mains libres prises en charge, divisée en contrôles de l'application XuruVOIP et raccourcis clavier associés à Star Citizen :
    
    #### Contrôles de l'application XuruVOIP (Exclusifs à XuruVOIP)
    Ces commandes contrôlent directement dans XuruVOIP l'état de votre casque/visière, la sourdine des canaux, les fréquences radio ou les modulations de voix :
    * **Basculer casque/visière :** `visiere`, `casque`, `basculer la visiere`, `basculer le casque`, `toggle visiere`
    * **Sourdine canal de proximité :** `muet proximite`, `couper proximite`, `silencer proximite`
    * **Activer canal de proximité :** `activer proximite`, `retablir proximite`, `unmute proximite`
    * **Sourdine canal radio :** `muet radio`, `couper radio`, `silencer radio`
    * **Activer canal radio :** `activer radio`, `retablir radio`, `unmute radio`
    * **Sourdine canal de profil :** `muet profil`, `couper profil`, `silencer profil`
    * **Activer canal de profil :** `activer profil`, `retablir profil`, `unmute profil`
    * **Sourdine microphone (Global) :** `couper tout`, `muet tout`, `couper micro`, `muet micro`
    * **Activer microphone (Global) :** `activer tout`, `retablir tout`, `activer micro`, `unmute micro`
    * **Changer de canal radio :** `changer de canal`, `canal vers`, `basculer sur le canal`, `canal` suivi du nom du canal (ex: *"changer de canal Alpha"*)
    * **Modifier le profil du changeur de voix :** `modificateur de voix`, `profil de voix`, `modifier voix`, `voix` suivi d'un profil : `alien` (ou `extraterrestre`), `cyborg`, `robotic` (ou `robot`, `robotique`), `pitchshift` (ou `pitch shift`, `hauteur`, `pitch`), `none` (ou `off`, `normal`, `desactive`, `aucun`)
    
    #### Contrôles de vaisseau simulés (Associés à Star Citizen)
    Ces commandes simulent des pressions de touches physiques sur votre PC pour déclencher des contrôles de Star Citizen :
    * **Basculer l'alimentation du vaisseau :** `alimentation`, `basculer alimentation`, `allumer systemes`, `eteindre systemes`, `demarrer systemes`, `couper systemes`
    * **Basculer les moteurs du vaisseau :** `moteurs`, `basculer moteurs`, `moteurs on`, `moteurs off`
    * **Basculer les armes :** `armes`, `basculer armes`, `activer armes`, `desactiver armes`
    * **Basculer les boucliers (ON/OFF) :** `boucliers`, `basculer boucliers`
    * **Réinitialiser/Équilibrer les boucliers :** `reinitialiser boucliers`, `boucliers reset`, `equilibrer boucliers`
    * **Basculer le mode VTOL :** `vtol`, `basculer vtol`
    * **Activer le moteur quantique (Quantum) :** `quantique`, `moteur quantique`, `voyage quantique`
    * **Basculer le régulateur de vitesse (Cruise Control) :** `croisiere`, `vitesse de croisiere`, `regulateur de vitesse`, `basculer croisiere`
    * **Demander l'atterrissage / Ouvrir le hangar :** `demande d'atterrissage`, `demande atterrissage`, `ouvrir hangar`, `demander hangar`, `appeler atc`
    * **Basculer les portes/rampes du vaisseau :** `portes`, `exterieur`, `ouvrir portes`, `fermer portes`, `ouvrir exterieur`, `fermer exterieur`, `basculer portes`
    * **Dévier les boucliers vers l'avant :** `boucliers`, `boucliers avant`, `devier boucliers`, `boucliers devant`
    * **Basculer le train d'atterrissage :** `train d'atterrissage`, `deployer train`, `rentrer train`, `train atterrissage`
    * **Mode de Vol (SCM/NAV) :** `mode de vol`, `mode vol`, `navigation`, `mode navigation`
    * **Mode Scan :** `mode scan`, `mode scanneur`, `scanneur`, `activer le scanneur`
    * **Mode Minage :** `mode minage`, `activer minage`, `commencer le minage`, `minage`
    * **Mode Recyclage :** `mode recyclage`, `mode salvage`, `commencer le recyclage`, `recyclage`
    * **Puissance Max Armes :** `puissance armes`, `max armes`, `armes au maximum`, `energie aux armes`
    * **Puissance Max Boucliers :** `puissance boucliers`, `max boucliers`, `boucliers au maximum`, `energie aux boucliers`
    * **Puissance Max Moteurs :** `puissance moteurs`, `max moteurs`, `moteurs au maximum`, `energie aux moteurs`
    * **Équilibrer l'Énergie :** `reinitialiser puissance`, `equilibrer puissance`, `energie equilibree`
    * **Lancer Leurre :** `leurre`, `lancer leurre`, `lancer un leurre`
    * **Lancer Brouillage (Paillettes) :** `brouillage`, `lancer brouillage`, `paillettes`, `lancer paillettes`
    * **Basculer les phares :** `phares`, `lumiere`, `allumer phares`, `eteindre phares`, `lumiere vaisseau`
    * **Cibler hostile le plus proche :** `cible hostile`, `hostile le plus proche`, `verrouiller hostile`
    * **Cibler sous-système :** `cibler sous systeme`, `sous systeme`, `cibler moteurs`, `cibler boucliers`, `cibler armes`
    * **Basculer mode cardan :** `mode cardan`, `basculer cardan`, `gimbal`
    * **Épingler cible :** `epingler cible`, `sauvegarder cible`
    * **Basculer mode découplé :** `mode decouple`, `decouple`, `basculer couplage`
    * **Basculer G-Safe :** `g safe`, `securite g`, `basculer gsafe`
    * **Basculer limiteur de vitesse :** `limiteur de vitesse`, `basculer limiteur`, `limite vitesse`
    * **Augmenter leurres :** `augmenter leurres`, `plus de leurres`
    * **Réinitialiser leurres :** `reinitialiser leurres`, `remettre les leurres`
    * **Essuyer visière :** `essuyer visiere`, `nettoyer visiere`, `essuyer le casque`
    * **Appeler la cible :** `appeler la cible`, `appeler vaisseau`

### 9. Application compagnon et API REST
* **Serveur Web HTTP local :** Héberge un tableau de bord local sur un port configurable (par défaut : `8891`, désactivé par défaut).
* **Contrôleur Glassmorphic :** Se connecte à partir de téléphones ou d'écrans secondaires pour activer les sourdines, les cycles de canaux, les casques ou les changeurs de voix.
* **API REST :** Expose les points de terminaison `GET /api/status` et `POST /api/action` pour les intégrations externes (y compris l'état de l'interphone et la simulation des pannes).

### 10. Plugin Stream Deck
* **Stream Deck Action Pack :** Présente 32 actions pour contrôler la sourdine du microphone, la sourdine audio, les visières de casque et les cycles de fréquence radio.
* **Icônes de touches dynamiques :** Le plugin interroge chaque seconde l'API HTTP locale Companion du client (`/api/status`) et met à jour les graphismes des boutons (cyan actif ou ambre muet) pour refléter l'état actuel du client.
* **Titre de la fréquence en direct :** Affiche les noms des chaînes radio actives directement sur les boutons physiques du Stream Deck.

### 11. Pont vocal Discord
* **Relais audio bidirectionnel :** Relaye les communications entre un canal radio du serveur Go et un canal vocal Discord.
* **Mappage des surnoms :** capture le discours Discord et mappe les identifiants SSRC aux surnoms du serveur.
* **Suivi dynamique de la fréquence :** Déplace automatiquement la connexion vocale du pont Discord pour suivre et refléter le canal actif des leaders configurés ou des profils Command/Leader.

### 12. Radar de sécurité, de rotation des journaux et de toile d'administration
* **Rotation quotidienne des journaux :** L'archiveur de journaux de démarrage ne conserve que les 5 journaux les plus récents.
* **Tableau de bord d'administration :** Panneau d'administration Web en temps réel avec sécurité de verrouillage, limitation de débit et carte interactive 2D HTML5 Canvas Live Radar permettant aux administrateurs de zoomer, de faire un panoramique et de tracer l'historique des traces des joueurs.

### 13. Distorsion vocale due à la force G et à l'effort physique
* **Indisponible depuis Star Citizen 4.10 :** Game.log ne contient plus de valeurs de force G ni d'endurance, l'option est donc grisée dans le client. L'effet lui-même est conservé et réagit toujours aux valeurs manuelles de la Companion App et du bouton rotatif Stream Deck.
* **Tremolo et Pitch Shifting :** Sous des forces G élevées, le son du microphone sortant est modulé dynamiquement avec un trémolo LFO (4-10 Hz, jusqu'à 40 % de profondeur) et diminué (facteur : 1,0 jusqu'à 0,85) pour simuler une contrainte physique, une panne d'électricité ou des états de redout.
* **Superposition de respiration lourde :** Superpose automatiquement les bruits de respiration/halètement aléatoires, ajustant la vitesse du cycle de respiration en fonction des niveaux d'endurance du joueur analysés en temps réel à partir de « Game.log ».
* **Contrôles manuels/API :** Basculable via les paramètres du client et les curseurs de l'interface utilisateur Web de l'application Companion pour le jeu de rôle ou les tests simulés.

### 14. Relais radio tactique et balises répéteurs multi-sauts
* **Routage du signal multi-sauts :** Les joueurs peuvent activer le « Mode balise » pour agir comme une balise de répéteur radio. Si deux joueurs sont hors de portée radio directe (au-delà de 1 500 m), le client récepteur exécute l'algorithme du chemin le plus court de Dijkstra sur tous les répéteurs actifs de la zone.
* **Dégradation de la qualité du pire saut :** Si un chemin multi-sauts existe en dessous de la limite de 8 000 m pour un seul saut, le système achemine la communication et applique le facteur de dégradation du pire saut (qualité du signal) au lieu de la distance totale en ligne droite, permettant ainsi des réseaux radio planétaires/orbitaux à longue portée.
* **État WebSocket dynamique :** Les états des répéteurs actifs sont synchronisés en temps réel via le canal de contrôle WebSocket du serveur.

### 15. Expédier le système de diffusion de sonorisation publique (PA)
* **Diffusion audio à l'échelle du navire :** Les pilotes ou capitaines de navires à équipage multiple peuvent diffuser des annonces vocales à tous les membres d'équipage partageant le même « ContainerID » (navire) dans la même zone.
* **PA DSP et Klaxon Chime :** Les transmissions PA contournent la proximité locale et les sourdines de la radio (sauf le volume principal/la sourdine), jouent en mono avec panoramique central, ajoutent une alerte carillon/klaxon bicolore de science-fiction et appliquent un filtre passe-bande et de réverbération pour mégaphone simulant l'acoustique intérieure d'un navire creux.

### 16. Télémétrie de matériel externe (Sim-Pit UDP Sync)
* **Synchronisation UDP en temps réel :** Le client diffuse ses états de VoIP et de casque au format JSON vers `127.0.0.1:8895` toutes les 100 ms.
* **Intégration matérielle :** Permet aux constructeurs de cockpits d'intégrer des LED physiques, des boutons ou des indicateurs réagissant aux communications.

### 17. Simulation de densité de l'atmosphère planétaire
* **Échelle de portée :** La portée des voix de proximité s'adapte à la densité atmosphérique de la planète ou lune (par exemple, atténuation 3,5x plus rapide sur Cellin).
* **Mufflement :** Applique un filtre passe-bas aux voix à l'extérieur dans les atmosphères minces, contourné automatiquement dans les intérieurs pressurisés.

### 18. Enregistreur vocal Post-Op & Portail AAR
* **Conteneur Ogg/Opus sans surcharge :** Enregistre les paquets Opus directement dans des fichiers `.ogg` lisibles par le navigateur, sans transcodage serveur.
* **Timeline Canvas interactive :** Permet aux administrateurs de visualiser, lire et supprimer les enregistrements vocaux des missions sur le portail d'administration.

### 19. Système d'appel et de hailing de vaisseau à vaisseau
* **Appel de cockpit à cockpit :** Établit un canal vocal privé entre vaisseaux dans une limite de 5 000 m.
* **Streaming mains libres :** Active automatiquement la transmission vocale VAD pendant l'appel, contournant les touches PTT standard.
* **Carillons réalistes :** Synthétise des signaux de numérotation, de sonnerie et de connexion/déconnexion réalistes via NAudio.

### 20. Traduction des sous-titres du HUD de la visière
* **Traducteur dynamique :** Traduit les flux vocaux étrangers en temps réel en utilisant des dictionnaires militaires/de vol pour 7 langues.
* **Préfixe HUD :** Affiche le texte traduit sur le HUD de la visière, préfixé par `[SOURCE -> CIBLE]`.
* **Chargeur Whisper à la demande :** Télécharge automatiquement le modèle Whisper (~75 Mo) en arrière-plan lors de l'activation si nécessaire.

### 21. Audio spatial HRTF binaural
* **Simulation d'oreille physique :** Simule la forme de l'oreille humaine et les effets d'ombre de la tête en utilisant l'ITD (Interaural Time Difference) et l'atténuation passe-bas ILD (Interaural Level Difference).
* **Compatibilité stéréo :** Offre des repères audio 3D haute fidélité sur des écouteurs stéréo standard sans nécessiter de matériel de son surround.

### 22. Spectrogramme 3D du HUD de la visière
* **Superposition de télémétrie FFT :** Calcule des transformées de Fourier rapides (FFT) Radix-2 à 64 points en temps réel sur les flux vocaux des haut-parleurs entrants.
* **Visualisation dynamique du HUD :** Regroupe les fréquences audio en 8 bandes spectrales à côté des haut-parleurs actifs sur le HUD Vulkan/DX, avec un déclin fluide.

### 23. Commandes de vaisseau activées par la voix
* **Traduction de la parole en raccourcis clavier :** Écoute les commandes vocales (par exemple, "open doors") et les associe à des dictionnaires localisés dans 8 langues.
* **Simulations de touches matérielles directes :** Simule des pressions physiques sur les touches avec l'API Win32 de bas niveau `keybd_event` (touches maintenues enfoncées pendant 50 ms pour une capture fiable du jeu, prenant en charge les modificateurs).

### 24. Lecture AAR 3D côté serveur
* **Journalisation des coordonnées :** Le serveur enregistre les coordonnées et les zones du joueur dans un fichier `<session_id>_positions.jsonl` toutes les 500 ms.
* **Relecture WebGL 3D synchronisée :** Visualise la trajectoire 3D du joueur et les anneaux d'impulsion de parole sur une carte interactive Three.js WebGL 3D avec panoramique, zoom et rotation à la souris, entièrement synchronisée avec l'audio Ogg/Opus enregistré.

### 25. Visionneuse de journaux de sous-titres audio intégrée
* **Console WPF TabControl :** Remplace le panneau de console d'application statique par un contrôle d'onglet élégant et de style science-fiction.
* **Historique des sous-titres :** Affiche une liste chronologique des 30 derniers sous-titres de transcription vocale et commandes vocales hors ligne avec horodatage et métadonnées de l'expéditeur.

### 26. Assistant de calibration des commandes vocales Whisper
* **Simulation supprimée :** L'activation du mode de calibration bloque les simulations de touches et les actions du ViewModel C#, vous permettant de tester les commandes vocales en toute sécurité.
* **Correspondances en temps réel :** Affiche le texte transcrit, le pourcentage de confiance et l'action correspondante directement dans l'onglet des paramètres à mesure que vous parlez.

### 27. Mode Chuchotement (Whisper Mode) avec limite de proximité de 10m
* **Portée de proximité de 10m :** Limite dynamiquement la portée à 10,0m sur le client et le serveur pour chuchoter discrètement.
* **DSP de chuchotement optimisé :** Force le VAD en mode de haute qualité (HighQuality), amplifie le gain de capture de +6dB (2,0x) et applique un filtre passe-haut de 400Hz pour éliminer les bruits de fond.
* **Alerte HUD de visière :** Le statut affiche « (Chuchoter) » à côté de l'icône du micro sur l'overlay HUD lorsque le mode est actif. Activé via le raccourci Alt + W.

### 28. Capture d'écran en jeu déclenchée par la voix
* **Commande de capture mains libres :** Reconnaît les phrases clés localisées (ex: « capturer ecran ») pour déclencher la capture via le modèle Whisper hors ligne.
* **Capture du client actif :** Détecte la fenêtre active de Star Citizen et effectue une capture à l'aide de GDI+ CopyFromScreen.
* **Enregistrement et flash HUD :** Enregistre au format PNG dans le dossier local /Screenshots et fait clignoter une bordure verte à 2Hz pendant 3 secondes sur le HUD.

### 29. Indicateur de saturation du microphone sur le HUD
* **Contrôle de sur-gain en temps réel :** Surveille les échantillons du microphone avant tout traitement dans le thread audio.
* **Alerte de maintien de crête de 800ms :** Reste actif pendant 800ms après la détection d'un échantillon atteignant les limites 16 bits (>32767 ou <-32768).
* **Bannière d'alerte HUD :** Fait clignoter une bordure rouge avec le message « 🎙️ SATURATION / CLIPPING » à 2Hz sur le HUD de la visière.

### 30. Silencieux radio (Squelch) et générateur de tonalité personnalisés
* **Menu déroulant restauré :** Restaure le choix des profils de carillon PTT (Militaire, Industriel, Extraterrestre, Vintage, Personnalisé) dans les paramètres.
* **Paramètres de synthèse :** Ajoute des curseurs pour la fréquence, la durée et l'enveloppe avec un concepteur interactif (forme d'onde, canevas graphique et bouton d'aperçu de sifflet d'écoute).

### 31. Mode de diagnostic par retour vocal local (Loopback)
* **Test de latence :** Option permettant de renvoyer l'audio capturé du microphone vers le tampon de lecture.
* **Délai d'insertion de 200ms :** Tamponne l'audio et applique un délai de 200ms pour simuler la latence réseau et éviter les retours Larsen.

### 32. Thème OLED haute visibilité pour l'application compagnon
* **Mode noir absolu :** Propose un thème noir pur (#000000) dans l'application compagnon pour économiser de la batterie et améliorer la lisibilité.
* **Persistance du thème :** Enregistre la préférence dans le stockage local du navigateur (localStorage).

---

### 33. DSP de suppression de bruit (Noise Gate)
* **Seuil RMS de suppression :** Analyse l'amplitude Root-Mean-Square (RMS) des trames de capture audio. Supprime et met à zéro les trames inférieures à un seuil réglable (ex. -45 dB) avant transmission réseau pour éliminer les bruits de fond.

### 34. Mode de verrouillage PTT (PTT Latch)
* **Verrouillage d'émission :** Active la transmission vocale par simple pression sur la touche PTT et ignore le relâchement, gardant le canal ouvert jusqu'à une nouvelle pression.

### 35. Relais d'accessibilité de synthèse vocale (TTS)
* **Synthèse vocale locale :** Lit les sous-titres, alertes système et messages de chat en jeu localement à l'aide de l'API Windows Speech Synthesis, respectant la vie privée de l'utilisateur.
* **Chat du jeu :** plus disponible depuis Star Citizen 4.10 (les messages de chat ne sont pas écrits dans Game.log). Les annonces d'appel et les sous-titres vocaux sont toujours lus à voix haute.

### 36. Exécuteur de macros de commandes vocales
* **Simulateur de touches complexes :** Créateur visuel de macros pour gérer les commandes vocales, réordonner les étapes, enregistrer interactivement des combinaisons de touches et définir des délais.

### 37. Profils de sonnerie d'appel par constructeur
* **Acoustique immersive :** Génère des sonneries de hailing cockpit personnalisées représentant les constructeurs de vaisseaux (Aegis, Anvil, Drake, Origin, RSI) par synthèse mathématique NAudio.

### 38. Assistant de calibration audio interactif
* **Enregistrement de test local :** Enregistre un tampon microphone de 5 secondes et le rejoue localement avec tous les effets de voix et filtres DSP appliqués pour le réglage.

### 39. Graphique RSSI de l'application compagnon
* **Diagnostics en temps réel :** Hub de diagnostics actifs traçant la latence, la gigue, les pertes de paquets et le RSSI avec un bouton de test qui dessine des lignes de balayage sur le graphique web.

### 40. Moteur de commande vocale par mot d'activation
* **Déclenchement mains libres :** Utilise Whisper en mode local pour transcrire et exécuter automatiquement des commandes vocales après détection d'un mot d'activation (ex. « computer »).

---

## 🎮 Répartition de l'onglet Paramètres du client XuruVoip

La fenêtre des paramètres WPF est structurée en six catégories de configuration :
1. **Général** : configurez les langues, suivez les fichiers `Game.log`, activez/configurez la journalisation générale des fichiers et activez/configurez le **serveur HTTP et le port de l'application Companion** locaux.
2. **Connexion** : modifiez l'adresse IP du serveur cible, la position et les ports audio, le nom d'utilisateur, le mot de passe utilisateur et le mot de passe du serveur.
3. **Position** : basculez la source de localisation ("OCR Screen Scanner" ou "Game.log Reader (GRTPR)"), configurez les index du moniteur, les zones de recadrage, les intervalles OCR et prévisualisez le texte de coordonnées en direct. Le lecteur Game.log ne fonctionne qu'avec Star Citizen 4.9 et antérieur (la 4.10 n'écrit plus les coordonnées du joueur dans le log) ; l'OCR est la source par défaut. L'option **Confirmer la position avec Game.log** (activée par défaut) envoie le shard du serveur de jeu pour que les joueurs de shards différents ne soient pas en proximité, et efface la position 10 secondes après avoir quitté le monde du jeu. L'audio de proximité fonctionne sans Game.log.
4. **Audio** : choisissez le matériel d'entrée/sortie, ajustez les gains en dB, sélectionnez le mode de transmission (PTT vs VAD), configurez les seuils VAD, activez **Activer l'audio spatial 3D**, configurez la dégradation radio, les carillons locaux synthétisés, le modulateur de visière et sélectionnez les préréglages **Voice Changer**.
5. **Touches de raccourci** : associez les touches au PTT de proximité, au PTT radio, au profil PTT, à la visière du casque, au cycle de canal radio et aux commutateurs de sourdine de microphone et de canal audio individuels.
6. **Superposition** : activez la superposition du HUD, définissez l'emplacement des coins, activez le **Mini-radar tactique** (avec portée maximale configurable) et activez les **Légendes parole-texte** en temps réel.

---

## 🖥️ Serveur XuruVoip (Go)

Le serveur coordonne les positions des joueurs, gère l'authentification sécurisée et achemine dynamiquement les paquets audio en fonction de la distance spatiale et des canaux radio.

### Principales fonctionnalités

* **Contrôle de proximité côté serveur** : relaie dynamiquement l'audio de proximité uniquement aux joueurs à portée (50 m par défaut ou 5 m en mode chuchoté).
* **Configuration spatiale** : option basculable côté serveur (`XURUVOIP_SPATIAL_AUDIO` dans `.env`) qui détermine si les coordonnées ou uniquement la distance doivent être envoyées aux clients.
* **Routage radio multicanal** : permet aux joueurs d'écouter plusieurs chaînes radio simultanément tout en transmettant sur leur canal actif.
* **Système de profil audio** : attribue des effets audio (par exemple, filtre radio, écho) aux lecteurs.
* **SQLite Persistence** : stocke les préférences des canaux des joueurs et les mappages de profils lors des redémarrages du serveur.
* **Sécurité anti-contournement** : interdit les fauteurs de troubles par nom d'utilisateur, adresse IP et empreinte matérielle (HWID/MachineGuid) pour empêcher l'esquive des interdictions.
* **Portail d'administration Web** : interface Web sécurisée (HTTPS/WebSockets) pour les tableaux de bord en temps réel, la diffusion de journaux, la configuration des canaux/profils et la gestion des interdictions.
* **Carte radar d'administration du serveur** : radar de lecteur en temps réel 2D HTML5 Canvas intégré au tableau de bord d'administration, prenant en charge le panoramique par clic-glisser, le zoom avec la molette de la souris, le filtrage de zone active, les sentiers de randonnée historiques des joueurs (fil d'Ariane) et les anneaux d'ondes sonores concentriques pulsés en direct autour des joueurs qui parlent.
* **Rotation du journal de démarrage** : vérifie le journal du serveur (`xuruvoip.log`) au démarrage. Si le fichier journal contient des entrées d'un jour précédent, il est converti en « xuruvoip.YYYY-MM-DD.log ». Le serveur conserve uniquement les 5 fichiers pivotés les plus récents et supprime les plus anciens pour éviter une utilisation excessive du disque.

### Configuration du serveur (`.env`)

Au premier démarrage, le serveur génère automatiquement un fichier `.env` contenant ces valeurs par défaut :```env
# BIND IP address and server ports
# Leave IP empty to listen on all interfaces (0.0.0.0)
XURUVOIP_SERVER_IP=
XURUVOIP_PORT=8888
XURUVOIP_AUDIO_PORT=8889
XURUVOIP_DATA_DIR=.

# Maximum Server Capacity (can be higher, depends on server performances)
XURUVOIP_MAX_PLAYERS=500

# Spatial Audio (1 = enabled and transmits coordinates, 0 = disabled and transmits distance only)
XURUVOIP_SPATIAL_AUDIO=1

# Public Server Settings (1 = players will not need to enter the server password to connect, 0 = required)
XURUVOIP_PUBLIC_SERVER=0

# Server Password / Token for player connections (only if public server is disabled)
XURUVOIP_SERVER_PASSWORD=auto_generated_32_chars_token

# Admin Server Password / Token for the admin portal page (https://[XURUVOIP_SERVER_IP]:[XURUVOIP_PORT]/admin)
XURUVOIP_ADMIN_SERVER_PASSWORD=auto_generated_32_chars_token

# Verbose logging level (0 = none, 1 = default, 2 = global frames per type, 3 = detailed channels/profiles)
XURUVOIP_VERBOSE_LOGS=1

# Security Settings (Rate Limiting and IP Lockout)
XURUVOIP_LIMIT_RATE_POS=50.0
XURUVOIP_LIMIT_BURST_POS=100
XURUVOIP_LIMIT_RATE_AUDIO=60.0
XURUVOIP_LIMIT_BURST_AUDIO=120

XURUVOIP_LOCKOUT_ATTEMPTS=5
XURUVOIP_LOCKOUT_WINDOW=60
XURUVOIP_LOCKOUT_DURATION=600

# Dynamic Intercom and Immersion features (1 = enabled, 0 = disabled)
XURUVOIP_ENABLE_INTERCOM=1
XURUVOIP_ENABLE_EVA_MUTING=1
XURUVOIP_ENABLE_RADIO_REPEATERS=1
XURUVOIP_ENABLE_SHIP_PA=1

# Discord Voice Bridge Settings (1 = enabled, 0 = disabled)
XURUVOIP_ENABLE_DISCORD_BRIDGE=1
XURUVOIP_DISCORD_TOKEN=your_discord_bot_token
XURUVOIP_DISCORD_GUILD_ID=your_discord_guild_id
XURUVOIP_DISCORD_CHANNEL_ID=your_discord_channel_id
XURUVOIP_DISCORD_BRIDGE_CHANNEL=General
```
### 🎛️ Guide de configuration du pont vocal Discord

Pour relier un canal radio du serveur Go local à un canal vocal Discord, suivez ces étapes de configuration :

1. **Créez une application Discord Bot :**
   * Visitez le [Portail des développeurs Discord](https://discord.com/developers/applications) et connectez-vous.
   * Cliquez sur **Nouvelle application**, donnez-lui un nom (par exemple, « XuruVOIP Bridge ») et cliquez sur **Créer**.
   * Accédez à l'onglet **Bot** dans la barre latérale gauche, cliquez sur **Réinitialiser le jeton** et copiez le **Bot Token** généré. Collez-le sous le nom « XURUVOIP_DISCORD_TOKEN » dans le fichier « .env » de votre serveur.
   * Sous **Privileged Gateway Intents** sur la même page du bot, activez **Message Content Intent** (obligatoire pour lire des commandes spécifiques).

2. **Invitez le bot sur votre serveur Discord :**
   * Accédez à l'onglet **OAuth2**, puis sélectionnez **Générateur d'URL**.
   * Sous **Scopes**, cochez « bot » et « applications.commands ».
   * Sous **Autorisations du robot**, sélectionnez les privilèges suivants :
     * *Autorisations générales :* « Afficher les chaînes »
     * *Autorisations de texte :* « Envoyer des messages »
     * *Autorisations vocales :* « Se connecter », « Parler », « Utiliser l'activité vocale »
   * Copiez l'URL générée en bas de la page, collez-la dans un navigateur Web, sélectionnez votre serveur Discord cible (guilde) et cliquez sur **Autoriser**.

3. **Obtenir les identifiants du serveur (guilde) et des canaux vocaux :**
   * Ouvrez Discord, accédez à **Paramètres utilisateur** -> **Avancé** et activez le **Mode développeur**.
   * Cliquez avec le bouton droit sur l'icône de votre serveur Discord dans la liste des serveurs et sélectionnez **Copier l'ID du serveur** (il s'agit de votre identifiant de guilde). Collez-le sous `XURUVOIP_DISCORD_GUILD_ID` dans `.env`.
   * Cliquez avec le bouton droit sur le canal vocal Discord cible auquel vous souhaitez que le bot rejoigne et sélectionnez **Copier l'ID du canal**. Collez-le sous `XURUVOIP_DISCORD_CHANNEL_ID` dans `.env`.

4. **Canal radio du serveur Map Go :**
   * Configurez `XURUVOIP_DISCORD_BRIDGE_CHANNEL` avec le nom exact du canal radio que vous souhaitez ponter (par exemple `Général`, `Bravo`, `Alpha`, etc.). Tout audio transmis sur la fréquence radio de ce serveur Go sera diffusé de manière bidirectionnelle sur le canal vocal Discord !

### Construire le serveur à partir des sources

####Linux```bash
cd server


GOOS="linux" GOARCH="amd64" go build .
# a "server" linux binary will be created in the current directory
```
#### Fenêtres```powershell
cd server 

$env:GOOS="windows"
$env:GOARCH="amd64"
go build .
# a "server.exe" windows binary will be created in the current directory
```
### Exécution du serveur

#### De la source :```bash
cd server
go run .
```
#### Depuis le binaire :
##### Fenêtres```powershell
.\server.exe
```
#####Linux```bash
./server
```
### 🖥️ Configuration et déploiement de serveurs sans tête

Pour les installations sans tête permanentes et prêtes pour la production, le serveur doit s'exécuter en tant que démon/service système en arrière-plan qui démarre automatiquement au démarrage et redémarre en cas de panne.

#### 1. Configuration du réseau et du pare-feu
Assurez-vous que les ports entrants définis dans votre fichier `.env` sont ouverts sur votre pare-feu hôte. Valeurs par défaut : `8888` en TCP pour les positions et le portail admin, `8888` en UDP pour les diagnostics réseau, et `8889` en UDP pour l'audio spatial :
* **Linux (UFW) :**  ```bash
  sudo ufw allow 8888/tcp
  sudo ufw allow 8888/udp
  sudo ufw allow 8889/udp
  sudo ufw reload
  ```
* **Linux (pare-feu) :**  ```bash
  sudo firewall-cmd --zone=public --add-port=8888/tcp --permanent
  sudo firewall-cmd --zone=public --add-port=8888/udp --permanent
  sudo firewall-cmd --zone=public --add-port=8889/udp --permanent
  sudo firewall-cmd --reload
  ```
---

#### 2. Déploiement Linux (systemd)

Le dépôt fournit une unit durcie, `server/xuruvoip.service`. Elle exécute le serveur sous un utilisateur dédié non privilégié `xuruvoip` et stocke toutes les données (`.env`, base de données, certificat, enregistrements) dans `/var/lib/xuruvoip`.

```bash
sudo useradd --system --no-create-home --home-dir /var/lib/xuruvoip --shell /usr/sbin/nologin xuruvoip
sudo install -D -o root -g root -m 0755 xuruvoip-server-linux-x64 /opt/xuruvoip/xuruvoip-server-linux-x64
sudo install -o root -g root -m 0644 server/xuruvoip.service /etc/systemd/system/xuruvoip.service
sudo systemctl daemon-reload
sudo systemctl enable --now xuruvoip
journalctl -u xuruvoip -f
```

Les réglages sont dans `/var/lib/xuruvoip/.env` (redémarrez avec `sudo systemctl restart xuruvoip` après modification). Consultez le [guide de configuration du serveur](../doc/server_guide.md#running-as-a-linux-service-systemd) pour les mises à jour, les ports inférieurs à 1024 et la migration depuis une ancienne installation en root.

---

#### 3. Déploiement Windows (NSSM)

Pour exécuter le serveur en tant que service Windows natif en mode sans tête, il est recommandé d'utiliser le **Non-Sucking Service Manager (NSSM)** :

##### Étape A : Configurer les répertoires
Extrayez/copiez « xuruvoip-server-windows-x64.exe » dans un dossier de serveur dédié (par exemple « C:\XuruVoipServer »).

##### Étape B : initialiser la configuration
Ouvrez un terminal PowerShell en tant qu'administrateur et exécutez le binaire une fois pour générer les fichiers :```powershell
cd C:\XuruVoipServer
.\xuruvoip-server-windows-x64.exe
```
*Appuyez sur « Ctrl+C » une fois le démarrage terminé.* Personnalisez le fichier « .env » généré selon vos besoins.

##### Étape C : Installer le service via NSSM
Téléchargez NSSM et installez le service en exécutant :```powershell
# Open NSSM GUI installer
.\nssm.exe install XuruVoipServer "C:\XuruVoipServer\xuruvoip-server-windows-x64.exe"
```
Dans la fenêtre contextuelle NSSM, configurez :
* **Chemin :** `C:\XuruVoipServer\xuruvoip-server-windows-x64.exe`
* **Répertoire de démarrage :** `C:\XuruVoipServer`
* Cliquez sur **Installer le service**.

##### Étape D : Démarrer le service
Démarrez le service à l'aide de PowerShell ou de Services Manager (`services.msc`) :```powershell
Start-Service -Name XuruVoipServer
```
---

### Créer et exécuter le client

#### Exigences
- Windows 10/11
- SDK .NET 9.0 (prise en charge WPF)

#### Compiler et exécuter :```powershell
cd client
dotnet run
```
### Installation du package de version

Étant donné que le programme d'installation et les exécutables ne sont pas signés numériquement, Windows SmartScreen peut les bloquer initialement. Vous pouvez facilement les débloquer en utilisant le menu des propriétés.

* **Option A : Gestionnaire de packages Windows (winget) - (Recommandé)**
  1. Ouvrez un terminal (PowerShell ou Invite de commandes).
  2. Exécutez la commande suivante pour installer le client :
     ```powershell
     winget install XuruDragon.XuruVOIPClient
     ```

* **Option B : programme d'installation MSI**
  1. Téléchargez « XuruVoipClient-win-x64.msi » depuis la [page des versions](https://github.com/XuruDragon/XuruVOIP/releases).
  2. Pour empêcher Windows SmartScreen de bloquer l'installation :
     - Cliquez avec le bouton droit sur le fichier téléchargé « XuruVoipClient-win-x64.msi » et sélectionnez **Propriétés**.
     - Dans la fenêtre des propriétés sous l'onglet *Général*, cochez la case **Débloquer** en bas.
     - Cliquez sur **Appliquer**, puis fermez la fenêtre Propriétés.
  3. Double-cliquez sur le fichier pour exécuter le programme d'installation et suivez les instructions affichées.
     *(Remarque : vous verrez une invite standard de contrôle de compte d'utilisateur Windows « Éditeur inconnu » ; cliquez simplement sur **Oui** ou **Exécuter** pour continuer.)*

* **Option C : version ZIP portable**
  1. Téléchargez « XuruVoipClient-win-x64.zip » depuis la [page des versions](https://github.com/XuruDragon/XuruVOIP/releases).
  2. Extrayez les fichiers du package ZIP dans n'importe quel dossier de votre choix (par exemple, `C:\Games\XuruVoip`) :
  3. Cliquez ensuite avec le bouton droit sur le fichier extrait « XuruVoipClient.exe » et sélectionnez **Propriétés**.
     - Dans la fenêtre des propriétés sous l'onglet *Général*, cochez la case **Débloquer** en bas.
     - Cliquez sur **Appliquer**, puis fermez la fenêtre Propriétés.
  4. Double-cliquez sur « XuruVoipClient.exe » pour exécuter le client directement sans l'installer.

## 📱 Intégration de l'application Companion et du Stream Deck

XuruVOIP comprend un service Web Companion App intégré et un plugin Stream Deck officiel vous permettant de surveiller et de déclencher des actions vocales directement à partir d'appareils secondaires ou de clés physiques.

### 1. Activation de l'application compagnon et du MFD de la carte tactique
Par défaut, le serveur HTTP local de l'application compagnon et le mode carte tactique sont désactivés pour économiser les ressources système. Pour les activer :
1. Ouvrez le client XuruVOIP et cliquez sur l'icône **Paramètres**.
2. Dans l'onglet **Général**, cochez la case **Activer le serveur HTTP compagnon** (port par défaut : `8891`).
3. Pour activer l'affichage radar, cochez la case imbriquée **Activer la carte de copilote tactique (MFD)**.
4. Cliquez sur **Enregistrer et fermer** pour appliquer.
5. Accéder au tableau de bord : Ouvrez `http://localhost:8891` dans un navigateur sur votre PC, tablette ou téléphone. Si le mode carte est activé, un nouvel onglet **🗺️ Carte tactique** sera disponible, affichant un écran radar HUD basé sur Canvas qui suit la position en temps réel de votre personnage, son cap, les contacts de l'équipage dans la même zone et les indicateurs d'activité du haut-parleur. Vous pouvez cliquer sur le bouton **Afficher QR** à côté du champ du port compagnon dans les paramètres pour générer un code QR de connexion et copier le lien de connexion, vous permettant de scanner et de vous connecter facilement depuis vos appareils mobiles sur le même réseau local. L'onglet Contrôles comprend également une section **Mélangeur Audio** (Audio Mixer) pour régler en temps réel les volumes individuels de la Proximité, de la Radio et du Profil. L'onglet Contrôles comprend également une section **Mélangeur Audio** (Audio Mixer) pour régler en temps réel les volumes individuels de la Proximité, de la Radio et du Profil.

---

### 2. Installation du plugin Stream Deck
Le package de version inclut le fichier `.streamDeckPlugin` préemballé.
1. Téléchargez « com.xurudragon.xuruvoip.streamDeckPlugin » depuis la [page des versions](https://github.com/XuruDragon/XuruVOIP/releases).
2. Double-cliquez sur le fichier pour l'installer directement sur votre logiciel Elgato Stream Deck. 
   *(Vous pouvez également extraire et copier manuellement le dossier `com.xurudragon.xuruvoip.sdPlugin` dans `%appdata%\Elgato\StreamDeck\Plugins\`)*
3. Une fois installée, une nouvelle catégorie d'action appelée **XuruVOIP** apparaîtra dans la liste de droite de votre application de bureau Stream Deck.

---

### 3. Ajout et configuration d'actions
Vous pouvez glisser et déposer l'une des 32 actions suivantes sur vos touches Stream Deck :
* 🎤 **Proximity Mute** : active la mise en sourdine du microphone de proximité sortant.
* 📻 **Radio Mute** : active la mise en sourdine du microphone radio sortant.
* 👤 **Profile Mute** : active la désactivation du microphone du profil sortant.
* 🤫 **Toggle Whisper** : active/désactive le mode chuchotement furtif (limite de proximité de 10 m).
* 🔊 **Audio Proximity Mute** : active la mise en sourdine de la lecture de proximité entrante.
* 🔊 **Audio Radio Mute** : active la sourdine de la lecture de la radio entrante.
* 🔊 **Audio Profile Mute** : active la mise en sourdine de la lecture du profil entrant.
* 🪖 **Basculer le casque** : Bascule la visière de votre casque de combinaison spatiale vers le bas ou vers le haut.
* 🔄 **Cycle Radio** : passe d'une chaîne de radio disponible à l'autre.
* 📢 **PA Broadcast** : Touche Push-to-Talk pour diffuser sur le système d'adresse publique (PA) du vaisseau.
* 📡 **Beacon Mode** : Active/désactive le mode relais radio / balise.
* 🎙️ **Voice Command Macro** : Déclenche une macro de commande vocale personnalisée simulée en arrière-plan (configurable via les paramètres).
* 🎧 **Toggle Loopback** : active/désactive le retour diagnostic du microphone local.
* 📸 **Capture Screenshot** : déclenche une capture d'écran en jeu.
* 💬 **Intercom Status** : Affiche l'état de l'interphone du vaisseau (`NORMAL`, `SHIELD HIT`, `CRIT PWR`, `QUANTUM`) et fait défiler les états de simulation lorsque vous appuyez dessus.
* 🗺️ **Location Telemetry** : Affiche votre zone système actuelle et la télémétrie des coordonnées $(X, Y, Z)$ sur la touche.
* 📞 **Initiate Hail** : Initie un appel de vaisseau à vaisseau vers le joueur le plus proche.
* 📞 **Accept/Answer Hail** : Accepte un appel de hailing entrant.
* 📞 **Decline/End Hail** : Refuse un appel entrant ou raccroche un appel actif.
* 🔤 **Toggle Translation** : Active ou désactive la traduction des sous-titres sur le HUD.
* 🎧 **Toggle HRTF** : Active ou désactive le rendu spatial HRTF binaural.
* 📊 **Toggle Spectrogram** : Active ou désactive l'affichage du spectrogramme 3D sur le HUD.
* **Toggle Voice Commands** : Active ou désactive l'écoute des commandes vocales hors ligne.
* **Cycle HUD Theme** : Fait défiler les thèmes d'accent des constructeurs (Aegis, Anvil, Drake, RSI, Origin).
* **Toggle Noise Gate** : Active ou désactive le noise gate du microphone.
* **Toggle PTT Latch** : Active ou désactive le mode verrouillage du Push-to-Talk.
* **Toggle TTS Relay** : Active ou désactive le relais d'accessibilité Text-To-Speech.
* **Toggle Wake Word** : Active ou désactive le moteur de mot d'activation hors ligne.
* **Radio Channel Dial** (molette Stream Deck +) : Tourner pour changer de canal radio, appuyer pour couper le micro radio.
* **Adjust Exertion/G-Force** (molette Stream Deck +) : Tourner pour modifier les valeurs simulées de force G ou d'effort.
* **Voice Changer Dial** (molette Stream Deck +) : Tourner pour changer de profil de modificateur de voix, appuyer pour l'activer ou le désactiver.
* **Theme Selector Dial** (molette Stream Deck +) : Tourner pour changer le thème d'accent du HUD, appuyer pour passer au suivant.

#### Configuration (inspecteur de propriétés) :
Pour chaque action que vous faites glisser sur une touche, cliquez dessus et configurez les paramètres dans le panneau **Property Inspector** en bas :
* **Companion Port** : Définissez-le pour qu'il corresponde au port configuré dans les paramètres de votre client WPF (par défaut : `8891`).
* **Voice Command** (Voice Command Macro uniquement) : Saisissez la commande textuelle à exécuter (ex. `"close visor"`, `"open hangar"`).
* **Rétroaction dynamique** : Les actions mettent à jour leurs icônes et leurs états en temps réel. Les bascules s'affichent en cyan/rouge, l'état de l'interphone fait défiler 4 états et la télémétrie de localisation affiche les coordonnées.
* **Affichage de la fréquence en direct** : La touche **Cycle Radio** affichera dynamiquement le nom de la fréquence actuellement active (par exemple « 120,5 » ou « Général ») directement sur le bouton physique en temps réel !

---

## 👥 Crédits

Développé par **[@XuruDragon](https://github.com/XuruDragon)** en collaboration avec **Antigravity IDE**.




