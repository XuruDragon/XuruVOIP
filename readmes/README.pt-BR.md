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

XuruVoip é um **conjunto de comunicação de voz 3D (VoIP)** seguro e espacializado, projetado especificamente para **Star Citizen**. Ele é composto por um servidor em Go e um cliente para Windows (WPF) com um Companion App integrado (interface web local), além de um plugin para Elgato Stream Deck.

### 🎯 Objetivo do projeto
O objetivo do XuruVoip é oferecer aos eventos de Star Citizen, às organizações de roleplay e aos esquadrões táticos um **nível inédito de imersão sonora e de praticidade operacional**. O cliente lê a sua posição no overlay de depuração do jogo na tela (OCR[^ocr]) e confirma a sua sessão, o seu capacete e os eventos quânticos a partir do `Game.log`. Em seguida, o XuruVoip posiciona as vozes dos jogadores no espaço 3D, simula atmosferas planetárias e o vácuo e roteia automaticamente as comunicações de nave e táticas.

---

### 🗺️ Índice de navegação

| Seção | Descrição |
| :--- | :--- |
| [📖 Guia detalhado de funcionalidades](../doc/functionnalities.md) | Explicação técnica e de uso das 40 funcionalidades implementadas. |
| [📖 Guias de usuário não técnicos](#-guias-de-usuário-não-técnicos) | Guias passo a passo para o cliente, o servidor e o Stream Deck, e a referência do protocolo. |
| [🔄 Compatibilidade e atualização](#-compatibilidade-e-atualização-a-partir-da-100-rc1) | O que muda ao atualizar a partir da 1.0.0-RC1. |
| [📸 Capturas de tela e interface](#-capturas-de-tela-e-interface) | Telas do cliente, portal de administração e configurações. |
| [🗂️ Estrutura do projeto](#️-estrutura-do-projeto) | Organização do repositório e detalhamento das pastas. |
| [⚙️ Arquitetura do sistema](#️-arquitetura-do-sistema) | Como o cliente, o servidor e os dispositivos externos se comunicam. |
| [💡 Visão geral das funcionalidades principais](#-visão-geral-das-funcionalidades-principais) | Resumo das 40 funcionalidades espaciais, de rádio e de integração. |
| [🛠️ Instalação do cliente](#️-instalação-do-cliente) | Instalação via winget, MSI e ZIP portátil. |
| [🖥️ Servidor XuruVoip (Go)](#️-servidor-xuruvoip-go) | Início rápido do servidor, portas e links para o guia de hospedagem. |
| [📱 Companion App e Stream Deck](#-companion-app-e-integração-com-o-stream-deck) | Painel para o celular e plugin do Stream Deck. |

---

## 📖 Guias de usuário não técnicos

Se você não tem formação em informática, estes guias explicam tudo passo a passo:

* 📖 **[Guia detalhado de funcionalidades](../doc/functionnalities.md)**: como cada funcionalidade funciona, como usá-la e para que serve.
* 🎮 **[Guia do usuário do cliente](../doc/client_guide.md)**: instalação do cliente, rastreamento de posição no Star Citizen 4.10, dispositivos de áudio, push-to-talk, abas de configurações, Companion App e solução de problemas.
* 🖥️ **[Guia de configuração do servidor](../doc/server_guide.md)**: hospedar um servidor, portas do firewall, serviços Linux e Windows, o arquivo de configurações `.env`, a ponte de voz do Discord e o portal de administração.
* 🎛️ **[Guia do plugin do Stream Deck](../doc/streamdeck_guide.md)**: instalação do plugin, as 32 ações e os perfis prontos para uso.
* 🔌 **[Protocolo de rede](../doc/protocol.md)**: formato de troca entre cliente e servidor (WebSocket de posição, pacotes de áudio UDP, negociação de versão, confiança no certificado) e a API Companion local.

---

## 🔄 Compatibilidade e atualização a partir da 1.0.0-RC1

A versão 1.0.0-RC2 e posteriores usam o **protocolo de rede v2**, que não é compatível com a 1.0.0-RC1:

* **Atualize ao mesmo tempo o servidor, todos os clientes e o plugin do Stream Deck.** Um servidor recusa clientes com outra versão de protocolo (`unsupported_version`) e um cliente informa `server_outdated` quando o servidor é mais antigo. Os clientes mais recentes recusam o plugin do Stream Deck da RC1.
* **As versões de pré-lançamento não estão no winget.** Instale a 1.0.0-RC2 e as demais versões de pré-lançamento pela [página de versões][releases] (MSI ou ZIP).
* **As configurações do cliente são migradas automaticamente:** as senhas e o token do Companion são criptografados com o Windows DPAPI[^dpapi], a fonte de posição passa uma única vez para OCR (o Star Citizen 4.10 não grava mais as coordenadas no `Game.log`) e os celulares precisam reativar o acesso pela rede local e escanear o novo QR code.
* **Os dados do servidor são mantidos** (`.env`, banco de dados, certificado, gravações). O serviço Linux agora é executado com um usuário dedicado e seus dados ficam em `/var/lib/xuruvoip`, e o áudio usa UDP `8889` (TCP `8889` não é mais usado).
* **Os nomes de jogador** devem ter de 3 a 32 caracteres: letras, dígitos, `_` e `-`.

Detalhes: [Guia do cliente](../doc/client_guide.md#-compatibility-and-upgrading-from-100-rc1), [Guia do servidor](../doc/server_guide.md#-compatibility-and-upgrading-from-100-rc1), [Guia do Stream Deck](../doc/streamdeck_guide.md#-compatibility-and-upgrading-from-100-rc1).

---

## 📸 Capturas de tela e interface

As capturas do cliente foram feitas com uma versão anterior: a janela de configurações atual tem dez abas (veja o [Guia do cliente](../doc/client_guide.md#️-settings-window-overview)) e usa por padrão a fonte de posição OCR.

<details>
<summary>📸 Clique para ver as capturas de tela</summary>

### 1. Janela principal do cliente
![Janela principal do cliente](../screenshots/main.png)

### 2. Aba de configurações de áudio (controle do áudio espacial 3D)
![Aba de configurações de áudio](../screenshots/audio.png)

### 3. Aba de configurações gerais (idioma e seleção do Game.log)
![Aba de configurações gerais](../screenshots/general.png)

### 4. Aba de configurações de conexão
![Aba de configurações de conexão](../screenshots/connection.png)

### 5. Aba de configurações de atalhos
![Aba de configurações de atalhos](../screenshots/hotkeys.png)

### 6. Aba de configurações do overlay (HUD Vulkan e DirectX)
![Aba de configurações do overlay](../screenshots/overlay.png)

### 7. Aba de configurações de OCR (fonte de posição; mostrada com o leitor do Game.log, que só funciona até o Star Citizen 4.9)
![Aba de configurações de OCR](../screenshots/ocr.png)

### 8. Página de login do portal web de administração
![Página de login do portal web de administração](../screenshots/admin_login.png)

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

- **/server**: servidor em Go. `voip/core` (estado, regra de proximidade, configuração, segurança), `voip/position` (WebSocket seguro para as posições), `voip/audio` (relay de áudio UDP, ponte do Discord, gravações), `voip/admin` (portal de administração; suas páginas em `voip/admin/web` são incorporadas com `go:embed`). `xuruvoip.service` é a unidade systemd reforçada.
- **/client**: cliente WPF para Windows (.NET 9). `Composition/AppComposition.cs` é a raiz de composição que cria os serviços e os controladores; `Controllers/` contém o rastreamento de posição, os atalhos, as chamadas (hails), o rádio e o estado dos jogadores remotos; `Services/` contém o áudio, o OCR, a rede, o servidor Companion e outros serviços; `Resources/Companion/dashboard.html` é o painel do Companion, incorporado ao executável.
- **/streamdeck**: plugin do Stream Deck (TypeScript) e o gerador de perfis.
- **/doc**: guias do usuário e referência do protocolo.

---

## ⚙️ Arquitetura do sistema

O cliente envia as posições por um WebSocket seguro e a voz por UDP. O plugin do Stream Deck e o painel do celular se comunicam apenas com o servidor HTTP local do cliente.

```mermaid
graph TB
    subgraph GAME ["Star Citizen (mesmo PC)"]
        OVL["Overlay de depuração r_DisplayInfo"]
        LOG["Game.log"]
    end

    subgraph CLIENT ["Cliente WPF XuruVoip"]
        direction TB
        subgraph POS ["Rastreamento de posição"]
            OCR["OCR Tesseract, várias passagens"]
            GLC["Confirmação pelo Game.log: shard, saída do jogo, capacete, chegada quântica"]
            QT["Detector de viagem quântica"]
            PTC["Controlador de rastreamento de posição"]
        end
        subgraph CAP ["Captura"]
            MIC["Microfone"] --> VAD["PTT ou VAD WebRTC com retenção"]
            VAD --> FX["Noise gate, modulador de voz, filtros de capacete e de sussurro"]
            FX --> ENC["Codificador Opus"]
        end
        subgraph PLAY ["Reprodução"]
            JB["Buffer de jitter e decodificador Opus"] --> DSP["Efeitos de rádio, oclusão, reverberação, PA e intercomunicador"]
            DSP --> SPA["Panorâmica 3D ou HRTF, atenuação por distância"]
            SPA --> MIX["Mixer e limitador"]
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
        AUD["Relay de áudio UDP"]
        DB["Banco de dados SQLite"]
        ADM["Portal web de administração /admin"]
        DBR["Ponte de voz do Discord"]
    end

    OVL -->|captura de tela| OCR
    LOG -->|leitura do log| GLC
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
    PHONE["Navegador do celular"] -->|"HTTP com token de acesso, opcional"| COMP
    BROWSER["Navegador do administrador"] -->|"HTTPS, TCP 8888"| ADM
    TEL --> SIM["Hardware de cockpit (sim-pit)"]
```

* **Fonte de posição:** o OCR do overlay `r_DisplayInfo` é a única fonte de posição no Star Citizen 4.10. O `Game.log` confirma a sessão (shard, saída do mundo do jogo) e fornece os eventos de capacete e de chegada quântica; o leitor de posição do Game.log só funciona até o Star Citizen 4.9.
* **Regra de proximidade:** o servidor compara jogadores do mesmo shard, na mesma zona ou no mesmo referencial de planeta/sistema ([referência do protocolo](../doc/protocol.md#proximity-rule)). O radar, o mapa do Companion e os destinos de chamada usam a mesma regra.
* **Funcionamento interno do cliente:** `AppComposition` cria cada serviço e controlador por injeção via construtor; o view model principal mantém o estado da interface e delega aos controladores.

---

## 💡 Visão geral das funcionalidades principais

O [Guia detalhado de funcionalidades](../doc/functionnalities.md) descreve cada funcionalidade; o [Guia do cliente](../doc/client_guide.md) explica onde ativá-la.

### 1. Áudio espacial 3D em tempo real
* **Panorâmica estéreo dinâmica:** projeta as coordenadas do interlocutor remoto sobre os vetores de direção Frente e Direita do ouvinte para calcular a panorâmica esquerda/direita com uma fórmula de potência constante.
* **Resolução da ambiguidade frente-trás:** atenua o volume em 25% se o interlocutor estiver atrás do ouvinte.
* **Atenuação por distância:** as vozes de proximidade diminuem linearmente com a distância (até zero a 50 metros, ou 10 metros no modo sussurro).
* **Hierarquia de zonas e shards:** jogadores em zonas vizinhas do mesmo planeta ou sistema são comparados nesse referencial comum; jogadores em shards diferentes do servidor do jogo nunca estão em proximidade.

### 2. Acústica conforme a localização e oclusão em naves e bunkers
* **Oclusão por conveses e paredes:** se os jogadores estão em conveses diferentes (ex.: Carrack, Hercules) ou em salas diferentes (ex.: bunkers), são aplicados um filtro passa-baixa (frequências de corte de 300 Hz a 900 Hz) e uma atenuação de volume.
* **Reverberação ambiente:** usa palavras-chave do nome da zona para aplicar configurações de reverberação em **cavernas**, **bunkers** e **hangares**.

### 3. Simulação atmosférica de capacete e EVA
* **Silêncio em EVA:** o servidor deixa de retransmitir a voz de proximidade dos jogadores cuja zona é detectada como espaço aberto, obrigando o uso dos canais de rádio.
* **Respirador do visor:** simula a pressão do ar com o visor abaixado: um som de respiração de baixa frequência e um zumbido de ventilador do traje em dupla frequência (50 Hz + 100 Hz) são adicionados ao microfone.
* **Sincronização automática do visor:** lê as linhas de capacete do `Game.log` (que o Star Citizen 4.10 continua gravando) para detectar quando um capacete é equipado ou removido. Um botão **Detectar** na aba de configurações **Geral** encontra o seu `Game.log` do Star Citizen (LIVE, depois PTU e EPTU).

### 4. Modulador de voz de ficção científica e moduladores de traje
* **Filtros DSP em tempo real:** deslocamento de tom no domínio do tempo, flanger, modulação em anel, saturação soft-tanh e bitcrushing.
* **Predefinições atmosféricas:** perfis de voz predefinidos **Alien**, **Cyborg**, **Robotic** ou **Pitch Shift** (de 0.5x a 2.0x).
* **Controles deslizantes do modulador:** ajuste fino do tom, da frequência/mixagem da modulação em anel, da profundidade/velocidade/realimentação do flanger e do bitcrush.

### 5. Degradação imersiva do rádio e bipes
* **Filtro passa-banda:** modela os filtros de rádio com cortes graves/agudos nos canais de rádio ou com o visor do traje abaixado.
* **Degradação do sinal de rádio:** estreita a banda e mistura ruído estático à medida que a distância se aproxima do limite de alcance do rádio.
* **Bipes acústicos de rádio:** toca bipes de início e fim de transmissão nos canais de rádio, com quatro perfis (Military, Industrial, Alien, Vintage) e um designer personalizado.
* **Atraso de rádio pela distância planetária:** simula o atraso de propagação do sinal ($\approx 3.3\text{ ms}$ por quilômetro, até 3000 ms).
* **Bipes de PTT personalizados:** usa seus próprios arquivos WAV/MP3 (`radio_key_down` e `radio_key_up`) da pasta `Resources/`.

### 6. Sistema automático de intercomunicador de nave
* **Canais de intercomunicador do veículo:** ao embarcar em um veículo, os jogadores são inscritos automaticamente em um canal de rádio dinâmico `Intercom_<ContainerID>`.
* **Prioridade do piloto (ducking):** quando um jogador no cockpit ou no assento do motorista transmite no intercomunicador, o restante do áudio de proximidade é atenuado em 85%.
* **Degradação dinâmica do intercomunicador:** os canais de intercomunicador se degradam conforme o estado do veículo (desativado por padrão, cada subefeito pode ser ativado separadamente):
  * **Impactos no escudo:** rajadas de estática e estalos (2,5 segundos).
  * **Energia crítica:** zumbido de baixa tensão, distorção por soft clipping e tom mais grave.
  * **Viagem quântica:** varredura de flanger/phaser com filtro pente e chiado de alta frequência.
  * *Star Citizen 4.10: a viagem quântica começa quando a velocidade medida por OCR no referencial do planeta ou do sistema estelar passa de 5.000 km/s em duas capturas consecutivas, e termina com a linha `Quantum Drive Arrived` do Game.log (alternativas: velocidade de volta abaixo de 1.000 km/s, tempo limite de 10 minutos, saída do mundo do jogo). Os padrões de log de impactos no escudo e de energia crítica não foram verificados no Star Citizen 4.10.*
* **Prazo de limpeza:** o servidor exclui um canal de intercomunicador 5 minutos depois que o último jogador deixa a nave.

### 7. Overlay HUD compatível com Vulkan e radar tático 2D
* **Overlay Win32 que deixa passar os cliques:** um overlay HUD sem bordas que mostra as conexões VoIP, os canais e quem está falando (Star Citizen em modo janela sem bordas).
* **Personalizador interativo do HUD:** tema (Aegis, Anvil, Drake, RSI, Origin), posição e componentes visíveis (minirradar, lista de interlocutores, cabeçalho de conexão) pelas configurações ou pelo Companion App.
* **Indicador de estado do intercomunicador:** mostra `⚡ INTERCOM: STATIC BURST`, `⚡ INTERCOM: POWER LOSS` ou `⚡ INTERCOM: QUANTUM WAVE` enquanto um efeito de intercomunicador está ativo.
* **Minirradar tático:** um radar alinhado ao rumo que mostra os jogadores que você ouve em proximidade, com anéis pulsantes ao redor de quem fala.
* **Indicadores de elevação 3D:** mostra setas de direção vertical e diferenças de altura (ex.: `Bob (▲ 12m)`) quando a separação vertical é de 2 metros ou mais.
* **Legendas de voz para texto:** transcreve o áudio recebido em legendas no HUD com um modelo Whisper offline (`ggml-tiny.bin`).

### 8. Comandos de voz PTT mãos-livres
* **Pressionar para comandar:** manter pressionada a tecla de comando de voz suprime a sua voz de saída e grava o comando; ao soltar, ele é transcrito localmente com o modelo Whisper.
* **Comandos suportados:** visor/capacete, silenciamento do microfone, seleção do canal de rádio, predefinições do modulador de voz, 34 controles de nave simulados, captura de tela e macros de voz. A lista completa está na [referência de comandos de voz](../doc/functionnalities.md#voice-commands-reference).
* **Reconhecimento de palavras-chave multilíngue:** inglês, francês, alemão, espanhol, português, japonês e chinês.
* **Filtro por limite de confiança:** um controle deslizante descarta as correspondências de baixa confiança.
* *Desativado por padrão; ao ativá-lo, o modelo Whisper offline (cerca de 75 MB) é baixado e tem o tamanho e o SHA-256 verificados antes do uso.*

### 9. Companion App e API REST
* **Servidor web HTTP local:** serve o painel em uma porta configurável (padrão `8891`, desativado por padrão), apenas em `127.0.0.1`, a menos que o acesso pela rede local esteja ativado.
* **Acesso pelo celular:** opcional; os dispositivos da rede local precisam apresentar o token de acesso da instalação, incluído no QR code exibido pelo cliente.
* **Painel:** abas Controles, HUD, Mapa e Rede, para alternar silenciamentos, canais, capacete, modulador de voz e mais a partir de um celular ou de uma segunda tela.
* **API REST:** `GET /api/status` e `POST /api/action`, com o cabeçalho `X-XuruVoip-Client` em cada requisição ([API Companion](../doc/protocol.md#4-companion-api-local-http)).

### 10. Plugin do Stream Deck
* **Pacote de ações do Stream Deck:** 32 ações (28 teclas e 4 dials do Stream Deck +) para silenciar o microfone e o áudio, capacete, canais de rádio, PA, chamadas, alternâncias e telemetria.
* **Ícones de tecla dinâmicos:** o plugin consulta a cada segundo a API HTTP Companion local do cliente e atualiza o estado das teclas; ele roda no mesmo PC e não precisa de token de acesso.
* **Título de frequência ao vivo:** mostra na tecla o nome do canal de rádio ativo.

### 11. Ponte de voz do Discord
* **Relay de áudio bidirecional:** retransmite as comunicações entre um canal de rádio do servidor e um canal de voz do Discord.
* **Mapeamento de apelidos:** mostra no jogo os interlocutores do Discord com o apelido deles no servidor do Discord.
* **Acompanhamento dinâmico de frequência:** pode seguir o canal ativo de um líder configurado ou dos jogadores com o perfil Command/Leader.

### 12. Segurança, rotação de logs e radar Canvas de administração
* **Proteção do servidor:** limites de taxa, bloqueio após falhas de login, limite de jogadores, filas de escrita por conexão, recuperação de falhas, validação de entradas e sessões de administração que expiram após 2 horas e são revogadas quando um administrador é excluído ou troca a senha.
* **Conexões confiáveis:** TLS com fixação do certificado no primeiro uso[^tofu] no cliente, e negociação de versão antes da autenticação.
* **Rotação diária de logs:** arquivamento de logs na inicialização que mantém apenas os 5 logs mais recentes.
* **Painel de administração:** painel web de administração em tempo real com um mapa de radar 2D interativo (zoom, deslocamento, rastros dos jogadores).

### 13. Distorção da voz por força G e esforço físico
* **Indisponível desde o Star Citizen 4.10:** o `Game.log` não contém mais valores de força G nem de stamina, por isso a opção aparece desabilitada no cliente. O efeito em si é mantido e continua reagindo aos valores manuais do Companion App e do dial do Stream Deck.
* **Tremolo e deslocamento de tom:** sob forças G elevadas, o áudio de saída é modulado com um tremolo (4-10 Hz, até 40% de profundidade) e fica mais grave (de 1.0 até 0.85).
* **Respiração ofegante:** sobrepõe um ruído de ofego/respiração que acompanha o nível de esforço.

### 14. Relay de rádio tático e balizas repetidoras multi-salto
* **Roteamento de sinal multi-salto:** os jogadores podem ativar o "Modo baliza" para funcionar como repetidor de rádio. Se dois jogadores estão fora do alcance de rádio direto (além de 1500 m), o cliente receptor executa o algoritmo de caminho mais curto de Dijkstra sobre os repetidores ativos.
* **Degradação pelo pior salto:** uma transmissão roteada (até 8000 m) é degradada conforme o seu pior salto, e não pela distância em linha reta.
* **Estado dinâmico:** o estado dos repetidores é sincronizado pelo WebSocket de posição do servidor.

### 15. Sistema de anúncios (PA) da nave
* **Transmissão de áudio para toda a nave:** transmite anúncios de voz a todos os tripulantes do mesmo veículo (`ContainerID`) e do mesmo shard.
* **DSP de PA e bipe de klaxon:** as transmissões de PA ignoram os silenciamentos locais de proximidade e de rádio, são reproduzidas centralizadas, começam com um bipe de ficção científica e usam um filtro de megafone com reverberação de nave.

### 16. Telemetria para hardware externo (sincronização UDP de sim-pit)
* **Sincronização UDP em tempo real:** quando ativado, o cliente envia a cada 100 ms seus estados de VoIP e de capacete em JSON para `127.0.0.1:8895` (porta configurável).
* **Conteúdo da telemetria:** inclui os estados de transmissão (`IsTransmittingProximity`, `IsTransmittingRadio`), os estados de recepção (`IsReceivingProximity`, `IsReceivingRadio`), o estado do visor (`HelmetVisorDown`), o canal ativo e a zona atual.
* **Pronto para integração de hardware:** para LEDs Arduino, indicadores de cockpit e outros hardwares personalizados.

### 17. Simulação da densidade da atmosfera planetária
* **Escala do alcance:** os alcances de proximidade são ajustados pela densidade da atmosfera planetária (ex.: atenuação 3.5x mais rápida em Cellin, 0.75x mais lenta em Crusader), com base no nome da zona.
* **Abafamento em gás rarefeito:** ao ar livre em luas de atmosfera rarefeita, as vozes são abafadas com um filtro passa-baixa (ex.: 800 Hz em Cellin).
* **Exceção em interiores pressurizados:** não se aplica dentro de cabines de naves, instalações e estações. Desativado por padrão.

### 18. Gravador de voz pós-operação e portal AAR
* **Contêiner Ogg/Opus sem sobrecarga:** salva os pacotes Opus diretamente em arquivos `.ogg` reproduzíveis no navegador, sem transcodificação no servidor.
* **Gravação definida pelo administrador:** grava apenas os alvos de proximidade, canal de rádio ou perfil ativados no portal de administração (requer `XURUVOIP_ENABLE_AAR_RECORDING=1`).
* **Linha do tempo de atividade em Canvas:** mostra os períodos de transmissão em uma linha do tempo; os administradores podem reproduzir ou excluir os clipes.

### 19. Sistema de chamadas (hailing) entre naves
* **Chamadas privadas:** chamadas privadas diretas entre jogadores a menos de 5.000 m (mesmo shard, mesma zona ou mesmo referencial de planeta/sistema).
* **Transmissão mãos-livres na chamada:** a voz é enviada automaticamente durante as chamadas, sem push-to-talk.
* **Sons de discagem:** tom de discagem, toque, conexão e desconexão sintetizados.

### 20. Legendas com tradução em tempo real no HUD do visor
* **Tradutor dinâmico de frases:** traduz frases militares/de voo comuns das vozes recebidas entre 7 idiomas.
* **Prefixo nas legendas do HUD:** exibe o texto traduzido no HUD com o prefixo `[FROM -> TO]`.
* **Carregamento do Whisper sob demanda:** baixa o modelo Whisper em segundo plano se necessário.

### 21. Áudio espacial binaural HRTF
* **Simulação física do ouvido:** simula a sombra acústica da cabeça com ITD (diferença de tempo interaural) e atenuação passa-baixa ILD (diferença de nível interaural).
* **Compatibilidade estéreo:** pistas de áudio 3D em fones de ouvido estéreo comuns.

### 22. Espectrograma 3D no HUD do visor
* **Overlay de telemetria FFT:** calcula em tempo real FFTs de 64 pontos sobre as vozes recebidas.
* **Visualização dinâmica no HUD:** mostra 8 bandas espectrais ao lado dos interlocutores ativos no HUD.

### 23. Controles de nave por voz
* **Tradução de voz para tecla:** compara os comandos de voz (ex.: "open doors") com dicionários em 7 idiomas.
* **Pressionamentos de tecla diretos:** simula pressionamentos com a API Win32 `keybd_event` (mantidos por 50 ms, com modificadores), usando as teclas definidas na aba **Atalhos**.

### 24. Reprodução 3D AAR no servidor
* **Registro de coordenadas:** durante a gravação, o servidor registra a cada 500 ms as coordenadas e zonas dos jogadores em um arquivo `<session_id>_positions.jsonl`.
* **Reprodução 3D WebGL sincronizada:** mostra a trajetória 3D e os pulsos de fala em uma visualização interativa Three.js, sincronizada com o áudio gravado.

### 25. Visualizador do histórico de legendas de voz no aplicativo
* **Aba de legendas:** o console da janela principal tem uma aba **LEGENDAS DE VOZ** ao lado do console do sistema.
* **Histórico de legendas:** lista até 30 legendas e comandos de voz anteriores com horário e remetente.

### 26. Assistente de calibração de comandos de voz Whisper
* **Simulação suspensa:** durante a calibração, os pressionamentos simulados e as ações do cliente ficam bloqueados, para que os comandos possam ser testados com segurança.
* **Correspondências em tempo real:** exibe na janela de configurações o texto transcrito, a pontuação de confiança e o comando reconhecido.

### 27. Modo sussurro (comunicação furtiva) com limite de proximidade de 10 m
* **Alcance de proximidade de 10 m:** limita o alcance de proximidade a **10.0 m** tanto no cliente quanto no servidor.
* **DSP otimizado para sussurro:** coloca o VAD no modo de alta qualidade, aumenta o ganho de captura em **+6 dB (2.0x)** e aplica um **filtro passa-alta de 400 Hz**.
* **Alternância:** atalho global **Alt + W** (configurável), as configurações, o Companion App ou o Stream Deck; o log de eventos confirma a mudança.

### 28. Captura de tela do jogo por comando de voz
* **Comando de captura mãos-livres:** reconhece comandos de captura localizados (ex.: em inglês `"take screenshot"`, em francês `"capturer ecran"`).
* **Captura do cliente ativo:** captura a janela do Star Citizen com GDI+ `CopyFromScreen`.
* **Salvamento e flash no HUD:** salva arquivos PNG (`sc_screenshot_*.png`) em `Imagens\XuruVOIP` (pasta alternativa `%LOCALAPPDATA%\XuruVoip\Screenshots`) e pisca uma borda verde no overlay HUD.

### 29. Indicador de clipping do microfone no HUD do visor
* **Verificação de ganho excessivo em tempo real:** examina as amostras capturadas antes do corte.
* **Retenção de 800 ms:** permanece ativo por 800 ms depois que uma amostra atinge os limites de 16 bits.
* **Alerta no overlay HUD:** mostra uma borda vermelha ao redor do overlay HUD enquanto ativo (e `CLIP!` na tecla de comando de voz do Stream Deck).

### 30. Squelch de rádio e gerador de tons personalizado
* **Perfis de bipe:** perfis de bipe de rádio Military, Industrial, Alien, Vintage e Custom.
* **Parâmetros sintetizados:** controles deslizantes para frequência do tom, duração do tom e duração do squelch, além de um designer de bipes personalizado (forma de onda, varredura de frequência, ataque/decaimento).

### 31. Modo de diagnóstico com retorno de voz local
* **Modo de teste de latência:** envia o áudio processado do seu microfone de volta aos seus fones de ouvido.
* **Atraso de 200 ms:** reproduz com um atraso de 200 ms para simular a latência de rede e evitar microfonia.

### 32. Tema OLED de alto contraste do Companion App
* **Modo preto absoluto:** muda o painel do Companion para um tema preto chapado (`#000000`).
* **Memória do tema:** salva a escolha no `localStorage` do navegador.

### 33. DSP de noise gate
* **Corte por limite RMS:** silencia os quadros de áudio capturados abaixo de um limite configurável (padrão -45 dB) antes da transmissão.

### 34. Modo de trava do push-to-talk (PTT)
* **Transmissão de voz alternada:** um toque na tecla PTT abre a transmissão até que a mesma tecla seja pressionada novamente.

### 35. Relay de acessibilidade de texto para fala (TTS)
* **Sintetizador de voz local:** lê em voz alta, localmente, as legendas e os avisos de chamada com a síntese de voz do Windows.
* **Chat do jogo:** não está mais disponível desde o Star Citizen 4.10 (as mensagens de chat não são gravadas no Game.log).

### 36. Executor de sequências de macros de voz
* **Editor visual de macros:** uma aba de configurações para criar macros, gravar teclas simuladas, reordenar as etapas e definir os atrasos de cada etapa. Duas macros incluídas: "prepare for landing" e "prepare for combat".

### 37. Perfis de toque de chamada por fabricante
* **Ambientes sonoros corporativos:** toques de chamada sintetizados no estilo de Aegis, Anvil, Drake, Origin e RSI.

### 38. Assistente interativo de calibração de áudio
* **Teste de microfone de 5 segundos:** em **Dispositivos e Níveis**, **Testar microfone (5 s)** grava o seu microfone (com ganho e noise gate aplicados, nada é transmitido) e reproduz localmente com o seu modulador de voz, como proximidade, rádio ou anúncio. Requer conexão com o servidor.

### 39. Gráfico de rede do Companion App
* **Diagnóstico de rede:** traça a latência, o jitter, a perda de pacotes e uma intensidade de sinal estimada do último diagnóstico, com um botão para iniciar um novo.

### 40. Motor de palavra de ativação por voz
* **Ativação mãos-livres:** executa um comando de voz quando a sua fala transcrita começa com uma palavra de ativação (`aegis`, `computer`, `ordinateur` ou `computadora`).

---

## 🛠️ Instalação do cliente

Requisitos: Windows 10 ou 11 (x64). O [Guia do cliente](../doc/client_guide.md#-installing-the-client) detalha as etapas, incluindo como desbloquear os arquivos não assinados.

* **winget (somente versões finais):** `winget install XuruDragon.XuruVOIPClient`
* **Instalador MSI:** `XuruVoipClient-win-x64.msi` na [página de versões][releases].
* **ZIP portátil:** `XuruVoipClient-win-x64.zip` na [página de versões][releases].
* **A partir do código-fonte:** instale o SDK do .NET 9 e execute `dotnet run` na pasta `client`.

As versões de pré-lançamento (por exemplo, 1.0.0-RC2) estão disponíveis apenas em MSI e ZIP. Cada versão inclui um arquivo `SHA256SUMS` e um atestado de procedência do build.

Após a instalação, abra **Configurações**: a [visão geral da janela de configurações](../doc/client_guide.md#️-settings-window-overview) lista as dez abas e [Rastreamento de posição](../doc/client_guide.md#-position-tracking-star-citizen-410) explica a configuração de OCR necessária no Star Citizen 4.10.

---

## 🖥️ Servidor XuruVoip (Go)

O servidor coordena as posições dos jogadores, autentica os jogadores e roteia os pacotes de áudio conforme a distância, os shards, as zonas e os canais de rádio.

### Principais recursos

* **Controle de proximidade no servidor:** retransmite o áudio de proximidade apenas para jogadores dentro do alcance (50 m, ou 10 m no modo sussurro) no mesmo shard e na mesma zona ou referencial de planeta/sistema.
* **Configuração espacial:** `XURUVOIP_SPATIAL_AUDIO` define se as posições dos interlocutores ou apenas as distâncias são enviadas aos clientes.
* **Roteamento de rádio multicanal:** os jogadores ouvem vários canais de rádio enquanto transmitem no seu canal ativo.
* **Sistema de perfis de áudio:** atribui perfis de áudio aos jogadores.
* **Persistência SQLite:** armazena contas, canais, perfis e banimentos entre reinicializações.
* **Segurança contra burla:** banimentos por nome de usuário, IP e impressão digital de hardware (HWID/MachineGuid).
* **Portal web de administração:** portal HTTPS com painel ao vivo, logs, gerenciamento de canais/perfis, banimentos, um mapa de radar 2D e as gravações AAR.
* **Rotação de logs na inicialização:** renomeia `xuruvoip.log` para `xuruvoip.YYYY-MM-DD.log` na inicialização quando ele contém entradas de um dia anterior, mantendo os 5 arquivos mais recentes.

### Início rápido

1. Baixe `xuruvoip-server-windows-x64.exe` ou `xuruvoip-server-linux-x64` na [página de versões][releases] (verifique com `SHA256SUMS`).
2. Execute-o uma vez: ele cria o arquivo de configurações `.env`, o banco de dados e um certificado TLS autoassinado, e exibe a conta de administrador principal e a impressão digital do certificado.
3. Abra as portas: TCP `8888` (posições e portal de administração), UDP `8888` (diagnóstico de rede) e UDP `8889` (áudio).
4. Informe aos jogadores o seu endereço, a porta e a senha do servidor (`XURUVOIP_SERVER_PASSWORD` no `.env`, a menos que o servidor seja público).
5. Abra o portal de administração em `https://<server>:8888/admin`.

O [Guia de configuração do servidor](../doc/server_guide.md) aborda:
* [A execução como serviço Linux (systemd)](../doc/server_guide.md#running-as-a-linux-service-systemd) com a unidade reforçada `server/xuruvoip.service` (usuário dedicado `xuruvoip`, dados em `/var/lib/xuruvoip`), e [como serviço Windows (NSSM)](../doc/server_guide.md#running-as-a-windows-service-nssm).
* [O arquivo de configurações `.env`](../doc/server_guide.md#️-step-2-customizing-settings-the-env-file) com cada chave e seu valor padrão.
* A configuração da [ponte de voz do Discord](../doc/server_guide.md#️-step-3-setting-up-the-discord-voice-bridge).
* [A compilação a partir do código-fonte](../doc/server_guide.md#building-from-source) (Go 1.26).

As versões seguem a tag Git (`vX.Y.Z` ou `vX.Y.Z-PRE`, [Versionamento Semântico][semver]).

---

## 📱 Companion App e integração com o Stream Deck

O XuruVOIP inclui um serviço web Companion App integrado e um plugin oficial do Stream Deck para monitorar e acionar ações de voz a partir de dispositivos secundários ou teclas físicas.

### 1. Companion App
1. No cliente, abra **Configurações** > **Integrações** e marque **Habilitar servidor HTTP Companion** (porta padrão `8891`). Opcionalmente, marque **Habilitar mapa tático do copiloto (MFD)** para a aba do mapa.
2. No mesmo PC, abra `http://localhost:8891`.
3. Para um celular ou tablet, marque **Permitir acesso pela rede local (celular)**, clique em **Mostrar QR** e escaneie o QR code. Ele contém o token de acesso que os dispositivos da rede precisam apresentar.

Veja [Usando o Companion App](../doc/client_guide.md#-using-the-companion-app) para as abas do painel.

### 2. Plugin do Stream Deck
1. Baixe `com.xurudragon.xuruvoip.streamDeckPlugin` na [página de versões][releases] e clique duas vezes nele (software Stream Deck 7.4 ou posterior).
2. Habilite o servidor HTTP Companion no cliente (etapa 1 acima). O plugin roda no mesmo PC e não precisa de token.
3. Arraste ações da categoria **XuruVOIP** para as suas teclas e, se você a alterou, defina a **Companion Port** no Property Inspector.

Os perfis prontos para Mini, Classic, XL, + e + XL são publicados como `XuruVOIP_<device>_<layout>.streamDeckProfile`. O [Guia do plugin do Stream Deck](../doc/streamdeck_guide.md) lista as 32 ações e os layouts dos perfis.

---

## 👥 Créditos

Desenvolvido por **[@XuruDragon](https://github.com/XuruDragon)**.

[^ocr]: Reconhecimento óptico de caracteres: leitura de texto a partir de uma imagem, aqui uma captura da tela do jogo.
[^dpapi]: Data Protection API: um serviço do Windows que criptografa dados com uma chave vinculada à conta de usuário do Windows.
[^tofu]: Confiança no primeiro uso (Trust on first use): o primeiro certificado visto para um servidor é considerado confiável e fixado; qualquer mudança posterior é tratada como uma possível interceptação.

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
[semver]: https://semver.org/
