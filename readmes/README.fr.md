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

XuruVoip est une **suite de communication vocale 3D (VoIP)** sécurisée et spatialisée, conçue spécifiquement pour **Star Citizen**. Elle se compose d'un serveur Go et d'un client Windows (WPF) doté d'une application Companion intégrée (interface web locale), ainsi que d'un plugin Elgato Stream Deck.

### 🎯 Objectif du projet
L'objectif de XuruVoip est d'offrir aux événements Star Citizen, aux organisations de jeu de rôle et aux escouades tactiques un **niveau inédit d'immersion sonore et de confort opérationnel**. Le client lit votre position dans l'overlay de débogage affiché à l'écran par le jeu (OCR[^ocr]) et confirme votre session, votre casque et les événements quantiques à partir de `Game.log`. XuruVoip place ensuite les voix des joueurs dans l'espace 3D, simule les atmosphères planétaires et le vide spatial, et achemine automatiquement les communications de vaisseau et tactiques.

---

### 🗺️ Sommaire

| Section | Description |
| :--- | :--- |
| [📖 Guide détaillé des fonctionnalités](../doc/functionnalities.md) | Explication technique et utilisateur des 40 fonctionnalités implémentées. |
| [📖 Guides utilisateur non techniques](#-guides-utilisateur-non-techniques) | Guides pas à pas pour le client, le serveur et le Stream Deck, et référence du protocole. |
| [🔄 Compatibilité et mise à niveau](#-compatibilité-et-mise-à-niveau-depuis-la-100-rc1) | Ce qui change lors d'une mise à niveau depuis la 1.0.0-RC1. |
| [📸 Captures d'écran et interface](#-captures-décran-et-interface) | Écrans du client, portail d'administration et paramètres. |
| [🗂️ Structure du projet](#️-structure-du-projet) | Organisation du dépôt et rôle des dossiers. |
| [⚙️ Architecture du système](#️-architecture-du-système) | Comment le client, le serveur et les périphériques externes communiquent. |
| [💡 Aperçu des fonctionnalités principales](#-aperçu-des-fonctionnalités-principales) | Résumé des 40 fonctionnalités spatiales, radio et d'intégration. |
| [🛠️ Installer le client](#️-installer-le-client) | Installation via winget, MSI et ZIP portable. |
| [🖥️ Serveur XuruVoip (Go)](#️-serveur-xuruvoip-go) | Démarrage rapide du serveur, ports et liens vers le guide d'hébergement. |
| [📱 Application Companion et Stream Deck](#-intégration-de-lapplication-companion-et-du-stream-deck) | Tableau de bord pour téléphone et plugin Stream Deck. |

---

## 📖 Guides utilisateur non techniques

Si vous n'avez pas de formation en informatique, ces guides vous expliquent tout pas à pas :

* 📖 **[Guide détaillé des fonctionnalités](../doc/functionnalities.md)** : le fonctionnement de chaque fonctionnalité, comment l'utiliser et à quoi elle sert.
* 🎮 **[Guide utilisateur du client](../doc/client_guide.md)** : installation du client, suivi de position sur Star Citizen 4.10, périphériques audio, push-to-talk, onglets des paramètres, application Companion et dépannage.
* 🖥️ **[Guide de configuration du serveur](../doc/server_guide.md)** : hébergement d'un serveur, ports du pare-feu, services Linux et Windows, fichier de paramètres `.env`, pont vocal Discord et portail d'administration.
* 🎛️ **[Guide du plugin Stream Deck](../doc/streamdeck_guide.md)** : installation du plugin, les 32 actions et les profils prêts à l'emploi.
* 🔌 **[Protocole réseau](../doc/protocol.md)** : format des échanges entre le client et le serveur (WebSocket de position, paquets audio UDP, négociation de version, confiance dans le certificat) et l'API Companion locale.

---

## 🔄 Compatibilité et mise à niveau depuis la 1.0.0-RC1

La version 1.0.0-RC2 et les suivantes utilisent le **protocole réseau v2**, incompatible avec la 1.0.0-RC1 :

* **Mettez à jour le serveur, tous les clients et le plugin Stream Deck en même temps.** Un serveur refuse les clients utilisant une autre version du protocole (`unsupported_version`), et un client signale `server_outdated` lorsque le serveur est plus ancien. Le plugin Stream Deck de la RC1 est refusé par les clients plus récents.
* **Les préversions ne sont pas disponibles sur winget.** Installez la 1.0.0-RC2 et les autres préversions depuis la [page des versions][releases] (MSI ou ZIP).
* **Les paramètres du client sont migrés automatiquement :** les mots de passe et le jeton Companion sont chiffrés avec Windows DPAPI[^dpapi], la source de position passe une fois pour toutes en OCR (Star Citizen 4.10 n'écrit plus les coordonnées dans `Game.log`), et les téléphones doivent réactiver l'accès depuis le réseau local puis scanner le nouveau QR code.
* **Les données du serveur sont conservées** (`.env`, base de données, certificat, enregistrements). Le service Linux s'exécute désormais sous un utilisateur dédié avec ses données dans `/var/lib/xuruvoip`, et l'audio utilise l'UDP `8889` (le TCP `8889` n'est plus utilisé).
* **Les noms de joueur** doivent comporter de 3 à 32 caractères : lettres, chiffres, `_` et `-`.

Détails : [Guide du client](../doc/client_guide.md#-compatibility-and-upgrading-from-100-rc1), [Guide du serveur](../doc/server_guide.md#-compatibility-and-upgrading-from-100-rc1), [Guide du Stream Deck](../doc/streamdeck_guide.md#-compatibility-and-upgrading-from-100-rc1).

---

## 📸 Captures d'écran et interface

Les captures d'écran du client ont été prises avec une version antérieure : la fenêtre des paramètres actuelle compte dix onglets (voir le [Guide du client](../doc/client_guide.md#️-settings-window-overview)) et utilise par défaut la source de position OCR.

<details>
<summary>📸 Cliquez pour afficher les captures d'écran</summary>

### 1. Fenêtre principale du client
![Fenêtre principale du client](../screenshots/main.png)

### 2. Onglet Audio (contrôle de l'audio spatial 3D)
![Onglet Audio](../screenshots/audio.png)

### 3. Onglet Général (langue et sélection de Game.log)
![Onglet Général](../screenshots/general.png)

### 4. Onglet Connexion
![Onglet Connexion](../screenshots/connection.png)

### 5. Onglet Raccourcis
![Onglet Raccourcis](../screenshots/hotkeys.png)

### 6. Onglet Overlay (HUD Vulkan et DirectX)
![Onglet Overlay](../screenshots/overlay.png)

### 7. Onglet OCR (source de position ; affiché avec le lecteur Game.log, qui ne fonctionne que jusqu'à Star Citizen 4.9)
![Onglet OCR](../screenshots/ocr.png)

### 8. Page de connexion du portail web d'administration
![Page de connexion du portail web d'administration](../screenshots/admin_login.png)

### 9. Tableau de bord du portail web d'administration
![Tableau de bord du portail web d'administration](../screenshots/admin_dashboard.png)

### 10. Joueurs du portail web d'administration
![Joueurs du portail web d'administration](../screenshots/admin_players_list.png)

### 11. Liste des administrateurs du portail web d'administration
![Liste des administrateurs du portail web d'administration](../screenshots/admin_admin_list.png)

### 12. Liste des bannissements du portail web d'administration
![Liste des bannissements du portail web d'administration](../screenshots/admin_ban_list.png)

</details>

---

## 🗂️ Structure du projet

- **/server** : serveur Go. `voip/core` (état, règle de proximité, configuration, sécurité), `voip/position` (WebSocket sécurisé pour les positions), `voip/audio` (relais audio UDP, pont Discord, enregistrements), `voip/admin` (portail d'administration ; ses pages dans `voip/admin/web` sont intégrées avec `go:embed`). `xuruvoip.service` est l'unité systemd durcie.
- **/client** : client Windows WPF (.NET 9). `Composition/AppComposition.cs` est la racine de composition qui construit les services et les contrôleurs ; `Controllers/` contient le suivi de position, les raccourcis, les appels (hails), la radio et l'état des joueurs distants ; `Services/` contient l'audio, l'OCR, le réseau, le serveur Companion et les autres services ; `Resources/Companion/dashboard.html` est le tableau de bord Companion, intégré à l'exécutable.
- **/streamdeck** : plugin Stream Deck (TypeScript) et générateur de profils.
- **/doc** : guides utilisateur et référence du protocole.

---

## ⚙️ Architecture du système

Le client envoie les positions via un WebSocket sécurisé et la voix en UDP. Le plugin Stream Deck et le tableau de bord pour téléphone ne communiquent qu'avec le serveur HTTP local du client.

```mermaid
graph TB
    subgraph GAME ["Star Citizen (même PC)"]
        OVL["Overlay de débogage r_DisplayInfo"]
        LOG["Game.log"]
    end

    subgraph CLIENT ["Client WPF XuruVoip"]
        direction TB
        subgraph POS ["Suivi de position"]
            OCR["OCR Tesseract, multi-passes"]
            GLC["Confirmation Game.log : shard, sortie du jeu, casque, arrivée quantique"]
            QT["Détecteur de voyage quantique"]
            PTC["Contrôleur de suivi de position"]
        end
        subgraph CAP ["Capture"]
            MIC["Microphone"] --> VAD["PTT ou VAD WebRTC avec maintien"]
            VAD --> FX["Noise gate, changeur de voix, filtres casque et chuchotement"]
            FX --> ENC["Encodeur Opus"]
        end
        subgraph PLAY ["Lecture"]
            JB["Tampon de gigue et décodeur Opus"] --> DSP["Effets radio, occlusion, réverbération, PA et interphone"]
            DSP --> SPA["Panoramique 3D ou HRTF, atténuation avec la distance"]
            SPA --> MIX["Mixeur et limiteur"]
            MIX --> OUT["Périphérique de sortie"]
        end
        HUD["Overlay HUD : radar, sous-titres, transcription Whisper"]
        COMP["Serveur HTTP Companion, 127.0.0.1:8891"]
        TEL["Télémétrie UDP, 127.0.0.1:8895"]
        WS["Client WebSocket de position"]
        UDP["Client audio UDP"]
    end

    subgraph SERVER ["Serveur Go XuruVoip"]
        HUB["Hub de position : authentification, règle de proximité, appels, interphones"]
        AUD["Relais audio UDP"]
        DB["Base de données SQLite"]
        ADM["Portail web d'administration /admin"]
        DBR["Pont vocal Discord"]
    end

    OVL -->|"capture d'écran"| OCR
    LOG -->|"lecture du journal"| GLC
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
    DISC["Salon vocal Discord"] <--> DBR
    SD["Plugin Stream Deck"] -->|"interrogation HTTP chaque seconde"| COMP
    PHONE["Navigateur du téléphone"] -->|"HTTP avec jeton d'accès, sur activation"| COMP
    BROWSER["Navigateur de l'administrateur"] -->|"HTTPS, TCP 8888"| ADM
    TEL --> SIM["Matériel de sim-pit"]
```

* **Source de position :** l'OCR de l'overlay `r_DisplayInfo` est la seule source de position sur Star Citizen 4.10. `Game.log` confirme la session (shard, sortie du monde du jeu) et fournit les événements de casque et d'arrivée quantique ; le lecteur de position Game.log ne fonctionne que jusqu'à Star Citizen 4.9.
* **Règle de proximité :** le serveur compare les joueurs d'un même shard, dans la même zone ou dans le même référentiel planète/système ([référence du protocole](../doc/protocol.md#proximity-rule)). Le radar, la carte Companion et les cibles d'appel utilisent la même règle.
* **Fonctionnement interne du client :** `AppComposition` crée chaque service et chaque contrôleur par injection via le constructeur ; le view model principal conserve l'état de l'interface et délègue aux contrôleurs.

---

## 💡 Aperçu des fonctionnalités principales

Le [Guide détaillé des fonctionnalités](../doc/functionnalities.md) décrit chaque fonctionnalité ; le [Guide du client](../doc/client_guide.md) indique où l'activer.

### 1. Audio spatial 3D en temps réel
* **Panoramique stéréo dynamique :** projette les coordonnées de l'interlocuteur distant sur les vecteurs de direction Avant et Droite de l'auditeur pour calculer le panoramique gauche/droite avec une formule à puissance constante.
* **Levée de l'ambiguïté avant/arrière :** atténue le volume de 25 % si l'interlocuteur se trouve derrière l'auditeur.
* **Atténuation avec la distance :** les voix de proximité diminuent linéairement avec la distance (jusqu'à zéro à 50 mètres, ou 10 mètres en mode Chuchotement).
* **Hiérarchie des zones et shards :** les joueurs situés dans des zones voisines d'une même planète ou d'un même système sont comparés dans ce référentiel commun ; des joueurs sur des shards de serveur de jeu différents ne sont jamais à proximité.

### 2. Acoustique selon le lieu et occlusion dans les vaisseaux et bunkers
* **Occlusion par les ponts et les murs :** si les joueurs sont sur des ponts différents (par ex. Carrack, Hercules) ou dans des pièces différentes (par ex. bunkers), un filtre passe-bas (fréquences de coupure de 300 Hz à 900 Hz) et une atténuation du volume sont appliqués.
* **Réverbération environnementale :** utilise des mots-clés du nom de la zone pour appliquer des réglages de réverbération pour les **grottes**, les **bunkers** et les **hangars**.

### 3. Simulation atmosphérique du casque et de l'EVA
* **Coupure en EVA :** le serveur cesse de relayer la voix de proximité des joueurs dont la zone est détectée comme l'espace, ce qui oblige à utiliser les canaux radio.
* **Respirateur de la visière :** simule la pressurisation lorsque la visière est baissée : un son de respiration basse fréquence et le bourdonnement du ventilateur de la combinaison sur deux fréquences (50 Hz + 100 Hz) sont ajoutés au signal du microphone.
* **Synchronisation automatique de la visière :** lit les lignes de casque de `Game.log` (toujours écrites par Star Citizen 4.10) pour détecter quand un casque est mis ou retiré. Un bouton **Détecter** dans l'onglet **Général** trouve votre `Game.log` de Star Citizen (LIVE, puis PTU et EPTU).

### 4. Changeur de voix science-fiction et modulateurs de combinaison
* **Filtres DSP en temps réel :** décalage de hauteur dans le domaine temporel, flanger, modulation en anneau, saturation douce (tanh) et bitcrushing.
* **Préréglages d'ambiance :** profils de voix **Alien**, **Cyborg**, **Robotic** ou **Pitch Shift** (0,5x à 2,0x).
* **Curseurs de modulation personnalisés :** réglage fin de la hauteur, de la fréquence et du mélange de la modulation en anneau, de la profondeur, de la vitesse et du retour du flanger, et des paramètres de bitcrush.

### 5. Dégradation radio immersive et bips
* **Filtrage passe-bande :** modélise les filtres radio avec des coupures basse et haute sur les canaux radio ou lorsque la visière de la combinaison est baissée.
* **Dégradation du signal radio :** rétrécit la bande et ajoute du bruit statique à mesure que la distance approche de la limite de portée radio.
* **Bips radio sonores :** joue des bips d'ouverture et de fermeture lors des émissions sur les canaux radio, avec quatre profils (Military, Industrial, Alien, Vintage) et un concepteur personnalisé.
* **Délai radio selon la distance planétaire :** simule le délai de propagation du signal ($\approx 3.3\text{ ms}$ par kilomètre, jusqu'à 3000 ms).
* **Bips PTT personnalisés :** utilise vos propres fichiers WAV/MP3 (`radio_key_down` et `radio_key_up`) placés dans le dossier `Resources/`.

### 6. Interphone de vaisseau automatique
* **Canaux d'interphone de véhicule :** monter à bord d'un véhicule abonne automatiquement les joueurs à un canal radio dynamique `Intercom_<ContainerID>`.
* **Priorité au pilote (ducking) :** lorsqu'un joueur assis dans un cockpit ou au poste de conduite émet sur l'interphone, le reste de l'audio de proximité est atténué de 85 %.
* **Dégradation dynamique de l'interphone :** les canaux d'interphone se dégradent selon l'état du véhicule (désactivé par défaut, chaque sous-effet peut être activé séparément) :
  * **Impacts sur les boucliers :** salves de parasites et crépitements (2,5 secondes).
  * **Énergie critique :** bourdonnement de basse tension, distorsion par écrêtage doux et hauteur abaissée.
  * **Voyage quantique :** balayage flanger/phaser par filtre en peigne et sifflement aigu.
  * *Star Citizen 4.10 : le voyage quantique commence lorsque la vitesse OCR dans le référentiel de la planète ou du système stellaire dépasse 5 000 km/s sur deux captures consécutives, et se termine sur la ligne `Quantum Drive Arrived` de Game.log (solutions de repli : vitesse repassée sous 1 000 km/s, délai de 10 minutes, sortie du monde du jeu). Les motifs de journal des impacts sur les boucliers et de l'énergie critique ne sont pas vérifiés sur Star Citizen 4.10.*
* **Délai de nettoyage :** le serveur supprime un canal d'interphone 5 minutes après que le dernier joueur a quitté le vaisseau.

### 7. Overlay HUD compatible Vulkan et radar tactique 2D
* **Overlay Win32 transparent aux clics :** un overlay HUD sans bordure affichant les connexions VoIP, les canaux et qui parle (Star Citizen en mode fenêtré sans bordure).
* **Personnalisation interactive du HUD :** thème (Aegis, Anvil, Drake, RSI, Origin), position et éléments visibles (mini-radar, liste des interlocuteurs, en-tête de connexion) depuis les paramètres ou l'application Companion.
* **Indicateur d'état de l'interphone :** affiche `⚡ INTERCOM: STATIC BURST`, `⚡ INTERCOM: POWER LOSS` ou `⚡ INTERCOM: QUANTUM WAVE` tant qu'un effet d'interphone est actif.
* **Mini-radar tactique :** un radar orienté selon votre cap montrant les joueurs que vous entendez en proximité, avec des anneaux pulsants autour de ceux qui parlent.
* **Indicateurs d'élévation 3D :** affiche des flèches de direction verticale et des écarts de hauteur (par ex. `Bob (▲ 12m)`) lorsque la séparation verticale atteint 2 mètres ou plus.
* **Sous-titres par reconnaissance vocale :** transcrit l'audio reçu en sous-titres sur le HUD avec un modèle Whisper hors ligne (`ggml-tiny.bin`).

### 8. Commandes vocales PTT mains libres
* **Appuyer pour commander :** maintenir la **Touche de commande vocale (PTT)** coupe votre voix sortante et enregistre la commande ; au relâchement, elle est transcrite localement avec le modèle Whisper.
* **Commandes prises en charge :** visière/casque, coupures du microphone, choix du canal radio, préréglages du changeur de voix, 34 commandes de vaisseau simulées, capture d'écran et macros vocales. La liste complète se trouve dans la [référence des commandes vocales](../doc/functionnalities.md#voice-commands-reference).
* **Reconnaissance de mots-clés multilingue :** anglais, français, allemand, espagnol, portugais, japonais et chinois.
* **Filtre de seuil de confiance :** un curseur écarte les correspondances peu fiables.
* *Désactivé par défaut ; l'activation télécharge le modèle Whisper hors ligne (environ 75 Mo), dont la taille et l'empreinte SHA-256 sont vérifiées avant utilisation.*

### 9. Application Companion et API REST
* **Serveur web HTTP local :** sert le tableau de bord sur un port configurable (`8891` par défaut, désactivé par défaut), uniquement sur `127.0.0.1` sauf si l'accès depuis le réseau local est activé.
* **Accès depuis un téléphone :** sur activation explicite ; les appareils du réseau local doivent présenter le jeton d'accès de l'installation, inclus dans le QR code affiché par le client.
* **Tableau de bord :** onglets Contrôles, HUD, Carte et Réseau, pour activer ou couper les micros, changer de canal, gérer le casque, le changeur de voix et plus encore depuis un téléphone ou un second écran.
* **API REST :** `GET /api/status` et `POST /api/action`, avec l'en-tête `X-XuruVoip-Client` sur chaque requête ([API Companion](../doc/protocol.md#4-companion-api-local-http)).

### 10. Plugin Stream Deck
* **Pack d'actions Stream Deck :** 32 actions (28 touches et 4 molettes Stream Deck +) pour les coupures du microphone et de l'audio, le casque, les canaux radio, le PA, les appels, les bascules et la télémétrie.
* **Icônes de touches dynamiques :** le plugin interroge chaque seconde l'API HTTP Companion locale du client et met à jour l'état des touches ; il s'exécute sur le même PC et n'a pas besoin de jeton d'accès.
* **Titre de fréquence en direct :** affiche le nom du canal radio actif sur la touche.

### 11. Pont vocal Discord
* **Relais audio bidirectionnel :** relaie les communications entre un canal radio du serveur et un salon vocal Discord.
* **Correspondance des pseudonymes :** affiche en jeu les interlocuteurs Discord avec leur pseudonyme sur le serveur Discord.
* **Suivi dynamique de fréquence :** peut suivre le canal actif d'un leader configuré ou des joueurs ayant le profil Command/Leader.

### 12. Sécurité, rotation des journaux et radar canvas d'administration
* **Durcissement du serveur :** limitation de débit, verrouillage après échecs de connexion, nombre maximal de joueurs, files d'écriture par connexion, reprise après plantage, validation des entrées, et sessions d'administration qui expirent après 2 heures et sont révoquées lorsqu'un administrateur est supprimé ou change de mot de passe.
* **Connexions de confiance :** TLS avec épinglage du certificat à la première utilisation[^tofu] dans le client, et négociation de version avant l'authentification.
* **Rotation quotidienne des journaux :** archivage des journaux au démarrage, en ne conservant que les 5 plus récents.
* **Tableau de bord d'administration :** panneau web d'administration en temps réel avec une carte radar 2D interactive (zoom, déplacement, traces des joueurs).

### 13. Distorsion de la voix due aux forces G et à l'effort physique
* **Indisponible depuis Star Citizen 4.10 :** `Game.log` ne contient plus les valeurs de force G ni d'endurance, ce paramètre est donc grisé dans le client. L'effet lui-même est conservé et réagit toujours aux valeurs manuelles de l'application Companion et de la molette Stream Deck.
* **Trémolo et décalage de hauteur :** sous de fortes forces G, l'audio sortant est modulé par un trémolo (4 à 10 Hz, jusqu'à 40 % de profondeur) et abaissé en hauteur (de 1,0 à 0,85).
* **Respiration haletante :** superpose un bruit de halètement/respiration qui suit le niveau d'effort.

### 14. Relais radio tactique et balises répéteurs multi-sauts
* **Routage du signal multi-sauts :** les joueurs peuvent activer le mode balise (**Agir comme une balise répéteur radio**) pour servir de répéteur radio. Si deux joueurs sont hors de portée radio directe (au-delà de 1500 m), le client récepteur applique l'algorithme du plus court chemin de Dijkstra sur les répéteurs actifs.
* **Dégradation selon le pire saut :** une transmission relayée (jusqu'à 8000 m) est dégradée selon son plus mauvais saut plutôt que selon la distance en ligne droite.
* **État dynamique :** l'état des répéteurs est synchronisé via le WebSocket de position du serveur.

### 15. Système de diffusion générale (PA) du vaisseau
* **Diffusion audio à tout le vaisseau :** diffuse des annonces vocales à tous les membres d'équipage du même véhicule (`ContainerID`) et du même shard.
* **DSP du PA et sonnerie klaxon :** les transmissions PA ignorent la proximité locale et les coupures radio, sont jouées au centre, commencent par un carillon science-fiction et utilisent un filtre de mégaphone avec la réverbération du vaisseau.

### 16. Télémétrie pour matériel externe (synchronisation UDP de sim-pit)
* **Synchronisation UDP en temps réel :** lorsqu'elle est activée, le client diffuse toutes les 100 ms ses états VoIP et de casque en JSON vers `127.0.0.1:8895` (port configurable).
* **Contenu de la télémétrie :** états d'émission (`IsTransmittingProximity`, `IsTransmittingRadio`), états de réception (`IsReceivingProximity`, `IsReceivingRadio`), état de la visière (`HelmetVisorDown`), canal actif et zone actuelle.
* **Prêt pour l'intégration matérielle :** pour des LED Arduino, des voyants de sim-pit et d'autres matériels personnalisés.

### 17. Simulation de la densité de l'atmosphère planétaire
* **Adaptation de la portée sonore :** les portées de proximité sont ajustées selon la densité de l'atmosphère planétaire (par ex. décroissance 3,5x plus rapide sur Cellin, 0,75x plus lente sur Crusader), d'après le nom de la zone.
* **Étouffement en atmosphère ténue :** à l'extérieur, sur les lunes à atmosphère ténue, les voix sont étouffées par un filtre passe-bas (par ex. 800 Hz sur Cellin).
* **Exception en intérieur pressurisé :** ignorée dans les cabines de vaisseau, les installations et les stations. Désactivé par défaut.

### 18. Enregistreur vocal post-opération et portail AAR
* **Conteneur Ogg/Opus sans surcoût :** enregistre directement les paquets Opus dans des fichiers `.ogg` lisibles par un navigateur, sans transcodage côté serveur.
* **Enregistrement ciblé par l'administrateur :** n'enregistre que les cibles de proximité, de canal radio ou de profil activées depuis le portail d'administration (nécessite `XURUVOIP_ENABLE_AAR_RECORDING=1`).
* **Chronologie d'activité canvas :** affiche les périodes d'émission sur une chronologie ; les administrateurs peuvent écouter ou supprimer les extraits.

### 19. Système d'appel (hail) de vaisseau à vaisseau
* **Appels privés :** appels privés directs entre joueurs situés à moins de 5 000 m (même shard, même zone ou même référentiel planète/système).
* **Voix mains libres pendant l'appel :** la voix est envoyée automatiquement pendant les appels, sans push-to-talk.
* **Tonalités d'appel :** tonalité de numérotation, sonnerie, tonalités de connexion et de déconnexion synthétisées.

### 20. Sous-titres traduits en temps réel sur le HUD de la visière
* **Traducteur de phrases dynamique :** traduit entre 7 langues les phrases militaires et de vol courantes des voix reçues.
* **Préfixe des sous-titres HUD :** affiche le texte traduit sur le HUD, précédé de `[FROM -> TO]`.
* **Chargement de Whisper à la demande :** télécharge le modèle Whisper en arrière-plan si nécessaire.

### 21. Audio spatial binaural HRTF
* **Simulation physique des oreilles :** simule l'effet d'ombre de la tête à l'aide de l'ITD (différence interaurale de temps) et d'une atténuation passe-bas ILD (différence interaurale de niveau).
* **Compatibilité stéréo :** indices audio 3D avec un casque stéréo standard.

### 22. Spectrogramme 3D sur le HUD de la visière
* **Télémétrie FFT en overlay :** calcule en temps réel des FFT sur 64 points des voix reçues.
* **Visualisation dynamique sur le HUD :** affiche 8 bandes spectrales à côté des interlocuteurs actifs sur le HUD.

### 23. Commandes de vaisseau à la voix
* **Traduction de la parole en touches :** compare les commandes vocales (par ex. « open doors ») à des dictionnaires en 7 langues.
* **Frappes directes :** simule des appuis de touches avec l'API Win32 `keybd_event` (maintenus 50 ms, avec modificateurs), en utilisant les touches définies dans l'onglet **Raccourcis**.

### 24. Relecture 3D des AAR côté serveur
* **Journalisation des coordonnées :** pendant l'enregistrement, le serveur consigne toutes les 500 ms les coordonnées et les zones des joueurs dans un fichier `<session_id>_positions.jsonl`.
* **Relecture 3D WebGL synchronisée :** affiche le trajet 3D et les impulsions de parole dans une vue Three.js interactive, synchronisée avec l'audio enregistré.

### 25. Visionneuse intégrée de l'historique des sous-titres
* **Onglet des sous-titres :** la console de la fenêtre principale comporte un onglet **SOUS-TITRES AUDIO** à côté de la console système.
* **Historique des sous-titres :** liste jusqu'à 30 sous-titres et commandes vocales passés, avec leur horodatage et leur émetteur.

### 26. Assistant de calibration des commandes vocales Whisper
* **Simulation neutralisée :** pendant la calibration, les frappes simulées et les actions du client sont bloquées, ce qui permet de tester les commandes sans risque.
* **Correspondances en temps réel :** affiche le texte transcrit, le score de confiance et la commande reconnue dans la fenêtre des paramètres.

### 27. Mode Chuchotement (communications furtives) limité à 10 m
* **Portée de proximité de 10 m :** limite la portée de proximité à **10,0 m** côté client et côté serveur.
* **DSP optimisé pour le chuchotement :** passe le VAD dans son mode haute qualité, augmente le gain de capture de **+6 dB (2,0x)** et applique un **filtre passe-haut à 400 Hz**.
* **Activation :** raccourci global **Alt + W** (configurable), les paramètres, l'application Companion ou le Stream Deck ; le journal d'événements confirme le changement.

### 28. Capture d'écran en jeu déclenchée à la voix
* **Commande de capture mains libres :** reconnaît les commandes de capture d'écran localisées (par ex. en anglais `"take screenshot"`, en français `"capturer ecran"`).
* **Capture de la fenêtre active :** capture la fenêtre de Star Citizen avec la méthode GDI+ `CopyFromScreen`.
* **Enregistrement et flash HUD :** enregistre des fichiers PNG (`sc_screenshot_*.png`) dans `Images\XuruVOIP` (dossier de secours `%LOCALAPPDATA%\XuruVoip\Screenshots`) et fait clignoter une bordure verte sur l'overlay HUD.

### 29. Indicateur de saturation du microphone sur le HUD de la visière
* **Détection de surcharge en temps réel :** examine les échantillons capturés avant l'écrêtage.
* **Maintien de 800 ms :** reste actif 800 ms après qu'un échantillon a atteint les limites 16 bits.
* **Alerte sur l'overlay HUD :** affiche une bordure rouge autour de l'overlay HUD tant qu'il est actif (et `CLIP!` sur la touche de commande vocale du Stream Deck).

### 30. Squelch radio et générateur de tonalités personnalisés
* **Profils de bips :** profils de bips radio Military, Industrial, Alien, Vintage et Custom.
* **Paramètres synthétisés :** curseurs pour la fréquence de la tonalité, sa durée et la durée du squelch, ainsi qu'un concepteur de bips personnalisé (forme d'onde, balayage de fréquence, attaque/déclin).

### 31. Mode de diagnostic par retour de voix local
* **Mode de test de latence :** renvoie le son traité de votre microphone dans votre casque.
* **Délai de 200 ms :** le rejoue avec un délai de 200 ms pour simuler la latence réseau et éviter l'effet Larsen.

### 32. Thème OLED à contraste élevé de l'application Companion
* **Mode noir absolu :** fait passer le tableau de bord Companion sur un thème noir uni (`#000000`).
* **Mémorisation du thème :** enregistre le choix dans le `localStorage` du navigateur.

### 33. DSP de noise gate
* **Seuil RMS :** rend silencieuses les trames audio capturées sous un seuil configurable (-45 dB par défaut) avant la transmission.

### 34. Mode verrouillé du push-to-talk (PTT)
* **Émission en bascule :** un appui sur la touche PTT ouvre l'émission jusqu'à ce que la même touche soit de nouveau pressée.

### 35. Relais d'accessibilité par synthèse vocale (TTS)
* **Synthèse vocale locale :** lit à voix haute les sous-titres et les annonces d'appel, localement, avec la synthèse vocale de Windows.
* **Chat du jeu :** n'est plus disponible depuis Star Citizen 4.10 (les messages de chat ne sont pas écrits dans Game.log).

### 36. Exécuteur de séquences de macros vocales
* **Éditeur visuel de macros :** un onglet des paramètres (**Macros Vocales**) pour créer des macros, enregistrer des touches simulées, réordonner les étapes et définir les délais entre elles. Deux macros intégrées : « prepare for landing » et « prepare for combat ».

### 37. Sonneries d'appel propres à chaque constructeur
* **Ambiances sonores des constructeurs :** sonneries d'appel synthétisées dans le style d'Aegis, Anvil, Drake, Origin et RSI.

### 38. Assistant interactif de calibration audio
* **Test du microphone de 5 secondes :** dans **Périphériques & Niveaux**, **Tester le micro (5 s)** enregistre votre microphone (gain et noise gate appliqués, rien n'est transmis) puis le rejoue localement avec votre modificateur de voix, au choix en proximité, radio ou annonce. Nécessite une connexion au serveur.

### 39. Graphique réseau de l'application Companion
* **Diagnostic réseau :** trace la latence, la gigue, la perte de paquets et une estimation de la force du signal à partir du dernier diagnostic, avec un bouton pour en lancer un nouveau.

### 40. Moteur de mot d'activation vocal
* **Activation mains libres :** exécute une commande vocale lorsque votre parole transcrite commence par un mot d'activation (`aegis`, `computer`, `ordinateur` ou `computadora`).

---

## 🛠️ Installer le client

Configuration requise : Windows 10 ou 11 (x64). Le [Guide du client](../doc/client_guide.md#-installing-the-client) détaille les étapes, y compris le déblocage des fichiers non signés.

* **winget (versions finales uniquement) :** `winget install XuruDragon.XuruVOIPClient`
* **Installeur MSI :** `XuruVoipClient-win-x64.msi` depuis la [page des versions][releases].
* **ZIP portable :** `XuruVoipClient-win-x64.zip` depuis la [page des versions][releases].
* **Depuis les sources :** installez le SDK .NET 9, puis exécutez `dotnet run` dans le dossier `client`.

Les préversions (par exemple 1.0.0-RC2) ne sont disponibles qu'en MSI et en ZIP. Chaque version est livrée avec un fichier `SHA256SUMS` et une attestation de provenance de build.

Après l'installation, ouvrez **Paramètres** : la [vue d'ensemble de la fenêtre des paramètres](../doc/client_guide.md#️-settings-window-overview) présente les dix onglets, et la section [Suivi de position](../doc/client_guide.md#-position-tracking-star-citizen-410) explique la configuration OCR requise sur Star Citizen 4.10.

---

## 🖥️ Serveur XuruVoip (Go)

Le serveur coordonne les positions des joueurs, les authentifie et achemine les paquets audio selon la distance, les shards, les zones et les canaux radio.

### Fonctionnalités clés

* **Contrôle de la proximité côté serveur :** ne relaie l'audio de proximité qu'aux joueurs à portée (50 m, ou 10 m en mode Chuchotement) sur le même shard et dans la même zone ou le même référentiel planète/système.
* **Configuration spatiale :** `XURUVOIP_SPATIAL_AUDIO` détermine si les positions des interlocuteurs ou seulement les distances sont envoyées aux clients.
* **Routage radio multicanal :** les joueurs écoutent plusieurs canaux radio tout en émettant sur leur canal actif.
* **Système de profils audio :** attribue des profils audio aux joueurs.
* **Persistance SQLite :** conserve les comptes, les canaux, les profils et les bannissements entre les redémarrages.
* **Sécurité anti-contournement :** bannissements par nom d'utilisateur, par IP et par empreinte matérielle (HWID/MachineGuid).
* **Portail web d'administration :** portail HTTPS avec tableau de bord en direct, journaux, gestion des canaux et des profils, bannissements, carte radar 2D et enregistrements AAR.
* **Rotation des journaux au démarrage :** renomme `xuruvoip.log` en `xuruvoip.YYYY-MM-DD.log` au démarrage lorsqu'il contient des entrées d'un jour précédent, en conservant les 5 fichiers les plus récents.

### Démarrage rapide

1. Téléchargez `xuruvoip-server-windows-x64.exe` ou `xuruvoip-server-linux-x64` depuis la [page des versions][releases] (vérifiez-le avec `SHA256SUMS`).
2. Lancez-le une première fois : il crée le fichier de paramètres `.env`, la base de données et un certificat TLS auto-signé, puis affiche le compte administrateur principal et l'empreinte du certificat.
3. Ouvrez les ports : TCP `8888` (positions et portail d'administration), UDP `8888` (diagnostic réseau) et UDP `8889` (audio).
4. Communiquez aux joueurs votre adresse, le port et le mot de passe du serveur (`XURUVOIP_SERVER_PASSWORD` dans `.env`, sauf si le serveur est public).
5. Ouvrez le portail d'administration à l'adresse `https://<server>:8888/admin`.

Le [Guide de configuration du serveur](../doc/server_guide.md) couvre :
* [L'exécution en tant que service Linux (systemd)](../doc/server_guide.md#running-as-a-linux-service-systemd) avec l'unité durcie `server/xuruvoip.service` (utilisateur dédié `xuruvoip`, données dans `/var/lib/xuruvoip`), et [en tant que service Windows (NSSM)](../doc/server_guide.md#running-as-a-windows-service-nssm).
* [Le fichier de paramètres `.env`](../doc/server_guide.md#️-step-2-customizing-settings-the-env-file) avec chaque clé et sa valeur par défaut.
* [La configuration du pont vocal Discord](../doc/server_guide.md#️-step-3-setting-up-the-discord-voice-bridge).
* [La compilation depuis les sources](../doc/server_guide.md#building-from-source) (Go 1.26).

Les numéros de version suivent le tag Git (`vX.Y.Z` ou `vX.Y.Z-PRE`, [gestion sémantique de version][semver]).

---

## 📱 Intégration de l'application Companion et du Stream Deck

XuruVOIP inclut un service web Companion intégré et un plugin Stream Deck officiel pour surveiller et déclencher des actions vocales depuis des appareils secondaires ou des touches physiques.

### 1. Application Companion
1. Dans le client, ouvrez **Paramètres** > **Intégrations** et cochez **Activer le serveur HTTP Compagnon** (port `8891` par défaut). Cochez éventuellement **Activer la carte tactique du copilote (MFD)** pour l'onglet de carte.
2. Sur le même PC, ouvrez `http://localhost:8891`.
3. Pour un téléphone ou une tablette, cochez **Autoriser l'accès depuis le réseau local (téléphone)**, cliquez sur **Afficher QR** et scannez le QR code. Il contient le jeton d'accès que les appareils du réseau doivent présenter.

Consultez [Utiliser l'application Companion](../doc/client_guide.md#-using-the-companion-app) pour les onglets du tableau de bord.

### 2. Plugin Stream Deck
1. Téléchargez `com.xurudragon.xuruvoip.streamDeckPlugin` depuis la [page des versions][releases] et double-cliquez dessus (logiciel Stream Deck 7.4 ou ultérieur).
2. Activez le serveur HTTP Companion dans le client (étape 1 ci-dessus). Le plugin s'exécute sur le même PC et n'a pas besoin de jeton.
3. Faites glisser les actions de la catégorie **XuruVOIP** sur vos touches, et renseignez le **Companion Port** dans le Property Inspector si vous l'avez modifié.

Des profils prêts à l'emploi pour les Mini, Classic, XL, + et + XL sont publiés sous la forme `XuruVOIP_<device>_<layout>.streamDeckProfile`. Le [Guide du plugin Stream Deck](../doc/streamdeck_guide.md) liste les 32 actions et les dispositions des profils.

---

## 👥 Crédits

Développé par **[@XuruDragon](https://github.com/XuruDragon)**.

[^ocr]: Reconnaissance optique de caractères : lecture du texte contenu dans une image, ici une capture de l'écran du jeu.
[^dpapi]: Data Protection API : un service Windows qui chiffre les données avec une clé liée au compte utilisateur Windows.
[^tofu]: Confiance à la première utilisation (Trust On First Use) : le premier certificat vu pour un serveur est considéré comme fiable et épinglé ; tout changement ultérieur est traité comme une interception possible.

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
[semver]: https://semver.org/
