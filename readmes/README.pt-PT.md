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
  <b>Traduções:</b><br/>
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

O XuruVoip é um **conjunto de comunicação de voz 3D (VoIP)** seguro e espacializado, concebido especificamente para **Star Citizen**. É composto por um servidor em Go e um cliente para Windows (WPF) com uma Companion App integrada (interface web local), além de um plugin para Elgato Stream Deck.

### 🎯 Objetivo do projeto
O objetivo do XuruVoip é proporcionar aos eventos de Star Citizen, às organizações de roleplay e aos esquadrões táticos um **nível inédito de imersão sonora e de comodidade operacional**. O cliente lê a sua posição no overlay de depuração do jogo no ecrã (OCR[^ocr]) e confirma a sua sessão, o seu capacete e os eventos quânticos a partir do `Game.log`. Em seguida, o XuruVoip posiciona as vozes dos jogadores no espaço 3D, simula atmosferas planetárias e o vácuo e encaminha automaticamente as comunicações de nave e táticas.

---

### 🗺️ Índice de navegação

| Secção | Descrição |
| :--- | :--- |
| [📖 Guia detalhado de funcionalidades](../doc/functionnalities.md) | Explicação técnica e de utilização das 40 funcionalidades implementadas. |
| [📖 Guias de utilizador não técnicos](#-guias-de-utilizador-não-técnicos) | Guias passo a passo para o cliente, o servidor e o Stream Deck, e a referência do protocolo. |
| [🔄 Compatibilidade e atualização](#-compatibilidade-e-atualização-a-partir-da-100-rc1) | O que muda ao atualizar a partir da 1.0.0-RC1. |
| [📸 Capturas de ecrã e interface](#-capturas-de-ecrã-e-interface) | Ecrãs do cliente, portal de administração e definições. |
| [🗂️ Estrutura do projeto](#️-estrutura-do-projeto) | Organização do repositório e detalhe das pastas. |
| [⚙️ Arquitetura do sistema](#️-arquitetura-do-sistema) | Como comunicam o cliente, o servidor e os dispositivos externos. |
| [💡 Visão geral das funcionalidades principais](#-visão-geral-das-funcionalidades-principais) | Resumo das 40 funcionalidades espaciais, de rádio e de integração. |
| [🛠️ Instalação do cliente](#️-instalação-do-cliente) | Instalação via winget, MSI e ZIP portátil. |
| [🖥️ Servidor XuruVoip (Go)](#️-servidor-xuruvoip-go) | Início rápido do servidor, portas e ligações para o guia de alojamento. |
| [📱 Companion App e Stream Deck](#-companion-app-e-integração-com-o-stream-deck) | Painel para o telemóvel e plugin do Stream Deck. |

---

## 📖 Guias de utilizador não técnicos

Se não tem formação em informática, estes guias explicam tudo passo a passo:

* 📖 **[Guia detalhado de funcionalidades](../doc/functionnalities.md)**: como funciona cada funcionalidade, como utilizá-la e para que serve.
* 🎮 **[Guia do utilizador do cliente](../doc/client_guide.md)**: instalação do cliente, seguimento da posição no Star Citizen 4.10, dispositivos de áudio, push-to-talk, separadores de definições, Companion App e resolução de problemas.
* 🖥️ **[Guia de configuração do servidor](../doc/server_guide.md)**: alojar um servidor, portas da firewall, serviços Linux e Windows, o ficheiro de definições `.env`, a ponte de voz do Discord e o portal de administração.
* 🎛️ **[Guia do plugin do Stream Deck](../doc/streamdeck_guide.md)**: instalação do plugin, as 32 ações e os perfis prontos a usar.
* 🔌 **[Protocolo de rede](../doc/protocol.md)**: formato de troca entre cliente e servidor (WebSocket de posição, pacotes de áudio UDP, negociação de versão, confiança no certificado) e a API Companion local.

---

## 🔄 Compatibilidade e atualização a partir da 1.0.0-RC1

A versão 1.0.0-RC2 e posteriores utilizam o **protocolo de rede v2**, que não é compatível com a 1.0.0-RC1:

* **Atualize em simultâneo o servidor, todos os clientes e o plugin do Stream Deck.** Um servidor rejeita clientes com outra versão de protocolo (`unsupported_version`) e um cliente indica `server_outdated` quando o servidor é mais antigo. Os clientes mais recentes recusam o plugin do Stream Deck da RC1.
* **As versões de pré-lançamento não estão no winget.** Instale a 1.0.0-RC2 e as restantes versões de pré-lançamento a partir da [página de versões][releases] (MSI ou ZIP).
* **As definições do cliente são migradas automaticamente:** as palavras-passe e o token do Companion são cifrados com o Windows DPAPI[^dpapi], a fonte de posição passa uma única vez para OCR (o Star Citizen 4.10 já não escreve as coordenadas no `Game.log`) e os telemóveis têm de voltar a ativar o acesso a partir da rede local e ler o novo código QR.
* **Os dados do servidor são mantidos** (`.env`, base de dados, certificado, gravações). O serviço Linux é agora executado com um utilizador dedicado e os seus dados ficam em `/var/lib/xuruvoip`, e o áudio utiliza UDP `8889` (o TCP `8889` deixou de ser utilizado).
* **Os nomes de jogador** devem ter entre 3 e 32 caracteres: letras, algarismos, `_` e `-`.

Detalhes: [Guia do cliente](../doc/client_guide.md#-compatibility-and-upgrading-from-100-rc1), [Guia do servidor](../doc/server_guide.md#-compatibility-and-upgrading-from-100-rc1), [Guia do Stream Deck](../doc/streamdeck_guide.md#-compatibility-and-upgrading-from-100-rc1).

---

## 📸 Capturas de ecrã e interface

As capturas do cliente foram feitas com uma versão anterior: a janela de definições atual tem dez separadores (consulte o [Guia do cliente](../doc/client_guide.md#️-settings-window-overview)) e utiliza por defeito a fonte de posição OCR.

<details>
<summary>📸 Clique para ver as capturas de ecrã</summary>

### 1. Janela principal do cliente
![Janela principal do cliente](../screenshots/main.png)

### 2. Separador de definições de áudio (controlo do áudio espacial 3D)
![Separador de definições de áudio](../screenshots/audio.png)

### 3. Separador de definições gerais (idioma e seleção do Game.log)
![Separador de definições gerais](../screenshots/general.png)

### 4. Separador de definições de ligação
![Separador de definições de ligação](../screenshots/connection.png)

### 5. Separador de definições de atalhos
![Separador de definições de atalhos](../screenshots/hotkeys.png)

### 6. Separador de definições do overlay (HUD Vulkan e DirectX)
![Separador de definições do overlay](../screenshots/overlay.png)

### 7. Separador de definições de OCR (fonte de posição; apresentado com o leitor do Game.log, que só funciona até ao Star Citizen 4.9)
![Separador de definições de OCR](../screenshots/ocr.png)

### 8. Página de início de sessão do portal web de administração
![Página de início de sessão do portal web de administração](../screenshots/admin_login.png)

### 9. Painel do portal web de administração
![Painel do portal web de administração](../screenshots/admin_dashboard.png)

### 10. Jogadores no portal web de administração
![Jogadores no portal web de administração](../screenshots/admin_players_list.png)

### 11. Lista de administradores do portal web de administração
![Lista de administradores do portal web de administração](../screenshots/admin_admin_list.png)

### 12. Lista de banimentos do portal web de administração
![Lista de banimentos do portal web de administração](../screenshots/admin_ban_list.png)

</details>

---

## 🗂️ Estrutura do projeto

- **/server**: servidor em Go. `voip/core` (estado, regra de proximidade, configuração, segurança), `voip/position` (WebSocket seguro para as posições), `voip/audio` (retransmissão de áudio UDP, ponte do Discord, gravações), `voip/admin` (portal de administração; as suas páginas em `voip/admin/web` são incorporadas com `go:embed`). `xuruvoip.service` é a unidade systemd reforçada.
- **/client**: cliente WPF para Windows (.NET 9). `Composition/AppComposition.cs` é a raiz de composição que cria os serviços e os controladores; `Controllers/` contém o seguimento da posição, os atalhos, as chamadas (hails), o rádio e o estado dos jogadores remotos; `Services/` contém o áudio, o OCR, a rede, o servidor Companion e outros serviços; `Resources/Companion/dashboard.html` é o painel do Companion, incorporado no executável.
- **/streamdeck**: plugin do Stream Deck (TypeScript) e o gerador de perfis.
- **/doc**: guias do utilizador e referência do protocolo.

---

## ⚙️ Arquitetura do sistema

O cliente envia as posições através de um WebSocket seguro e a voz por UDP. O plugin do Stream Deck e o painel do telemóvel comunicam apenas com o servidor HTTP local do cliente.

```mermaid
graph TB
    subgraph GAME ["Star Citizen (mesmo PC)"]
        OVL["Overlay de depuração r_DisplayInfo"]
        LOG["Game.log"]
    end

    subgraph CLIENT ["Cliente WPF XuruVoip"]
        direction TB
        subgraph POS ["Seguimento da posição"]
            OCR["OCR Tesseract, várias passagens"]
            GLC["Confirmação pelo Game.log: shard, saída do jogo, capacete, chegada quântica"]
            QT["Detetor de viagem quântica"]
            PTC["Controlador de seguimento da posição"]
        end
        subgraph CAP ["Captura"]
            MIC["Microfone"] --> VAD["PTT ou VAD WebRTC com retenção"]
            VAD --> FX["Noise gate, modulador de voz, filtros de capacete e de sussurro"]
            FX --> ENC["Codificador Opus"]
        end
        subgraph PLAY ["Reprodução"]
            JB["Buffer de jitter e descodificador Opus"] --> DSP["Efeitos de rádio, oclusão, reverberação, PA e intercomunicador"]
            DSP --> SPA["Panorâmica 3D ou HRTF, atenuação pela distância"]
            SPA --> MIX["Misturador e limitador"]
            MIX --> OUT["Dispositivo de saída"]
        end
        HUD["Overlay HUD: radar, legendas, voz para texto Whisper"]
        COMP["Servidor HTTP Companion, 127.0.0.1:8891"]
        TEL["Telemetria UDP, 127.0.0.1:8895"]
        WS["Cliente WebSocket de posição"]
        UDP["Cliente UDP de áudio"]
    end

    subgraph SERVER ["Servidor Go XuruVoip"]
        HUB["Hub de posições: autenticação, regra de proximidade, chamadas, intercomunicadores"]
        AUD["Retransmissão de áudio UDP"]
        DB["Base de dados SQLite"]
        ADM["Portal web de administração /admin"]
        DBR["Ponte de voz do Discord"]
    end

    OVL -->|captura de ecrã| OCR
    LOG -->|leitura do registo| GLC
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
    DISC["Canal de voz do Discord"] <--> DBR
    SD["Plugin do Stream Deck"] -->|"Consulta HTTP a cada segundo"| COMP
    PHONE["Navegador do telemóvel"] -->|"HTTP com token de acesso, opcional"| COMP
    BROWSER["Navegador do administrador"] -->|"HTTPS, TCP 8888"| ADM
    TEL --> SIM["Hardware de cockpit (sim-pit)"]
```

* **Fonte de posição:** o OCR do overlay `r_DisplayInfo` é a única fonte de posição no Star Citizen 4.10. O `Game.log` confirma a sessão (shard, saída do mundo do jogo) e fornece os eventos de capacete e de chegada quântica; o leitor de posição do Game.log só funciona até ao Star Citizen 4.9.
* **Regra de proximidade:** o servidor compara jogadores do mesmo shard, na mesma zona ou no mesmo referencial de planeta/sistema ([referência do protocolo](../doc/protocol.md#proximity-rule)). O radar, o mapa do Companion e os destinos de chamada utilizam a mesma regra.
* **Funcionamento interno do cliente:** `AppComposition` cria cada serviço e controlador por injeção através do construtor; o view model principal mantém o estado da interface e delega nos controladores.

---

## 💡 Visão geral das funcionalidades principais

O [Guia detalhado de funcionalidades](../doc/functionnalities.md) descreve cada funcionalidade; o [Guia do cliente](../doc/client_guide.md) explica onde ativá-la.

### 1. Áudio espacial 3D em tempo real
* **Panorâmica estéreo dinâmica:** projeta as coordenadas do interlocutor remoto sobre os vetores de direção Frente e Direita do ouvinte para calcular a panorâmica esquerda/direita com uma fórmula de potência constante.
* **Resolução da ambiguidade frente-trás:** atenua o volume em 25% se o interlocutor estiver atrás do ouvinte.
* **Atenuação pela distância:** as vozes de proximidade diminuem linearmente com a distância (até zero a 50 metros, ou 10 metros no modo sussurro).
* **Hierarquia de zonas e shards:** os jogadores em zonas vizinhas do mesmo planeta ou sistema são comparados nesse referencial comum; os jogadores em shards diferentes do servidor de jogo nunca estão em proximidade.

### 2. Acústica consoante a localização e oclusão em naves e bunkers
* **Oclusão por conveses e paredes:** se os jogadores estiverem em conveses diferentes (p. ex. Carrack, Hercules) ou em salas diferentes (p. ex. bunkers), são aplicados um filtro passa-baixo (frequências de corte de 300 Hz a 900 Hz) e uma atenuação de volume.
* **Reverberação ambiente:** utiliza palavras-chave do nome da zona para aplicar definições de reverberação em **grutas**, **bunkers** e **hangares**.

### 3. Simulação atmosférica de capacete e EVA
* **Silêncio em EVA:** o servidor deixa de retransmitir a voz de proximidade dos jogadores cuja zona é detetada como espaço aberto, obrigando à utilização dos canais de rádio.
* **Respirador da viseira:** simula a pressão do ar com a viseira descida: são adicionados ao microfone um som de respiração de baixa frequência e um zumbido de ventoinha do fato de dupla frequência (50 Hz + 100 Hz).
* **Sincronização automática da viseira:** lê as linhas de capacete do `Game.log` (que o Star Citizen 4.10 continua a escrever) para detetar quando um capacete é equipado ou retirado. Um botão **Detectar** no separador de definições **Geral** encontra o seu `Game.log` do Star Citizen (LIVE, depois PTU e EPTU).

### 4. Modulador de voz de ficção científica e moduladores de fato
* **Filtros DSP em tempo real:** deslocamento de tom no domínio do tempo, flanger, modulação em anel, saturação soft-tanh e bitcrushing.
* **Predefinições atmosféricas:** perfis de voz predefinidos **Alien**, **Cyborg**, **Robotic** ou **Pitch Shift** (de 0.5x a 2.0x).
* **Controlos deslizantes do modulador:** ajuste fino do tom, da frequência/mistura da modulação em anel, da profundidade/velocidade/realimentação do flanger e do bitcrush.

### 5. Degradação imersiva do rádio e sinais sonoros
* **Filtro passa-banda:** modela os filtros de rádio com cortes graves/agudos nos canais de rádio ou com a viseira do fato descida.
* **Degradação do sinal de rádio:** estreita a banda e mistura ruído estático à medida que a distância se aproxima do limite de alcance do rádio.
* **Sinais sonoros acústicos de rádio:** reproduz sinais de início e fim de transmissão nos canais de rádio, com quatro perfis (Military, Industrial, Alien, Vintage) e um editor personalizado.
* **Atraso de rádio pela distância planetária:** simula o atraso de propagação do sinal ($\approx 3.3\text{ ms}$ por quilómetro, até 3000 ms).
* **Sinais de PTT personalizados:** utiliza os seus próprios ficheiros WAV/MP3 (`radio_key_down` e `radio_key_up`) da pasta `Resources/`.

### 6. Sistema automático de intercomunicador de nave
* **Canais de intercomunicador do veículo:** ao embarcar num veículo, os jogadores são inscritos automaticamente num canal de rádio dinâmico `Intercom_<ContainerID>`.
* **Prioridade do piloto (ducking):** quando um jogador no cockpit ou no lugar do condutor transmite no intercomunicador, o restante áudio de proximidade é atenuado em 85%.
* **Degradação dinâmica do intercomunicador:** os canais de intercomunicador degradam-se consoante o estado do veículo (desativado por defeito, cada subefeito pode ser ativado separadamente):
  * **Impactos no escudo:** rajadas de estática e estalidos (2,5 segundos).
  * **Energia crítica:** zumbido de baixa tensão, distorção por soft clipping e tom mais grave.
  * **Viagem quântica:** varrimento de flanger/phaser com filtro pente e silvo de alta frequência.
  * *Star Citizen 4.10: a viagem quântica começa quando a velocidade medida por OCR no referencial do planeta ou do sistema estelar ultrapassa 5000 km/s em duas capturas consecutivas, e termina com a linha `Quantum Drive Arrived` do Game.log (alternativas: velocidade novamente abaixo de 1000 km/s, tempo limite de 10 minutos, saída do mundo do jogo). Os padrões de registo de impactos no escudo e de energia crítica não foram verificados no Star Citizen 4.10.*
* **Prazo de limpeza:** o servidor elimina um canal de intercomunicador 5 minutos depois de o último jogador sair da nave.

### 7. Overlay HUD compatível com Vulkan e radar tático 2D
* **Overlay Win32 que deixa passar os cliques:** um overlay HUD sem margens que mostra as ligações VoIP, os canais e quem está a falar (Star Citizen em modo de janela sem margens).
* **Personalizador interativo do HUD:** tema (Aegis, Anvil, Drake, RSI, Origin), posição e componentes visíveis (minirradar, lista de interlocutores, cabeçalho de ligação) a partir das definições ou da Companion App.
* **Indicador de estado do intercomunicador:** mostra `⚡ INTERCOM: STATIC BURST`, `⚡ INTERCOM: POWER LOSS` ou `⚡ INTERCOM: QUANTUM WAVE` enquanto um efeito de intercomunicador está ativo.
* **Minirradar tático:** um radar alinhado com o rumo que mostra os jogadores que consegue ouvir em proximidade, com anéis pulsantes à volta de quem fala.
* **Indicadores de elevação 3D:** mostra setas de direção vertical e diferenças de altura (p. ex. `Bob (▲ 12m)`) quando a separação vertical é de 2 metros ou mais.
* **Legendas de voz para texto:** transcreve o áudio recebido em legendas no HUD com um modelo Whisper offline (`ggml-tiny.bin`).

### 8. Comandos de voz PTT mãos-livres
* **Premir para comandar:** manter premida a tecla de comando de voz suprime a sua voz de saída e grava o comando; ao soltar, este é transcrito localmente com o modelo Whisper.
* **Comandos suportados:** viseira/capacete, silenciamento do microfone, seleção do canal de rádio, predefinições do modulador de voz, 34 controlos de nave simulados, captura de ecrã e macros de voz. A lista completa encontra-se na [referência de comandos de voz](../doc/functionnalities.md#voice-commands-reference).
* **Reconhecimento de palavras-chave multilingue:** inglês, francês, alemão, espanhol, português, japonês e chinês.
* **Filtro por limiar de confiança:** um controlo deslizante descarta as correspondências de baixa confiança.
* *Desativado por defeito; ao ativá-lo, é transferido o modelo Whisper offline (cerca de 75 MB), cujo tamanho e SHA-256 são verificados antes da utilização.*

### 9. Companion App e API REST
* **Servidor web HTTP local:** disponibiliza o painel numa porta configurável (por defeito `8891`, desativado por defeito), apenas em `127.0.0.1`, exceto se o acesso a partir da rede local estiver ativado.
* **Acesso a partir do telemóvel:** opcional; os dispositivos da rede local têm de apresentar o token de acesso da instalação, incluído no código QR apresentado pelo cliente.
* **Painel:** separadores Controlos, HUD, Mapa e Rede, para alternar silenciamentos, canais, capacete, modulador de voz e muito mais a partir de um telemóvel ou de um segundo ecrã.
* **API REST:** `GET /api/status` e `POST /api/action`, com o cabeçalho `X-XuruVoip-Client` em cada pedido ([API Companion](../doc/protocol.md#4-companion-api-local-http)).

### 10. Plugin do Stream Deck
* **Pacote de ações do Stream Deck:** 32 ações (28 teclas e 4 botões rotativos do Stream Deck +) para silenciar o microfone e o áudio, capacete, canais de rádio, PA, chamadas, alternâncias e telemetria.
* **Ícones de tecla dinâmicos:** o plugin consulta a cada segundo a API HTTP Companion local do cliente e atualiza o estado das teclas; é executado no mesmo PC e não precisa de token de acesso.
* **Título de frequência em direto:** mostra na tecla o nome do canal de rádio ativo.

### 11. Ponte de voz do Discord
* **Retransmissão de áudio bidirecional:** retransmite as comunicações entre um canal de rádio do servidor e um canal de voz do Discord.
* **Correspondência de alcunhas:** mostra no jogo os interlocutores do Discord com a respetiva alcunha no servidor do Discord.
* **Acompanhamento dinâmico de frequência:** pode seguir o canal ativo de um líder configurado ou dos jogadores com o perfil Command/Leader.

### 12. Segurança, rotação de registos e radar Canvas de administração
* **Proteção do servidor:** limites de taxa, bloqueio após falhas de início de sessão, limite de jogadores, filas de escrita por ligação, recuperação de falhas, validação de entradas e sessões de administração que expiram ao fim de 2 horas e são revogadas quando um administrador é eliminado ou muda de palavra-passe.
* **Ligações de confiança:** TLS com fixação do certificado na primeira utilização[^tofu] no cliente, e negociação de versão antes da autenticação.
* **Rotação diária de registos:** arquivo de registos no arranque que mantém apenas os 5 registos mais recentes.
* **Painel de administração:** painel web de administração em tempo real com um mapa de radar 2D interativo (zoom, deslocamento, rastos dos jogadores).

### 13. Distorção da voz por força G e esforço físico
* **Indisponível desde o Star Citizen 4.10:** o `Game.log` já não contém valores de força G nem de resistência, pelo que a opção aparece desativada no cliente. O efeito em si é mantido e continua a reagir aos valores manuais da Companion App e do botão rotativo do Stream Deck.
* **Tremolo e deslocamento de tom:** sob forças G elevadas, o áudio de saída é modulado com um tremolo (4-10 Hz, até 40% de profundidade) e torna-se mais grave (de 1.0 até 0.85).
* **Respiração ofegante:** sobrepõe um ruído de arquejo/respiração que acompanha o nível de esforço.

### 14. Retransmissão de rádio tática e balizas repetidoras multi-salto
* **Encaminhamento de sinal multi-salto:** os jogadores podem ativar o "Modo baliza" para funcionar como repetidor de rádio. Se dois jogadores estiverem fora do alcance de rádio direto (além de 1500 m), o cliente recetor executa o algoritmo de caminho mais curto de Dijkstra sobre os repetidores ativos.
* **Degradação pelo pior salto:** uma transmissão encaminhada (até 8000 m) é degradada de acordo com o seu pior salto, e não pela distância em linha reta.
* **Estado dinâmico:** o estado dos repetidores é sincronizado através do WebSocket de posição do servidor.

### 15. Sistema de anúncios (PA) da nave
* **Difusão de áudio em toda a nave:** difunde anúncios de voz a todos os tripulantes do mesmo veículo (`ContainerID`) e do mesmo shard.
* **DSP de PA e sinal de klaxon:** as transmissões de PA ignoram os silenciamentos locais de proximidade e de rádio, são reproduzidas ao centro, começam com um sinal de ficção científica e utilizam um filtro de megafone com reverberação de nave.

### 16. Telemetria para hardware externo (sincronização UDP de sim-pit)
* **Sincronização UDP em tempo real:** quando ativada, o cliente envia a cada 100 ms os seus estados de VoIP e de capacete em JSON para `127.0.0.1:8895` (porta configurável).
* **Conteúdo da telemetria:** inclui os estados de transmissão (`IsTransmittingProximity`, `IsTransmittingRadio`), os estados de receção (`IsReceivingProximity`, `IsReceivingRadio`), o estado da viseira (`HelmetVisorDown`), o canal ativo e a zona atual.
* **Pronto para integração de hardware:** para LEDs Arduino, indicadores de cockpit e outro hardware personalizado.

### 17. Simulação da densidade da atmosfera planetária
* **Escala do alcance:** os alcances de proximidade são ajustados à densidade da atmosfera planetária (p. ex. atenuação 3.5x mais rápida em Cellin, 0.75x mais lenta em Crusader), com base no nome da zona.
* **Abafamento em gás rarefeito:** ao ar livre em luas de atmosfera rarefeita, as vozes são abafadas com um filtro passa-baixo (p. ex. 800 Hz em Cellin).
* **Exceção em interiores pressurizados:** não se aplica dentro de cabinas de naves, instalações e estações. Desativado por defeito.

### 18. Gravador de voz pós-operação e portal AAR
* **Contentor Ogg/Opus sem sobrecarga:** guarda os pacotes Opus diretamente em ficheiros `.ogg` reproduzíveis no navegador, sem transcodificação no servidor.
* **Gravação definida pelo administrador:** grava apenas os alvos de proximidade, canal de rádio ou perfil ativados no portal de administração (requer `XURUVOIP_ENABLE_AAR_RECORDING=1`).
* **Cronologia de atividade em Canvas:** mostra os períodos de transmissão numa cronologia; os administradores podem reproduzir ou eliminar os clipes.

### 19. Sistema de chamadas (hailing) entre naves
* **Chamadas privadas:** chamadas privadas diretas entre jogadores a menos de 5000 m (mesmo shard, mesma zona ou mesmo referencial de planeta/sistema).
* **Transmissão mãos-livres na chamada:** a voz é enviada automaticamente durante as chamadas, sem push-to-talk.
* **Sinais de marcação:** sinal de marcação, toque, ligação e desconexão sintetizados.

### 20. Legendas com tradução em tempo real no HUD da viseira
* **Tradutor dinâmico de frases:** traduz frases militares/de voo comuns das vozes recebidas entre 7 idiomas.
* **Prefixo nas legendas do HUD:** apresenta o texto traduzido no HUD com o prefixo `[FROM -> TO]`.
* **Carregamento do Whisper a pedido:** transfere o modelo Whisper em segundo plano, se necessário.

### 21. Áudio espacial binaural HRTF
* **Simulação física do ouvido:** simula a sombra acústica da cabeça com ITD (diferença de tempo interaural) e atenuação passa-baixo ILD (diferença de nível interaural).
* **Compatibilidade estéreo:** pistas de áudio 3D em auscultadores estéreo comuns.

### 22. Espectrograma 3D no HUD da viseira
* **Overlay de telemetria FFT:** calcula em tempo real FFT de 64 pontos sobre as vozes recebidas.
* **Visualização dinâmica no HUD:** mostra 8 bandas espectrais junto dos interlocutores ativos no HUD.

### 23. Controlos de nave por voz
* **Tradução de voz para tecla:** compara os comandos de voz (p. ex. "open doors") com dicionários em 7 idiomas.
* **Pressões de tecla diretas:** simula pressões de tecla com a API Win32 `keybd_event` (mantidas durante 50 ms, com modificadores), utilizando as teclas definidas no separador **Atalhos**.

### 24. Reprodução 3D AAR no servidor
* **Registo de coordenadas:** durante a gravação, o servidor regista a cada 500 ms as coordenadas e zonas dos jogadores num ficheiro `<session_id>_positions.jsonl`.
* **Reprodução 3D WebGL sincronizada:** mostra a trajetória 3D e os impulsos de fala numa vista interativa Three.js, sincronizada com o áudio gravado.

### 25. Visualizador do histórico de legendas de voz na aplicação
* **Separador de legendas:** a consola da janela principal tem um separador **LEGENDAS DE VOZ** ao lado da consola do sistema.
* **Histórico de legendas:** lista até 30 legendas e comandos de voz anteriores com a hora e o remetente.

### 26. Assistente de calibração de comandos de voz Whisper
* **Simulação suspensa:** durante a calibração, as pressões de tecla simuladas e as ações do cliente ficam bloqueadas, para que os comandos possam ser testados em segurança.
* **Correspondências em tempo real:** apresenta na janela de definições o texto transcrito, a pontuação de confiança e o comando reconhecido.

### 27. Modo sussurro (comunicação furtiva) com limite de proximidade de 10 m
* **Alcance de proximidade de 10 m:** limita o alcance de proximidade a **10.0 m** tanto no cliente como no servidor.
* **DSP otimizado para sussurro:** coloca o VAD no modo de alta qualidade, aumenta o ganho de captura em **+6 dB (2.0x)** e aplica um **filtro passa-alto de 400 Hz**.
* **Alternância:** atalho global **Alt + W** (configurável), as definições, a Companion App ou o Stream Deck; o registo de eventos confirma a alteração.

### 28. Captura de ecrã do jogo por comando de voz
* **Comando de captura mãos-livres:** reconhece comandos de captura localizados (p. ex. em inglês `"take screenshot"`, em francês `"capturer ecran"`).
* **Captura do cliente ativo:** captura a janela do Star Citizen com GDI+ `CopyFromScreen`.
* **Gravação e flash no HUD:** guarda ficheiros PNG (`sc_screenshot_*.png`) em `Imagens\XuruVOIP` (pasta alternativa `%LOCALAPPDATA%\XuruVoip\Screenshots`) e faz piscar uma margem verde no overlay HUD.

### 29. Indicador de saturação do microfone no HUD da viseira
* **Verificação de ganho excessivo em tempo real:** examina as amostras capturadas antes do corte.
* **Retenção de 800 ms:** permanece ativo durante 800 ms depois de uma amostra atingir os limites de 16 bits.
* **Alerta no overlay HUD:** mostra uma margem vermelha à volta do overlay HUD enquanto está ativo (e `CLIP!` na tecla de comando de voz do Stream Deck).

### 30. Squelch de rádio e gerador de tons personalizado
* **Perfis de sinal sonoro:** perfis de sinal de rádio Military, Industrial, Alien, Vintage e Custom.
* **Parâmetros sintetizados:** controlos deslizantes para a frequência do tom, a duração do tom e a duração do squelch, além de um editor de sinais personalizado (forma de onda, varrimento de frequência, ataque/decaimento).

### 31. Modo de diagnóstico com retorno de voz local
* **Modo de teste de latência:** devolve o áudio processado do seu microfone aos seus auscultadores.
* **Atraso de 200 ms:** reproduz com um atraso de 200 ms para simular a latência de rede e evitar realimentação.

### 32. Tema OLED de alto contraste da Companion App
* **Modo preto absoluto:** muda o painel do Companion para um tema preto liso (`#000000`).
* **Memória do tema:** guarda a escolha no `localStorage` do navegador.

### 33. DSP de noise gate
* **Corte por limiar RMS:** silencia as tramas de áudio capturadas abaixo de um limiar configurável (por defeito -45 dB) antes da transmissão.

### 34. Modo de bloqueio do push-to-talk (PTT)
* **Transmissão de voz alternada:** uma pressão na tecla PTT abre a transmissão até a mesma tecla ser premida novamente.

### 35. Retransmissão de acessibilidade de texto para fala (TTS)
* **Sintetizador de voz local:** lê em voz alta, localmente, as legendas e os avisos de chamada com a síntese de voz do Windows.
* **Chat do jogo:** deixou de estar disponível desde o Star Citizen 4.10 (as mensagens de chat não são escritas no Game.log).

### 36. Executor de sequências de macros de voz
* **Editor visual de macros:** um separador de definições para criar macros, gravar teclas simuladas, reordenar os passos e definir os atrasos de cada passo. Duas macros incluídas: "prepare for landing" e "prepare for combat".

### 37. Perfis de toque de chamada por fabricante
* **Ambientes sonoros corporativos:** toques de chamada sintetizados no estilo de Aegis, Anvil, Drake, Origin e RSI.

### 38. Assistente interativo de calibração de áudio
* **Teste de microfone de 5 segundos:** em **Dispositivos e Níveis**, **Testar microfone (5 s)** grava o seu microfone (com ganho e noise gate aplicados, nada é transmitido) e reproduz localmente com o seu modulador de voz, como proximidade, rádio ou anúncio. Requer ligação ao servidor.

### 39. Gráfico de rede da Companion App
* **Diagnóstico de rede:** traça a latência, o jitter, a perda de pacotes e uma intensidade de sinal estimada do último diagnóstico, com um botão para iniciar um novo.

### 40. Motor de palavra de ativação por voz
* **Ativação mãos-livres:** executa um comando de voz quando a sua fala transcrita começa por uma palavra de ativação (`aegis`, `computer`, `ordinateur` ou `computadora`).

---

## 🛠️ Instalação do cliente

Requisitos: Windows 10 ou 11 (x64). O [Guia do cliente](../doc/client_guide.md#-installing-the-client) detalha os passos, incluindo como desbloquear os ficheiros não assinados.

* **winget (apenas versões finais):** `winget install XuruDragon.XuruVOIPClient`
* **Instalador MSI:** `XuruVoipClient-win-x64.msi` a partir da [página de versões][releases].
* **ZIP portátil:** `XuruVoipClient-win-x64.zip` a partir da [página de versões][releases].
* **A partir do código-fonte:** instale o SDK do .NET 9 e execute `dotnet run` na pasta `client`.

As versões de pré-lançamento (por exemplo, 1.0.0-RC2) só estão disponíveis em MSI e ZIP. Cada versão inclui um ficheiro `SHA256SUMS` e um atestado de proveniência da compilação.

Após a instalação, abra **Definições**: a [visão geral da janela de definições](../doc/client_guide.md#️-settings-window-overview) lista os dez separadores e [Seguimento da posição](../doc/client_guide.md#-position-tracking-star-citizen-410) explica a configuração de OCR necessária no Star Citizen 4.10.

---

## 🖥️ Servidor XuruVoip (Go)

O servidor coordena as posições dos jogadores, autentica os jogadores e encaminha os pacotes de áudio consoante a distância, os shards, as zonas e os canais de rádio.

### Funcionalidades principais

* **Controlo de proximidade no servidor:** retransmite o áudio de proximidade apenas para jogadores dentro do alcance (50 m, ou 10 m no modo sussurro) no mesmo shard e na mesma zona ou referencial de planeta/sistema.
* **Configuração espacial:** `XURUVOIP_SPATIAL_AUDIO` define se são enviadas aos clientes as posições dos interlocutores ou apenas as distâncias.
* **Encaminhamento de rádio multicanal:** os jogadores ouvem vários canais de rádio enquanto transmitem no seu canal ativo.
* **Sistema de perfis de áudio:** atribui perfis de áudio aos jogadores.
* **Persistência SQLite:** guarda contas, canais, perfis e banimentos entre reinícios.
* **Segurança contra contornos:** banimentos por nome de utilizador, IP e impressão digital de hardware (HWID/MachineGuid).
* **Portal web de administração:** portal HTTPS com painel em direto, registos, gestão de canais/perfis, banimentos, um mapa de radar 2D e as gravações AAR.
* **Rotação de registos no arranque:** muda o nome de `xuruvoip.log` para `xuruvoip.YYYY-MM-DD.log` no arranque quando este contém entradas de um dia anterior, mantendo os 5 ficheiros mais recentes.

### Início rápido

1. Transfira `xuruvoip-server-windows-x64.exe` ou `xuruvoip-server-linux-x64` a partir da [página de versões][releases] (verifique-o com `SHA256SUMS`).
2. Execute-o uma vez: cria o ficheiro de definições `.env`, a base de dados e um certificado TLS autoassinado, e apresenta a conta de administrador principal e a impressão digital do certificado.
3. Abra as portas: TCP `8888` (posições e portal de administração), UDP `8888` (diagnóstico de rede) e UDP `8889` (áudio).
4. Indique aos jogadores o seu endereço, a porta e a palavra-passe do servidor (`XURUVOIP_SERVER_PASSWORD` no `.env`, exceto se o servidor for público).
5. Abra o portal de administração em `https://<server>:8888/admin`.

O [Guia de configuração do servidor](../doc/server_guide.md) aborda:
* [A execução como serviço Linux (systemd)](../doc/server_guide.md#running-as-a-linux-service-systemd) com a unidade reforçada `server/xuruvoip.service` (utilizador dedicado `xuruvoip`, dados em `/var/lib/xuruvoip`), e [como serviço Windows (NSSM)](../doc/server_guide.md#running-as-a-windows-service-nssm).
* [O ficheiro de definições `.env`](../doc/server_guide.md#️-step-2-customizing-settings-the-env-file) com cada chave e o respetivo valor por defeito.
* A configuração da [ponte de voz do Discord](../doc/server_guide.md#️-step-3-setting-up-the-discord-voice-bridge).
* [A compilação a partir do código-fonte](../doc/server_guide.md#building-from-source) (Go 1.26).

As versões seguem a tag Git (`vX.Y.Z` ou `vX.Y.Z-PRE`, [Versionamento Semântico][semver]).

---

## 📱 Companion App e integração com o Stream Deck

O XuruVOIP inclui um serviço web Companion App integrado e um plugin oficial do Stream Deck para monitorizar e acionar ações de voz a partir de dispositivos secundários ou teclas físicas.

### 1. Companion App
1. No cliente, abra **Definições** > **Integrações** e marque **Ativar servidor HTTP Companion** (porta por defeito `8891`). Opcionalmente, marque **Ativar mapa tático do copiloto (MFD)** para o separador do mapa.
2. No mesmo PC, abra `http://localhost:8891`.
3. Para um telemóvel ou tablet, marque **Permitir acesso a partir da rede local (telemóvel)**, clique em **Mostrar QR** e leia o código QR. Este contém o token de acesso que os dispositivos da rede têm de apresentar.

Consulte [Utilizar a Companion App](../doc/client_guide.md#-using-the-companion-app) para os separadores do painel.

### 2. Plugin do Stream Deck
1. Transfira `com.xurudragon.xuruvoip.streamDeckPlugin` a partir da [página de versões][releases] e faça duplo clique no ficheiro (software Stream Deck 7.4 ou posterior).
2. Ative o servidor HTTP Companion no cliente (passo 1 acima). O plugin é executado no mesmo PC e não precisa de token.
3. Arraste ações da categoria **XuruVOIP** para as suas teclas e, se a tiver alterado, defina a **Companion Port** no Property Inspector.

Os perfis prontos a usar para Mini, Classic, XL, + e + XL são publicados como `XuruVOIP_<device>_<layout>.streamDeckProfile`. O [Guia do plugin do Stream Deck](../doc/streamdeck_guide.md) lista as 32 ações e a disposição dos perfis.

---

## 👥 Créditos

Desenvolvido por **[@XuruDragon](https://github.com/XuruDragon)**.

[^ocr]: Reconhecimento ótico de caracteres: leitura de texto a partir de uma imagem, neste caso uma captura do ecrã do jogo.
[^dpapi]: Data Protection API: um serviço do Windows que cifra dados com uma chave associada à conta de utilizador do Windows.
[^tofu]: Confiança na primeira utilização (Trust on first use): o primeiro certificado visto para um servidor é considerado de confiança e fixado; qualquer alteração posterior é tratada como uma possível interceção.

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
[semver]: https://semver.org/
