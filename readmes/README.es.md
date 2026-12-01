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
  <b>Traducciones:</b><br/>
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

XuruVoip es una **suite de comunicación de voz 3D (VoIP)** segura y espacializada, diseñada específicamente para **Star Citizen**. Se compone de un servidor en Go y un cliente para Windows (WPF) con una Companion App integrada (interfaz web local), además de un plugin para Elgato Stream Deck.

### 🎯 Objetivo del proyecto
El objetivo de XuruVoip es ofrecer a los eventos de Star Citizen, a las organizaciones de rol y a los escuadrones tácticos un **nivel inédito de inmersión sonora y de comodidad operativa**. El cliente lee su posición en el overlay de depuración del juego en pantalla (OCR[^ocr]) y confirma su sesión, su casco y los eventos cuánticos a partir de `Game.log`. A continuación, XuruVoip sitúa las voces de los jugadores en el espacio 3D, simula atmósferas planetarias y el vacío, y enruta automáticamente las comunicaciones de nave y tácticas.

---

### 🗺️ Índice de navegación

| Sección | Descripción |
| :--- | :--- |
| [📖 Guía detallada de funciones](../doc/functionnalities.md) | Explicación técnica y de uso de las 40 funciones implementadas. |
| [📖 Guías de usuario no técnicas](#-guías-de-usuario-no-técnicas) | Guías paso a paso para el cliente, el servidor y el Stream Deck, y la referencia del protocolo. |
| [🔄 Compatibilidad y actualización](#-compatibilidad-y-actualización-desde-100-rc1) | Qué cambia al actualizar desde 1.0.0-RC1. |
| [📸 Capturas de pantalla e interfaz](#-capturas-de-pantalla-e-interfaz) | Pantallas del cliente, portal de administración y ajustes. |
| [🗂️ Estructura del proyecto](#️-estructura-del-proyecto) | Organización del repositorio y detalle de las carpetas. |
| [⚙️ Arquitectura del sistema](#️-arquitectura-del-sistema) | Cómo se comunican el cliente, el servidor y los dispositivos externos. |
| [💡 Resumen de las funciones principales](#-resumen-de-las-funciones-principales) | Resumen de las 40 funciones espaciales, de radio y de integración. |
| [🛠️ Instalación del cliente](#️-instalación-del-cliente) | Instalación con winget, MSI y ZIP portable. |
| [🖥️ Servidor XuruVoip (Go)](#️-servidor-xuruvoip-go) | Inicio rápido del servidor, puertos y enlaces a la guía de alojamiento. |
| [📱 Companion App y Stream Deck](#-companion-app-e-integración-con-stream-deck) | Panel para el teléfono y plugin de Stream Deck. |

---

## 📖 Guías de usuario no técnicas

Si no tiene formación en informática, estas guías lo explican todo paso a paso:

* 📖 **[Guía detallada de funciones](../doc/functionnalities.md)**: cómo funciona cada función, cómo usarla y para qué sirve.
* 🎮 **[Guía de usuario del cliente](../doc/client_guide.md)**: instalación del cliente, seguimiento de la posición en Star Citizen 4.10, dispositivos de audio, push-to-talk, pestañas de ajustes, Companion App y resolución de problemas.
* 🖥️ **[Guía de configuración del servidor](../doc/server_guide.md)**: alojar un servidor, puertos del cortafuegos, servicios Linux y Windows, el archivo de ajustes `.env`, el puente de voz de Discord y el portal de administración.
* 🎛️ **[Guía del plugin de Stream Deck](../doc/streamdeck_guide.md)**: instalación del plugin, las 32 acciones y los perfiles listos para usar.
* 🔌 **[Protocolo de red](../doc/protocol.md)**: formato de intercambio entre cliente y servidor (WebSocket de posición, paquetes de audio UDP, negociación de versión, confianza en el certificado) y la API Companion local.

---

## 🔄 Compatibilidad y actualización desde 1.0.0-RC1

La versión 1.0.0-RC2 y posteriores usan el **protocolo de red v2**, que no es compatible con 1.0.0-RC1:

* **Actualice a la vez el servidor, todos los clientes y el plugin de Stream Deck.** Un servidor rechaza a los clientes con otra versión de protocolo (`unsupported_version`) y un cliente indica `server_outdated` cuando el servidor es más antiguo. Los clientes recientes rechazan el plugin de Stream Deck de RC1.
* **Las versiones preliminares no están en winget.** Instale 1.0.0-RC2 y las demás versiones preliminares desde la [página de versiones][releases] (MSI o ZIP).
* **Los ajustes del cliente se migran automáticamente:** las contraseñas y el token de Companion se cifran con Windows DPAPI[^dpapi], la fuente de posición pasa una sola vez a OCR (Star Citizen 4.10 ya no escribe las coordenadas en `Game.log`) y los teléfonos deben volver a activar el acceso desde la red local y escanear el nuevo código QR.
* **Los datos del servidor se conservan** (`.env`, base de datos, certificado, grabaciones). El servicio Linux se ejecuta ahora con un usuario dedicado y sus datos en `/var/lib/xuruvoip`, y el audio usa UDP `8889` (TCP `8889` ya no se utiliza).
* **Los nombres de jugador** deben tener entre 3 y 32 caracteres: letras, cifras, `_` y `-`.

Detalles: [Guía del cliente](../doc/client_guide.md#-compatibility-and-upgrading-from-100-rc1), [Guía del servidor](../doc/server_guide.md#-compatibility-and-upgrading-from-100-rc1), [Guía de Stream Deck](../doc/streamdeck_guide.md#-compatibility-and-upgrading-from-100-rc1).

---

## 📸 Capturas de pantalla e interfaz

Las capturas del cliente se tomaron con una versión anterior: la ventana de ajustes actual tiene diez pestañas (consulte la [Guía del cliente](../doc/client_guide.md#️-settings-window-overview)) y usa por defecto la fuente de posición OCR.

<details>
<summary>📸 Haga clic para ver las capturas de pantalla</summary>

### 1. Ventana principal del cliente
![Ventana principal del cliente](../screenshots/main.png)

### 2. Pestaña de ajustes de audio (control del audio espacial 3D)
![Pestaña de ajustes de audio](../screenshots/audio.png)

### 3. Pestaña de ajustes generales (idioma y selección de Game.log)
![Pestaña de ajustes generales](../screenshots/general.png)

### 4. Pestaña de ajustes de conexión
![Pestaña de ajustes de conexión](../screenshots/connection.png)

### 5. Pestaña de ajustes de teclas rápidas
![Pestaña de ajustes de teclas rápidas](../screenshots/hotkeys.png)

### 6. Pestaña de ajustes del overlay (HUD Vulkan y DirectX)
![Pestaña de ajustes del overlay](../screenshots/overlay.png)

### 7. Pestaña de ajustes OCR (fuente de posición; se muestra con el lector de Game.log, que solo funciona hasta Star Citizen 4.9)
![Pestaña de ajustes OCR](../screenshots/ocr.png)

### 8. Página de inicio de sesión del portal web de administración
![Página de inicio de sesión del portal web de administración](../screenshots/admin_login.png)

### 9. Panel del portal web de administración
![Panel del portal web de administración](../screenshots/admin_dashboard.png)

### 10. Jugadores del portal web de administración
![Jugadores del portal web de administración](../screenshots/admin_players_list.png)

### 11. Lista de administradores del portal web de administración
![Lista de administradores del portal web de administración](../screenshots/admin_admin_list.png)

### 12. Lista de bloqueos del portal web de administración
![Lista de bloqueos del portal web de administración](../screenshots/admin_ban_list.png)

</details>

---

## 🗂️ Estructura del proyecto

- **/server**: servidor en Go. `voip/core` (estado, regla de proximidad, configuración, seguridad), `voip/position` (WebSocket seguro para las posiciones), `voip/audio` (relé de audio UDP, puente de Discord, grabaciones), `voip/admin` (portal de administración; sus páginas en `voip/admin/web` se incrustan con `go:embed`). `xuruvoip.service` es la unidad systemd reforzada.
- **/client**: cliente WPF para Windows (.NET 9). `Composition/AppComposition.cs` es la raíz de composición que crea los servicios y los controladores; `Controllers/` contiene el seguimiento de la posición, las teclas rápidas, las llamadas (hails), la radio y el estado de los jugadores remotos; `Services/` contiene el audio, el OCR, la red, el servidor Companion y otros servicios; `Resources/Companion/dashboard.html` es el panel de Companion, incrustado en el ejecutable.
- **/streamdeck**: plugin de Stream Deck (TypeScript) y el generador de perfiles.
- **/doc**: guías de usuario y referencia del protocolo.

---

## ⚙️ Arquitectura del sistema

El cliente envía las posiciones por un WebSocket seguro y la voz por UDP. El plugin de Stream Deck y el panel del teléfono solo se comunican con el servidor HTTP local del cliente.

```mermaid
graph TB
    subgraph GAME ["Star Citizen (mismo PC)"]
        OVL["Overlay de depuración r_DisplayInfo"]
        LOG["Game.log"]
    end

    subgraph CLIENT ["Cliente WPF XuruVoip"]
        direction TB
        subgraph POS ["Seguimiento de la posición"]
            OCR["OCR Tesseract, varias pasadas"]
            GLC["Confirmación por Game.log: shard, salida del juego, casco, llegada cuántica"]
            QT["Detector de viaje cuántico"]
            PTC["Controlador de seguimiento de la posición"]
        end
        subgraph CAP ["Captura"]
            MIC["Micrófono"] --> VAD["PTT o VAD WebRTC con retención"]
            VAD --> FX["Puerta de ruido, modulador de voz, filtros de casco y de susurro"]
            FX --> ENC["Codificador Opus"]
        end
        subgraph PLAY ["Reproducción"]
            JB["Búfer de jitter y decodificador Opus"] --> DSP["Efectos de radio, oclusión, reverberación, megafonía e intercomunicador"]
            DSP --> SPA["Panorámica 3D o HRTF, atenuación por distancia"]
            SPA --> MIX["Mezclador y limitador"]
            MIX --> OUT["Dispositivo de salida"]
        end
        HUD["Overlay HUD: radar, subtítulos, voz a texto Whisper"]
        COMP["Servidor HTTP Companion, 127.0.0.1:8891"]
        TEL["Telemetría UDP, 127.0.0.1:8895"]
        WS["Cliente WebSocket de posición"]
        UDP["Cliente UDP de audio"]
    end

    subgraph SERVER ["Servidor Go XuruVoip"]
        HUB["Hub de posiciones: autenticación, regla de proximidad, llamadas, intercomunicadores"]
        AUD["Relé de audio UDP"]
        DB["Base de datos SQLite"]
        ADM["Portal web de administración /admin"]
        DBR["Puente de voz de Discord"]
    end

    OVL -->|captura de pantalla| OCR
    LOG -->|lectura del log| GLC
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
    DISC["Canal de voz de Discord"] <--> DBR
    SD["Plugin de Stream Deck"] -->|"Consulta HTTP cada segundo"| COMP
    PHONE["Navegador del teléfono"] -->|"HTTP con token de acceso, opcional"| COMP
    BROWSER["Navegador del administrador"] -->|"HTTPS, TCP 8888"| ADM
    TEL --> SIM["Hardware de cabina (sim-pit)"]
```

* **Fuente de posición:** el OCR del overlay `r_DisplayInfo` es la única fuente de posición en Star Citizen 4.10. `Game.log` confirma la sesión (shard, salida del mundo del juego) y aporta los eventos de casco y de llegada cuántica; el lector de posición de Game.log solo funciona hasta Star Citizen 4.9.
* **Regla de proximidad:** el servidor compara a los jugadores del mismo shard, en la misma zona o en el mismo marco de planeta/sistema ([referencia del protocolo](../doc/protocol.md#proximity-rule)). El radar, el mapa de Companion y los destinos de llamada usan la misma regla.
* **Funcionamiento interno del cliente:** `AppComposition` crea cada servicio y controlador mediante inyección por constructor; el view model principal conserva el estado de la interfaz y delega en los controladores.

---

## 💡 Resumen de las funciones principales

La [Guía detallada de funciones](../doc/functionnalities.md) describe cada función; la [Guía del cliente](../doc/client_guide.md) explica dónde activarla.

### 1. Audio espacial 3D en tiempo real
* **Panorámica estéreo dinámica:** proyecta las coordenadas del interlocutor remoto sobre los vectores de dirección Adelante y Derecha del oyente para calcular la panorámica izquierda/derecha con una fórmula de potencia constante.
* **Resolución de la ambigüedad delante-detrás:** atenúa el volumen un 25 % si el interlocutor está detrás del oyente.
* **Atenuación por distancia:** las voces de proximidad se desvanecen linealmente con la distancia (hasta cero a 50 metros, o 10 metros en modo susurro).
* **Jerarquía de zonas y shards:** los jugadores en zonas vecinas del mismo planeta o sistema se comparan en ese marco común; los jugadores en shards distintos del servidor de juego nunca están en proximidad.

### 2. Acústica según la ubicación y oclusión en naves y búnkeres
* **Oclusión por cubiertas y paredes:** si los jugadores están en cubiertas distintas (p. ej. Carrack, Hercules) o en salas distintas (p. ej. búnkeres), se aplican un filtro paso bajo (frecuencias de corte de 300 Hz a 900 Hz) y una atenuación del volumen.
* **Reverberación ambiental:** usa palabras clave del nombre de la zona para aplicar ajustes de reverberación en **cuevas**, **búnkeres** y **hangares**.

### 3. Simulación atmosférica del casco y EVA
* **Silencio en EVA:** el servidor deja de retransmitir la voz de proximidad de los jugadores cuya zona se detecta como espacio abierto, lo que obliga a usar los canales de radio.
* **Respirador del visor:** simula la presión del aire con el visor bajado: se añaden al micrófono un sonido de respiración de baja frecuencia y un zumbido de ventilador del traje de doble frecuencia (50 Hz + 100 Hz).
* **Sincronización automática del visor:** lee las líneas de casco de `Game.log` (que Star Citizen 4.10 sigue escribiendo) para detectar cuándo se equipa o se quita un casco. Un botón **Detectar** en la pestaña de ajustes **General** encuentra su `Game.log` de Star Citizen (LIVE, luego PTU y EPTU).

### 4. Modulador de voz de ciencia ficción y moduladores de traje
* **Filtros DSP en tiempo real:** desplazamiento de tono en el dominio temporal, flanger, modulación en anillo, saturación soft-tanh y bitcrushing.
* **Preajustes atmosféricos:** perfiles de voz predefinidos **Alien**, **Cyborg**, **Robotic** o **Pitch Shift** (de 0.5x a 2.0x).
* **Controles deslizantes del modulador:** ajuste fino del tono, de la frecuencia/mezcla de la modulación en anillo, de la profundidad/velocidad/realimentación del flanger y del bitcrush.

### 5. Degradación inmersiva de la radio y tonos
* **Filtro paso banda:** modela los filtros de radio con cortes graves/agudos en los canales de radio o con el visor del traje bajado.
* **Degradación de la señal de radio:** estrecha la banda y mezcla ruido estático a medida que la distancia se acerca al límite de alcance de la radio.
* **Tonos acústicos de radio:** reproduce tonos de inicio y fin de transmisión en los canales de radio, con cuatro perfiles (Military, Industrial, Alien, Vintage) y un diseñador personalizado.
* **Retardo de radio según la distancia planetaria:** simula el retardo de propagación de la señal ($\approx 3.3\text{ ms}$ por kilómetro, hasta 3000 ms).
* **Tonos PTT personalizados:** usa sus propios archivos WAV/MP3 (`radio_key_down` y `radio_key_up`) de la carpeta `Resources/`.

### 6. Sistema automático de intercomunicador de nave
* **Canales de intercomunicador del vehículo:** al subir a un vehículo, los jugadores se suscriben automáticamente a un canal de radio dinámico `Intercom_<ContainerID>`.
* **Prioridad del piloto (ducking):** cuando un jugador en la cabina o en el asiento del conductor transmite por el intercomunicador, el resto del audio de proximidad se atenúa un 85 %.
* **Degradación dinámica del intercomunicador:** los canales de intercomunicador se degradan según el estado del vehículo (desactivado por defecto, cada subefecto se puede activar por separado):
  * **Impactos en el escudo:** ráfagas de estática y chasquidos (2,5 segundos).
  * **Energía crítica:** zumbido de baja tensión, distorsión por recorte suave y tono más grave.
  * **Viaje cuántico:** barrido de flanger/phaser con filtro en peine y pitido de alta frecuencia.
  * *Star Citizen 4.10: el viaje cuántico empieza cuando la velocidad OCR en el marco del planeta o del sistema estelar supera 5000 km/s en dos capturas consecutivas, y termina con la línea `Quantum Drive Arrived` de Game.log (alternativas: velocidad de nuevo por debajo de 1000 km/s, tiempo límite de 10 minutos, salida del mundo del juego). Los patrones de registro de impactos en el escudo y de energía crítica no están verificados en Star Citizen 4.10.*
* **Plazo de limpieza:** el servidor elimina un canal de intercomunicador 5 minutos después de que el último jugador abandone la nave.

### 7. Overlay HUD compatible con Vulkan y radar táctico 2D
* **Overlay Win32 transparente a los clics:** un overlay HUD sin bordes que muestra las conexiones VoIP, los canales y quién habla (Star Citizen en modo ventana sin bordes).
* **Personalizador interactivo del HUD:** tema (Aegis, Anvil, Drake, RSI, Origin), posición y componentes visibles (minirradar, lista de interlocutores, cabecera de conexión) desde los ajustes o la Companion App.
* **Indicador de estado del intercomunicador:** muestra `⚡ INTERCOM: STATIC BURST`, `⚡ INTERCOM: POWER LOSS` o `⚡ INTERCOM: QUANTUM WAVE` mientras un efecto de intercomunicador está activo.
* **Minirradar táctico:** un radar alineado con el rumbo que muestra a los jugadores que puede oír en proximidad, con anillos pulsantes alrededor de quienes hablan.
* **Indicadores de elevación 3D:** muestra flechas de dirección vertical y diferencias de altura (p. ej. `Bob (▲ 12m)`) cuando la separación vertical es de 2 metros o más.
* **Subtítulos de voz a texto:** transcribe el audio entrante en subtítulos del HUD con un modelo Whisper sin conexión (`ggml-tiny.bin`).

### 8. Comandos de voz PTT manos libres
* **Pulsar para ordenar:** mantener pulsada la tecla de comando de voz suprime su voz saliente y graba el comando; al soltarla, se transcribe localmente con el modelo Whisper.
* **Comandos compatibles:** visor/casco, silencio del micrófono, selección del canal de radio, preajustes del modulador de voz, 34 controles de nave simulados, captura de pantalla y macros de voz. La lista completa está en la [referencia de comandos de voz](../doc/functionnalities.md#voice-commands-reference).
* **Reconocimiento de palabras clave multilingüe:** inglés, francés, alemán, español, portugués, japonés y chino.
* **Filtro por umbral de confianza:** un control deslizante descarta las coincidencias de baja confianza.
* *Desactivado por defecto; al activarlo se descarga el modelo Whisper sin conexión (unos 75 MB), cuyo tamaño y SHA-256 se comprueban antes de usarlo.*

### 9. Companion App y API REST
* **Servidor web HTTP local:** sirve el panel en un puerto configurable (por defecto `8891`, desactivado por defecto), solo en `127.0.0.1` salvo que se active el acceso desde la red local.
* **Acceso desde el teléfono:** opcional; los dispositivos de la red local deben presentar el token de acceso de la instalación, incluido en el código QR que muestra el cliente.
* **Panel:** pestañas Controles, HUD, Mapa y Red, para activar o desactivar silencios, canales, casco, modulador de voz y más desde un teléfono o una segunda pantalla.
* **API REST:** `GET /api/status` y `POST /api/action`, con la cabecera `X-XuruVoip-Client` en cada petición ([API Companion](../doc/protocol.md#4-companion-api-local-http)).

### 10. Plugin de Stream Deck
* **Paquete de acciones de Stream Deck:** 32 acciones (28 teclas y 4 diales de Stream Deck +) para silenciar el micrófono y el audio, el casco, los canales de radio, la megafonía, las llamadas, los interruptores y la telemetría.
* **Iconos de tecla dinámicos:** el plugin consulta cada segundo la API HTTP Companion local del cliente y actualiza el estado de las teclas; se ejecuta en el mismo PC y no necesita token de acceso.
* **Título de frecuencia en directo:** muestra en la tecla el nombre del canal de radio activo.

### 11. Puente de voz de Discord
* **Relé de audio bidireccional:** retransmite las comunicaciones entre un canal de radio del servidor y un canal de voz de Discord.
* **Correspondencia de apodos:** muestra en el juego a los interlocutores de Discord con su apodo del servidor de Discord.
* **Seguimiento dinámico de frecuencia:** puede seguir el canal activo de un líder configurado o de los jugadores con el perfil Command/Leader.

### 12. Seguridad, rotación de registros y radar Canvas de administración
* **Refuerzo del servidor:** límites de frecuencia, bloqueo tras intentos fallidos de inicio de sesión, límite de jugadores, colas de escritura por conexión, recuperación ante fallos, validación de entradas y sesiones de administración que caducan a las 2 horas y se revocan cuando se elimina un administrador o cambia su contraseña.
* **Conexiones de confianza:** TLS con fijación del certificado en el primer uso[^tofu] en el cliente, y negociación de versión antes de la autenticación.
* **Rotación diaria de registros:** archivado de registros al iniciar que conserva solo los 5 registros más recientes.
* **Panel de administración:** panel web de administración en tiempo real con un mapa de radar 2D interactivo (zoom, desplazamiento, rastros de jugadores).

### 13. Distorsión de la voz por fuerza G y esfuerzo físico
* **No disponible desde Star Citizen 4.10:** `Game.log` ya no contiene valores de fuerza G ni de resistencia, por lo que la opción aparece desactivada en el cliente. El efecto se conserva y sigue respondiendo a los valores manuales de la Companion App y del dial de Stream Deck.
* **Trémolo y desplazamiento de tono:** con fuerzas G altas, el audio saliente se modula con un trémolo (4-10 Hz, hasta un 40 % de profundidad) y se hace más grave (de 1.0 a 0.85).
* **Respiración agitada:** superpone un ruido de jadeo/respiración que sigue el nivel de esfuerzo.

### 14. Relé de radio táctico y balizas repetidoras multisalto
* **Enrutamiento de la señal multisalto:** los jugadores pueden activar el "Modo baliza" para actuar como repetidor de radio. Si dos jugadores están fuera del alcance de radio directo (más de 1500 m), el cliente receptor ejecuta el algoritmo de camino más corto de Dijkstra sobre los repetidores activos.
* **Degradación según el peor salto:** una transmisión enrutada (hasta 8000 m) se degrada según su peor salto en lugar de la distancia en línea recta.
* **Estado dinámico:** el estado de los repetidores se sincroniza a través del WebSocket de posición del servidor.

### 15. Sistema de megafonía (PA) de nave
* **Difusión de audio en toda la nave:** difunde anuncios de voz a todos los tripulantes del mismo vehículo (`ContainerID`) y del mismo shard.
* **DSP de megafonía y tono de klaxon:** las transmisiones de megafonía ignoran los silencios locales de proximidad y de radio, se reproducen centradas, empiezan con un tono de ciencia ficción y usan un filtro de megáfono con reverberación de nave.

### 16. Telemetría para hardware externo (sincronización UDP de sim-pit)
* **Sincronización UDP en tiempo real:** si está activada, el cliente envía cada 100 ms sus estados de VoIP y de casco en JSON a `127.0.0.1:8895` (puerto configurable).
* **Contenido de la telemetría:** incluye los estados de transmisión (`IsTransmittingProximity`, `IsTransmittingRadio`), los estados de recepción (`IsReceivingProximity`, `IsReceivingRadio`), el estado del visor (`HelmetVisorDown`), el canal activo y la zona actual.
* **Preparado para integración de hardware:** para LED Arduino, indicadores de cabina y otro hardware personalizado.

### 17. Simulación de la densidad de la atmósfera planetaria
* **Escala del alcance:** los alcances de proximidad se ajustan a la densidad de la atmósfera planetaria (p. ej. atenuación 3.5x más rápida en Cellin, 0.75x más lenta en Crusader), según el nombre de la zona.
* **Amortiguación en gas tenue:** al aire libre en lunas de atmósfera tenue, las voces se amortiguan con un filtro paso bajo (p. ej. 800 Hz en Cellin).
* **Excepción en interiores presurizados:** no se aplica dentro de cabinas de naves, instalaciones y estaciones. Desactivado por defecto.

### 18. Grabadora de voz post-operación y portal AAR
* **Contenedor Ogg/Opus sin sobrecoste:** guarda los paquetes Opus directamente en archivos `.ogg` reproducibles en el navegador, sin transcodificación en el servidor.
* **Grabación dirigida por el administrador:** solo graba los destinos de proximidad, canal de radio o perfil activados desde el portal de administración (requiere `XURUVOIP_ENABLE_AAR_RECORDING=1`).
* **Línea de tiempo de actividad en Canvas:** muestra los periodos de transmisión en una línea de tiempo; los administradores pueden reproducir o eliminar los clips.

### 19. Sistema de llamadas (hailing) de nave a nave
* **Llamadas privadas:** llamadas privadas directas entre jugadores a menos de 5000 m (mismo shard, misma zona o mismo marco de planeta/sistema).
* **Transmisión manos libres durante la llamada:** la voz se envía automáticamente durante las llamadas, sin push-to-talk.
* **Tonos de marcación:** tono de marcar, llamada, conexión y desconexión sintetizados.

### 20. Subtítulos con traducción en tiempo real en el HUD del visor
* **Traductor de frases dinámico:** traduce frases militares/de vuelo habituales de las voces entrantes entre 7 idiomas.
* **Prefijo en los subtítulos del HUD:** muestra el texto traducido en el HUD con el prefijo `[FROM -> TO]`.
* **Carga de Whisper bajo demanda:** descarga el modelo Whisper en segundo plano si hace falta.

### 21. Audio espacial binaural HRTF
* **Simulación física del oído:** simula la sombra acústica de la cabeza con ITD (diferencia de tiempo interaural) y atenuación paso bajo ILD (diferencia de nivel interaural).
* **Compatibilidad estéreo:** indicaciones de audio 3D con auriculares estéreo estándar.

### 22. Espectrograma 3D en el HUD del visor
* **Overlay de telemetría FFT:** calcula en tiempo real FFT de 64 puntos sobre las voces entrantes.
* **Visualización dinámica en el HUD:** muestra 8 bandas espectrales junto a los interlocutores activos en el HUD.

### 23. Controles de nave por voz
* **Traducción de voz a tecla:** compara los comandos de voz (p. ej. "open doors") con diccionarios en 7 idiomas.
* **Pulsaciones de teclas directas:** simula pulsaciones con la API Win32 `keybd_event` (mantenidas 50 ms, con modificadores), usando las teclas configuradas en la pestaña **Teclas rápidas**.

### 24. Reproducción 3D AAR en el servidor
* **Registro de coordenadas:** durante la grabación, el servidor registra cada 500 ms las coordenadas y zonas de los jugadores en un archivo `<session_id>_positions.jsonl`.
* **Reproducción 3D WebGL sincronizada:** muestra la trayectoria 3D y los pulsos de habla en una vista interactiva Three.js, sincronizada con el audio grabado.

### 25. Visor del historial de subtítulos de voz en la aplicación
* **Pestaña de subtítulos:** la consola de la ventana principal tiene una pestaña **SUBTÍTULOS DE VOZ** junto a la consola del sistema.
* **Historial de subtítulos:** muestra hasta 30 subtítulos y comandos de voz anteriores con su hora y su emisor.

### 26. Asistente de calibración de comandos de voz Whisper
* **Simulación suspendida:** durante la calibración se bloquean las pulsaciones simuladas y las acciones del cliente, de modo que los comandos se pueden probar sin riesgo.
* **Coincidencias en tiempo real:** muestra en la ventana de ajustes el texto transcrito, la puntuación de confianza y el comando reconocido.

### 27. Modo susurro (comunicaciones sigilosas) con límite de proximidad de 10 m
* **Alcance de proximidad de 10 m:** limita el alcance de proximidad a **10.0 m** tanto en el cliente como en el servidor.
* **DSP optimizado para susurro:** pasa el VAD a su modo de alta calidad, aumenta la ganancia de captura en **+6 dB (2.0x)** y aplica un **filtro paso alto de 400 Hz**.
* **Activación:** tecla rápida global **Alt + W** (configurable), los ajustes, la Companion App o el Stream Deck; el registro de eventos confirma el cambio.

### 28. Captura de pantalla del juego por comando de voz
* **Comando de captura manos libres:** reconoce comandos de captura localizados (p. ej. en inglés `"take screenshot"`, en francés `"capturer ecran"`).
* **Captura del cliente activo:** captura la ventana de Star Citizen con GDI+ `CopyFromScreen`.
* **Guardado y destello en el HUD:** guarda archivos PNG (`sc_screenshot_*.png`) en `Imágenes\XuruVOIP` (carpeta alternativa `%LOCALAPPDATA%\XuruVoip\Screenshots`) y hace destellar un borde verde en el overlay HUD.

### 29. Indicador de saturación del micrófono en el HUD del visor
* **Detección de exceso de ganancia en tiempo real:** examina las muestras capturadas antes del recorte.
* **Retención de 800 ms:** permanece activo 800 ms después de que una muestra alcance los límites de 16 bits.
* **Alerta en el overlay HUD:** muestra un borde rojo alrededor del overlay HUD mientras está activo (y `CLIP!` en la tecla de comando de voz del Stream Deck).

### 30. Squelch de radio y generador de tonos personalizado
* **Perfiles de tono:** perfiles de tono de radio Military, Industrial, Alien, Vintage y Custom.
* **Parámetros sintetizados:** controles deslizantes para la frecuencia del tono, la duración del tono y la duración del squelch, además de un diseñador de tonos personalizado (forma de onda, barrido de frecuencia, ataque/caída).

### 31. Modo de diagnóstico de bucle de voz local
* **Modo de prueba de latencia:** devuelve el audio procesado de su micrófono a sus auriculares.
* **Retardo de 200 ms:** lo reproduce con un retardo de 200 ms para simular la latencia de red y evitar la realimentación.

### 32. Tema OLED de alto contraste de la Companion App
* **Modo negro absoluto:** cambia el panel de Companion a un tema negro plano (`#000000`).
* **Memoria del tema:** guarda la elección en el `localStorage` del navegador.

### 33. DSP de puerta de ruido
* **Puerta por umbral RMS:** silencia las tramas de audio capturadas por debajo de un umbral configurable (por defecto -45 dB) antes de la transmisión.

### 34. Modo enclavado de push-to-talk (PTT)
* **Transmisión de voz alterna:** una pulsación de la tecla PTT abre la transmisión hasta que se vuelve a pulsar la misma tecla.

### 35. Relé de accesibilidad de texto a voz (TTS)
* **Sintetizador de voz local:** lee en voz alta, localmente, los subtítulos y los avisos de llamada con la síntesis de voz de Windows.
* **Chat del juego:** ya no disponible desde Star Citizen 4.10 (los mensajes de chat no se escriben en Game.log).

### 36. Ejecutor de secuencias de macros de voz
* **Editor visual de macros:** una pestaña de ajustes para crear macros, grabar teclas simuladas, reordenar los pasos y definir sus retardos. Dos macros incluidas: "prepare for landing" y "prepare for combat".

### 37. Perfiles de tono de llamada por fabricante
* **Ambientes sonoros corporativos:** tonos de llamada sintetizados al estilo de Aegis, Anvil, Drake, Origin y RSI.

### 38. Asistente interactivo de calibración de audio
* **Prueba de micrófono de 5 segundos:** en **Dispositivos y Niveles**, **Probar micrófono (5 s)** graba su micrófono (con ganancia y puerta de ruido aplicadas, sin transmitir nada) y lo reproduce localmente con su modulador de voz, como proximidad, radio o megafonía. Requiere conexión al servidor.

### 39. Gráfico de red de la Companion App
* **Diagnóstico de red:** representa la latencia, el jitter, la pérdida de paquetes y una intensidad de señal estimada del último diagnóstico, con un botón para iniciar uno nuevo.

### 40. Motor de palabra de activación por voz
* **Activación manos libres:** ejecuta un comando de voz cuando su habla transcrita empieza por una palabra de activación (`aegis`, `computer`, `ordinateur` o `computadora`).

---

## 🛠️ Instalación del cliente

Requisitos: Windows 10 u 11 (x64). La [Guía del cliente](../doc/client_guide.md#-installing-the-client) detalla los pasos, incluido cómo desbloquear los archivos sin firmar.

* **winget (solo versiones finales):** `winget install XuruDragon.XuruVOIPClient`
* **Instalador MSI:** `XuruVoipClient-win-x64.msi` desde la [página de versiones][releases].
* **ZIP portable:** `XuruVoipClient-win-x64.zip` desde la [página de versiones][releases].
* **Desde el código fuente:** instale el SDK de .NET 9 y ejecute `dotnet run` en la carpeta `client`.

Las versiones preliminares (por ejemplo 1.0.0-RC2) solo están disponibles en MSI y ZIP. Cada versión incluye un archivo `SHA256SUMS` y una atestación de procedencia de la compilación.

Tras la instalación, abra **Ajustes**: la [vista general de la ventana de ajustes](../doc/client_guide.md#️-settings-window-overview) enumera las diez pestañas y [Seguimiento de la posición](../doc/client_guide.md#-position-tracking-star-citizen-410) explica la configuración OCR necesaria en Star Citizen 4.10.

---

## 🖥️ Servidor XuruVoip (Go)

El servidor coordina las posiciones de los jugadores, los autentica y enruta los paquetes de audio según la distancia, los shards, las zonas y los canales de radio.

### Funciones clave

* **Control de proximidad en el servidor:** retransmite el audio de proximidad solo a los jugadores dentro del alcance (50 m, o 10 m en modo susurro) en el mismo shard y en la misma zona o marco de planeta/sistema.
* **Configuración espacial:** `XURUVOIP_SPATIAL_AUDIO` decide si se envían a los clientes las posiciones de los interlocutores o solo las distancias.
* **Enrutamiento de radio multicanal:** los jugadores escuchan varios canales de radio mientras transmiten en su canal activo.
* **Sistema de perfiles de audio:** asigna perfiles de audio a los jugadores.
* **Persistencia SQLite:** conserva cuentas, canales, perfiles y bloqueos entre reinicios.
* **Seguridad contra elusión:** bloqueos por nombre de usuario, IP y huella de hardware (HWID/MachineGuid).
* **Portal web de administración:** portal HTTPS con panel en directo, registros, gestión de canales/perfiles, bloqueos, un mapa de radar 2D y las grabaciones AAR.
* **Rotación de registros al iniciar:** renombra `xuruvoip.log` a `xuruvoip.YYYY-MM-DD.log` al iniciar si contiene entradas de un día anterior, y conserva los 5 archivos más recientes.

### Inicio rápido

1. Descargue `xuruvoip-server-windows-x64.exe` o `xuruvoip-server-linux-x64` desde la [página de versiones][releases] (compruébelo con `SHA256SUMS`).
2. Ejecútelo una vez: crea el archivo de ajustes `.env`, la base de datos y un certificado TLS autofirmado, y muestra la cuenta de administrador principal y la huella del certificado.
3. Abra los puertos: TCP `8888` (posiciones y portal de administración), UDP `8888` (diagnóstico de red) y UDP `8889` (audio).
4. Comunique a los jugadores su dirección, el puerto y la contraseña del servidor (`XURUVOIP_SERVER_PASSWORD` en `.env`, salvo que el servidor sea público).
5. Abra el portal de administración en `https://<server>:8888/admin`.

La [Guía de configuración del servidor](../doc/server_guide.md) trata:
* [La ejecución como servicio Linux (systemd)](../doc/server_guide.md#running-as-a-linux-service-systemd) con la unidad reforzada `server/xuruvoip.service` (usuario dedicado `xuruvoip`, datos en `/var/lib/xuruvoip`), y [como servicio Windows (NSSM)](../doc/server_guide.md#running-as-a-windows-service-nssm).
* [El archivo de ajustes `.env`](../doc/server_guide.md#️-step-2-customizing-settings-the-env-file) con cada clave y su valor por defecto.
* La configuración del [puente de voz de Discord](../doc/server_guide.md#️-step-3-setting-up-the-discord-voice-bridge).
* [La compilación desde el código fuente](../doc/server_guide.md#building-from-source) (Go 1.26).

Las versiones siguen la etiqueta Git (`vX.Y.Z` o `vX.Y.Z-PRE`, [Versionado Semántico][semver]).

---

## 📱 Companion App e integración con Stream Deck

XuruVOIP incluye un servicio web Companion App integrado y un plugin oficial de Stream Deck para supervisar y activar acciones de voz desde dispositivos secundarios o teclas físicas.

### 1. Companion App
1. En el cliente, abra **Ajustes** > **Integraciones** y marque **Activar servidor HTTP Companion** (puerto por defecto `8891`). Si lo desea, marque **Activar mapa táctico del copiloto (MFD)** para la pestaña del mapa.
2. En el mismo PC, abra `http://localhost:8891`.
3. Para un teléfono o una tableta, marque **Permitir el acceso desde la red local (teléfono)**, haga clic en **Mostrar QR** y escanee el código QR. Contiene el token de acceso que deben presentar los dispositivos de la red.

Consulte [Uso de la Companion App](../doc/client_guide.md#-using-the-companion-app) para las pestañas del panel.

### 2. Plugin de Stream Deck
1. Descargue `com.xurudragon.xuruvoip.streamDeckPlugin` desde la [página de versiones][releases] y haga doble clic en él (software Stream Deck 7.4 o posterior).
2. Active el servidor HTTP Companion en el cliente (paso 1 anterior). El plugin se ejecuta en el mismo PC y no necesita token.
3. Arrastre acciones de la categoría **XuruVOIP** a sus teclas y, si lo ha cambiado, indique el **Companion Port** en el Property Inspector.

Los perfiles listos para usar para Mini, Classic, XL, + y + XL se publican como `XuruVOIP_<device>_<layout>.streamDeckProfile`. La [Guía del plugin de Stream Deck](../doc/streamdeck_guide.md) enumera las 32 acciones y la disposición de los perfiles.

---

## 👥 Créditos

Desarrollado por **[@XuruDragon](https://github.com/XuruDragon)**.

[^ocr]: Reconocimiento óptico de caracteres: lectura de texto a partir de una imagen, aquí una captura de la pantalla del juego.
[^dpapi]: Data Protection API: un servicio de Windows que cifra datos con una clave vinculada a la cuenta de usuario de Windows.
[^tofu]: Confianza en el primer uso (Trust on first use): el primer certificado visto para un servidor se considera de confianza y se fija; cualquier cambio posterior se trata como una posible interceptación.

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
[semver]: https://semver.org/
