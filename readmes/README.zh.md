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
  <b>翻译:</b><br/>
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

XuruVoip 是一款专为 **Star Citizen** 设计的安全、空间化的 **3D 语音通信 (VoIP) 套件**。它由一个 Go 服务器、一个内置 Companion App（本地 Web 界面）的 Windows (WPF) 客户端，以及一个 Elgato Stream Deck 插件组成。

### 🎯 项目目标
XuruVoip 的目标是为 Star Citizen 的游戏活动、角色扮演组织和战术小队提供**前所未有的音频沉浸感和操作便利性**。客户端从屏幕上游戏的调试叠加层读取您的位置 (OCR[^ocr])，并通过 `Game.log` 确认您的会话、头盔和量子旅行事件。随后，XuruVoip 在 3D 空间中塑造玩家的声音，模拟行星大气和真空环境，并自动路由舰船通信和战术通信。

---

### 🗺️ 导航目录

| 章节 | 描述 |
| :--- | :--- |
| [📖 详细功能指南](../doc/functionnalities.md) | 对已实现的 40 项功能的技术说明和用户说明。 |
| [📖 非技术用户指南](#-非技术用户指南) | 客户端、服务器和 Stream Deck 的分步指南，以及协议参考。 |
| [🔄 兼容性与升级](#-兼容性与从-100-rc1-升级) | 从 1.0.0-RC1 升级时的变化。 |
| [📸 屏幕截图和用户界面](#-屏幕截图和用户界面) | 客户端界面、管理门户和设置。 |
| [🗂️ 项目结构](#️-项目结构) | 仓库布局和文件夹说明。 |
| [⚙️ 系统架构](#️-系统架构) | 客户端、服务器和外部设备之间如何通信。 |
| [💡 核心功能概述](#-核心功能概述) | 40 项空间音频、无线电和集成功能的概要。 |
| [🛠️ 安装客户端](#️-安装客户端) | 通过 winget、MSI 和便携版 ZIP 安装。 |
| [🖥️ XuruVoip 服务器 (Go)](#️-xuruvoip-服务器-go) | 服务器快速入门、端口以及托管指南链接。 |
| [📱 Companion App 与 Stream Deck](#-companion-app-与-stream-deck-集成) | 手机仪表板和 Stream Deck 插件。 |

---

## 📖 非技术用户指南

如果您没有计算机专业背景，以下指南会一步一步地说明所有内容：

* 📖 **[详细功能指南](../doc/functionnalities.md)**：每项功能的工作原理、使用方法及其用途。
* 🎮 **[客户端用户指南](../doc/client_guide.md)**：安装客户端、Star Citizen 4.10 上的位置跟踪、音频设备、按键通话、设置选项卡、Companion App 以及故障排除。
* 🖥️ **[服务器配置指南](../doc/server_guide.md)**：托管服务器、防火墙端口、Linux 和 Windows 服务、`.env` 设置文件、Discord 语音桥以及管理门户。
* 🎛️ **[Stream Deck 插件指南](../doc/streamdeck_guide.md)**：安装插件、32 个操作以及现成的配置文件。
* 🔌 **[网络协议](../doc/protocol.md)**：客户端与服务器之间的传输格式（位置 WebSocket、UDP 音频数据包、版本协商、证书信任）以及本地 Companion API。

---

## 🔄 兼容性与从 1.0.0-RC1 升级

1.0.0-RC2 及更高版本使用 **网络协议 v2**，与 1.0.0-RC1 不兼容：

* **请同时更新服务器、所有客户端和 Stream Deck 插件。** 服务器会拒绝使用其他协议版本的客户端 (`unsupported_version`)，当服务器版本较旧时，客户端会报告 `server_outdated`。较新的客户端会拒绝 RC1 版的 Stream Deck 插件。
* **预发布版本不在 winget 上提供。** 请从 [发布页面][releases] 安装 1.0.0-RC2 及其他预发布版本（MSI 或 ZIP）。
* **客户端设置会自动迁移：** 密码和 Companion 令牌使用 Windows DPAPI[^dpapi] 加密，位置来源会一次性切换为 OCR（Star Citizen 4.10 不再将坐标写入 `Game.log`），手机需要重新启用局域网访问并扫描新的二维码。
* **服务器数据会保留**（`.env`、数据库、证书、录音）。Linux 服务现在以专用用户身份运行，数据位于 `/var/lib/xuruvoip`，音频使用 UDP `8889`（不再使用 TCP `8889`）。
* **玩家名称** 必须为 3 到 32 个字符，只能包含字母、数字、`_` 和 `-`。

详情：[客户端指南](../doc/client_guide.md#-compatibility-and-upgrading-from-100-rc1)、[服务器指南](../doc/server_guide.md#-compatibility-and-upgrading-from-100-rc1)、[Stream Deck 指南](../doc/streamdeck_guide.md#-compatibility-and-upgrading-from-100-rc1)。

---

## 📸 屏幕截图和用户界面

客户端截图是在较早的版本上拍摄的：当前的设置窗口有十个选项卡（参见 [客户端指南](../doc/client_guide.md#️-settings-window-overview)），并且默认使用 OCR 位置来源。

<details>
<summary>📸 点击查看截图</summary>

### 1. 客户端主窗口
![客户端主窗口](../screenshots/main.png)

### 2. 音频设置选项卡（3D 空间音频控制）
![音频设置选项卡](../screenshots/audio.png)

### 3. 常规设置选项卡（语言和 Game.log 选择）
![常规设置选项卡](../screenshots/general.png)

### 4. 连接设置选项卡
![连接设置选项卡](../screenshots/connection.png)

### 5. 热键设置选项卡
![热键设置选项卡](../screenshots/hotkeys.png)

### 6. 覆盖层设置选项卡（Vulkan 和 DirectX HUD）
![覆盖层设置选项卡](../screenshots/overlay.png)

### 7. OCR 设置选项卡（位置来源；图中选择的是仅适用于 Star Citizen 4.9 及更早版本的 Game.log 读取器）
![OCR 设置选项卡](../screenshots/ocr.png)

### 8. 管理门户登录页面
![管理门户登录页面](../screenshots/admin_login.png)

### 9. 管理门户仪表板
![管理门户仪表板](../screenshots/admin_dashboard.png)

### 10. 管理门户玩家列表
![管理门户玩家列表](../screenshots/admin_players_list.png)

### 11. 管理门户管理员列表
![管理门户管理员列表](../screenshots/admin_admin_list.png)

### 12. 管理门户封禁列表
![管理门户封禁列表](../screenshots/admin_ban_list.png)

</details>

---

## 🗂️ 项目结构

- **/server**：Go 服务器。`voip/core`（状态、邻近规则、配置、安全）、`voip/position`（用于位置的安全 WebSocket）、`voip/audio`（UDP 音频中继、Discord 桥接、录音）、`voip/admin`（管理门户；其位于 `voip/admin/web` 的页面通过 `go:embed` 嵌入）。`xuruvoip.service` 是经过加固的 systemd 单元。
- **/client**：Windows WPF 客户端 (.NET 9)。`Composition/AppComposition.cs` 是构建服务和控制器的组合根；`Controllers/` 包含位置跟踪、热键、呼叫、无线电和远程玩家状态；`Services/` 包含音频、OCR、网络、Companion 服务器及其他服务；`Resources/Companion/dashboard.html` 是嵌入在可执行文件中的 Companion 仪表板。
- **/streamdeck**：Stream Deck 插件 (TypeScript) 和配置文件生成器。
- **/doc**：用户指南和协议参考。

---

## ⚙️ 系统架构

客户端通过安全 WebSocket 发送位置，通过 UDP 发送语音。Stream Deck 插件和手机仪表板只与客户端的本地 HTTP 服务器通信。

```mermaid
graph TB
    subgraph GAME ["Star Citizen（同一台 PC）"]
        OVL["调试叠加层 r_DisplayInfo"]
        LOG["Game.log"]
    end

    subgraph CLIENT ["XuruVoip WPF 客户端"]
        direction TB
        subgraph POS ["位置跟踪"]
            OCR["Tesseract OCR，多轮识别"]
            GLC["Game.log 确认：分片、离开游戏、头盔、量子到达"]
            QT["量子旅行检测器"]
            PTC["位置跟踪控制器"]
        end
        subgraph CAP ["采集"]
            MIC["麦克风"] --> VAD["PTT 或带拖尾的 WebRTC VAD"]
            VAD --> FX["噪声门、变声器、头盔和耳语滤波器"]
            FX --> ENC["Opus 编码器"]
        end
        subgraph PLAY ["播放"]
            JB["抖动缓冲区和 Opus 解码器"] --> DSP["无线电、遮挡、混响、PA 和对讲效果"]
            DSP --> SPA["3D 声像或 HRTF，距离衰减"]
            SPA --> MIX["混音器和限幅器"]
            MIX --> OUT["输出设备"]
        end
        HUD["HUD 覆盖层：雷达、字幕、Whisper 语音转文字"]
        COMP["Companion HTTP 服务器，127.0.0.1:8891"]
        TEL["UDP 遥测，127.0.0.1:8895"]
        WS["位置 WebSocket 客户端"]
        UDP["音频 UDP 客户端"]
    end

    subgraph SERVER ["XuruVoip Go 服务器"]
        HUB["位置中心：认证、邻近规则、呼叫、对讲"]
        AUD["UDP 音频中继"]
        DB["SQLite 数据库"]
        ADM["管理门户 /admin"]
        DBR["Discord 语音桥"]
    end

    OVL -->|"屏幕捕获"| OCR
    LOG -->|"日志跟踪"| GLC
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
    DISC["Discord 语音频道"] <--> DBR
    SD["Stream Deck 插件"] -->|"每秒一次 HTTP 轮询"| COMP
    PHONE["手机浏览器"] -->|"带访问令牌的 HTTP，需手动启用"| COMP
    BROWSER["管理员浏览器"] -->|"HTTPS, TCP 8888"| ADM
    TEL --> SIM["模拟座舱硬件"]
```

* **位置来源：** 在 Star Citizen 4.10 上，对 `r_DisplayInfo` 叠加层进行 OCR 是唯一的位置来源。`Game.log` 用于确认会话（分片、离开游戏世界），并提供头盔和量子到达事件；Game.log 位置读取器仅适用于 Star Citizen 4.9 及更早版本。
* **邻近规则：** 服务器会比较位于同一分片、同一区域或同一行星/星系坐标系中的玩家（[协议参考](../doc/protocol.md#proximity-rule)）。雷达、Companion 地图和呼叫目标使用相同的规则。
* **客户端内部结构：** `AppComposition` 通过构造函数注入创建所有服务和控制器；主视图模型保存 UI 状态，并将处理委托给各个控制器。

---

## 💡 核心功能概述

[详细功能指南](../doc/functionnalities.md) 介绍了每项功能；[客户端指南](../doc/client_guide.md) 说明了在哪里启用它们。

### 1. 实时 3D 空间音频
* **动态立体声声像：** 将远程说话者的坐标投影到聆听者的前方 (Forward) 和右方 (Right) 方向向量上，使用恒定功率公式计算左右声像。
* **前后歧义消除：** 如果说话者位于聆听者身后，音量会衰减 25%。
* **距离衰减：** 邻近语音随距离线性减弱（在 50 米处降为零，耳语模式下为 10 米）。
* **区域层级与分片：** 位于同一行星或星系相邻区域的玩家会在该共同坐标系中进行比较；位于不同游戏服务器分片上的玩家永远不会处于邻近范围。

### 2. 位置感知声学与舰船/地堡遮挡
* **甲板和墙壁遮挡：** 如果玩家位于不同的甲板（例如 Carrack、Hercules）或房间（例如地堡），会应用低通滤波（截止频率 300Hz 到 900Hz）和音量衰减。
* **环境混响：** 根据区域名称中的关键词，为 **洞穴**、**地堡** 和 **机库** 应用混响设置。

### 3. 头盔与 EVA 大气模拟
* **EVA 静音：** 对于所在区域被检测为开放太空的玩家，服务器会停止中继其邻近语音，迫使玩家使用无线电频道。
* **面罩呼吸音叠加：** 模拟面罩放下时的气压：在麦克风信号中加入低频呼吸声和双频（50Hz + 100Hz）宇航服风扇嗡嗡声。
* **面罩自动同步：** 读取 `Game.log` 中的头盔相关行（Star Citizen 4.10 仍会写入）以检测头盔的佩戴或摘下。常规设置中的 **自动检测** 按钮可以找到您的 Star Citizen `Game.log`（依次查找 LIVE、PTU 和 EPTU）。

### 4. 科幻变声器与宇航服调制器
* **实时 DSP 滤波器：** 时域变调、镶边、环形调制、软 tanh 饱和以及比特粉碎。
* **氛围预设：** 预设语音配置 **Alien**、**Cyborg**、**Robotic** 或 **Pitch Shift**（0.5x 到 2.0x）。
* **自定义调制器滑块：** 微调音高、环形调制频率/混合比、镶边深度/速率/反馈以及比特粉碎设置。

### 5. 沉浸式无线电衰减与提示音
* **带通滤波：** 在无线电频道上或宇航服面罩放下时，通过低/高截止频率模拟无线电滤波器。
* **无线电信号衰减：** 当距离接近无线电范围极限时，频带变窄并混入静电噪声。
* **无线电提示音：** 在无线电频道上发射时播放按下和松开提示音，提供四种配置（Military、Industrial、Alien、Vintage）以及自定义设计器。
* **基于行星距离的无线电延迟：** 模拟信号传播延迟（每公里 $\approx 3.3\text{ ms}$，最多 3000ms）。
* **自定义 PTT 提示音：** 使用 `Resources/` 文件夹中您自己的 WAV/MP3 文件（`radio_key_down` 和 `radio_key_up`）。

### 6. 自动舰船对讲系统
* **载具对讲频道：** 登上载具后，玩家会自动订阅动态的 `Intercom_<ContainerID>` 无线电频道。
* **驾驶员优先压低：** 当驾驶舱或驾驶座上的玩家在对讲频道上发射时，其他邻近音频会被压低 85%。
* **动态对讲衰减：** 对讲频道会随载具状态而衰减（默认禁用，每种子效果都可以单独开关）：
  * **护盾受击：** 静电爆音和噼啪声（2.5 秒）。
  * **临界电力：** 低压嗡嗡声、软削波失真以及更低的音高。
  * **量子旅行：** 梳状滤波器镶边/移相扫频和高频啸叫。
  * *Star Citizen 4.10：当行星或星系坐标系中的 OCR 速度在连续两次捕获中超过 5,000 km/s 时，量子旅行开始；在 Game.log 中出现 `Quantum Drive Arrived` 行时结束（后备条件：速度回落到 1,000 km/s 以下、10 分钟超时、离开游戏世界）。护盾受击和临界电力的日志模式尚未在 Star Citizen 4.10 上验证。*
* **清理冷却时间：** 最后一名玩家离开舰船 5 分钟后，服务器会删除该对讲频道。

### 7. 兼容 Vulkan 的 HUD 覆盖层与 2D 战术雷达
* **Win32 点击穿透覆盖层：** 无边框的 HUD 覆盖层，显示 VoIP 连接、频道和说话状态（Star Citizen 需处于无边框窗口模式）。
* **交互式 HUD 自定义：** 可在设置或 Companion App 中调整主题（Aegis、Anvil、Drake、RSI、Origin）、位置和可见组件（迷你雷达、说话者列表、连接标题栏）。
* **对讲状态指示器：** 对讲效果生效时，显示 `⚡ INTERCOM: STATIC BURST`、`⚡ INTERCOM: POWER LOSS` 或 `⚡ INTERCOM: QUANTUM WAVE`。
* **战术迷你雷达：** 与朝向对齐的雷达，显示您在邻近范围内可以听到的玩家，并在说话者周围显示脉动的圆环。
* **3D 高度指示器：** 当垂直距离达到 2 米或以上时，显示垂直方向箭头和高度差（例如 `Bob (▲ 12m)`）。
* **语音转文字字幕：** 使用离线 Whisper 模型 (`ggml-tiny.bin`) 将接收到的音频转写为 HUD 字幕。

### 8. 免提 PTT 语音命令
* **按住发令：** 按住 **语音命令按键 (PTT)** 时，您的外发语音会被抑制，并录制命令；松开后，使用 Whisper 模型在本地进行转写。
* **支持的命令：** 面罩/头盔、麦克风静音、无线电频道选择、变声器预设、34 种模拟舰船控制、截图和语音宏。完整列表见 [语音命令参考](../doc/functionnalities.md#voice-commands-reference)。
* **多语言关键词匹配：** 英语、法语、德语、西班牙语、葡萄牙语、日语和中文。
* **置信度阈值过滤：** 通过滑块过滤掉低置信度的匹配。
* *默认禁用；启用后会下载离线 Whisper 模型（约 75 MB），并在使用前校验其大小和 SHA-256。*

### 9. Companion App 与 REST API
* **本地 HTTP Web 服务器：** 在可配置的端口上提供仪表板（默认 `8891`，默认禁用），除非启用了局域网访问，否则仅监听 `127.0.0.1`。
* **手机访问：** 需手动启用；局域网中的设备必须出示本次安装的访问令牌，该令牌包含在客户端显示的二维码中。
* **仪表板：** 提供 Controls、HUD、Map 和 Network 选项卡，可通过手机或第二块屏幕切换静音、频道、头盔、变声器等。
* **REST API：** `GET /api/status` 和 `POST /api/action`，每个请求都需带上 `X-XuruVoip-Client` 请求头（[Companion API](../doc/protocol.md#4-companion-api-local-http)）。

### 10. Stream Deck 插件
* **Stream Deck 操作包：** 32 个操作（28 个按键和 4 个 Stream Deck + 旋钮），用于麦克风和音频静音、头盔、无线电频道、PA、呼叫、各类开关以及遥测。
* **动态按键图标：** 插件每秒轮询一次客户端的本地 Companion HTTP API 并更新按键状态；它与客户端运行在同一台 PC 上，无需访问令牌。
* **实时频率标题：** 在按键上显示当前无线电频道的名称。

### 11. Discord 语音桥
* **双向音频中继：** 在一个服务器无线电频道和一个 Discord 语音频道之间中继通信。
* **昵称映射：** 在游戏中以 Discord 服务器昵称显示 Discord 说话者。
* **动态频率跟随：** 可选择跟随指定领队或拥有 Command/Leader 配置的玩家的当前频道。

### 12. 安全、日志轮换与管理画布雷达
* **服务器加固：** 速率限制、登录锁定、玩家数量上限、每个连接的写入队列、崩溃恢复、输入验证，以及 2 小时后过期、并在管理员被删除或修改密码时被撤销的管理会话。
* **可信连接：** 客户端采用 TLS 和首次使用时的证书固定[^tofu]，并在认证前进行版本协商。
* **每日日志轮换：** 启动时对日志进行归档，仅保留最近的 5 个日志。
* **管理仪表板：** 实时 Web 管理面板，带有交互式 2D 雷达地图（缩放、平移、玩家轨迹）。

### 13. G 力与体力消耗语音失真
* **自 Star Citizen 4.10 起不可用：** `Game.log` 不再包含 G 力或耐力数值，因此客户端中的该设置显示为灰色。效果本身仍然保留，并会继续响应 Companion App 和 Stream Deck 旋钮中的手动数值。
* **颤音与变调：** 在高 G 力下，外发音频会被施加颤音（4-10Hz，深度最高 40%），并降低音高（从 1.0 降至 0.85）。
* **粗重呼吸声叠加：** 叠加随体力消耗程度变化的喘息/呼吸噪声。

### 14. 战术无线电中继与多跳中继信标
* **多跳信号路由：** 玩家可以切换“信标模式”，充当无线电中继器。如果两名玩家超出直接无线电范围（超过 1500m），接收方客户端会在活动中继器之间运行 Dijkstra 最短路径算法。
* **按最差一跳衰减质量：** 经过路由的传输（最远 8000m）按其最差的一跳而不是直线距离进行衰减。
* **动态状态：** 中继器状态通过服务器的位置 WebSocket 同步。

### 15. 舰船公共广播 (PA) 系统
* **全舰音频广播：** 向同一载具 (`ContainerID`) 内且位于同一分片的所有船员广播语音通告。
* **PA DSP 与警报提示音：** PA 传输会绕过本地邻近静音和无线电静音，居中播放，以科幻风格的提示音开头，并使用带舰船混响的扩音器滤波器。

### 16. 外部硬件遥测（模拟座舱 UDP 同步）
* **实时 UDP 同步：** 启用后，客户端每 100ms 将其 VoIP 和头盔状态以 JSON 形式广播到 `127.0.0.1:8895`（端口可配置）。
* **遥测数据内容：** 包括发射状态（`IsTransmittingProximity`、`IsTransmittingRadio`）、接收状态（`IsReceivingProximity`、`IsReceivingRadio`）、面罩状态 (`HelmetVisorDown`)、当前频道和当前区域。
* **适配硬件集成：** 适用于 Arduino LED、模拟座舱指示灯和其他自制硬件。

### 17. 行星大气密度模拟
* **音量范围缩放：** 根据区域名称，按行星大气密度缩放邻近范围（例如在 Cellin 上衰减快 3.5 倍，在 Crusader 上衰减为 0.75 倍而更慢）。
* **稀薄气体闷音：** 在大气稀薄的卫星户外，声音会通过低通滤波器变得沉闷（例如在 Cellin 上为 800Hz）。
* **加压室内不生效：** 在舰船舱室、设施和空间站内部不生效。默认禁用。

### 18. 行动后语音记录器与 AAR 门户
* **零开销 Ogg/Opus 容器：** 将 Opus 数据包直接保存为可在浏览器中播放的 `.ogg` 文件，无需服务器端转码。
* **由管理员指定的录音：** 仅录制在管理门户中启用的邻近、无线电频道或配置目标（需要 `XURUVOIP_ENABLE_AAR_RECORDING=1`）。
* **画布活动时间线：** 在时间线上显示发射时段；管理员可以回放或删除片段。

### 19. 舰船间呼叫与通话系统
* **私人通话：** 5,000m 范围内（同一分片、同一区域或同一行星/星系坐标系）玩家之间的直接私人通话。
* **免提通话传输：** 通话期间语音会自动发送，无需按键通话。
* **拨号提示音：** 合成的拨号音、振铃音、接通音和挂断音。

### 20. 面罩 HUD 实时翻译字幕
* **动态短语翻译：** 在 7 种语言之间翻译接收语音中常见的军事/飞行短语。
* **HUD 字幕前缀：** 在 HUD 上显示翻译后的文本，并加上 `[FROM -> TO]` 前缀。
* **按需加载 Whisper：** 需要时在后台下载 Whisper 模型。

### 21. 双耳 HRTF 空间音频
* **物理耳朵模拟：** 使用 ITD（双耳时间差）和 ILD（双耳声级差）低通衰减来模拟头部阴影效应。
* **立体声兼容：** 通过普通立体声耳机获得 3D 音频定位感。

### 22. 面罩 HUD 3D 频谱图
* **FFT 遥测叠加：** 对接收的语音实时计算 64 点 FFT。
* **动态 HUD 可视化：** 在 HUD 上活动说话者旁显示 8 个频段。

### 23. 语音控制舰船操作
* **语音到按键的转换：** 将语音命令（例如“open doors”）与 7 种语言的词典进行匹配。
* **直接按键：** 使用 **热键** 选项卡中设置的按键，通过 Win32 `keybd_event` API 模拟按键（按住 50ms，支持修饰键）。

### 24. 服务器端 AAR 3D 回放
* **坐标记录：** 录音期间，服务器每 500ms 将玩家坐标和区域记录到 `<session_id>_positions.jsonl` 文件中。
* **同步的 WebGL 3D 重放：** 在交互式 Three.js 视图中显示 3D 路径和说话脉冲，并与录制的音频同步。

### 25. 应用内语音字幕日志查看器
* **字幕选项卡：** 主窗口控制台中，系统控制台旁边有一个 **语音字幕** 选项卡。
* **字幕历史：** 列出最多 30 条过去的字幕和语音命令，附带时间戳和发送者。

### 26. Whisper 语音命令校准向导
* **抑制模拟：** 校准运行期间，模拟按键和客户端操作会被阻止，因此可以安全地测试命令。
* **实时匹配：** 在设置窗口中显示转写文本、置信度分数和匹配到的命令。

### 27. 10m 邻近限制的耳语模式（隐秘通信）
* **10m 邻近范围：** 在客户端和服务器上将邻近范围限制为 **10.0m**。
* **优化的耳语 DSP：** 将 VAD 切换到高质量模式，将采集增益提高 **+6dB (2.0x)**，并应用 **400Hz 高通滤波器**。
* **切换：** 可通过全局热键 **Alt + W**（可配置）、设置、Companion App 或 Stream Deck 切换；事件日志会确认更改。

### 28. 语音触发的游戏内截图
* **免提截图命令：** 识别各语言的截图命令（例如英语 `"take screenshot"`、法语 `"capturer ecran"`）。
* **活动客户端捕获：** 使用 GDI+ `CopyFromScreen` 捕获 Star Citizen 窗口。
* **保存与 HUD 闪烁：** 将 PNG 文件 (`sc_screenshot_*.png`) 保存到 `图片\XuruVOIP`（备用位置为 `%LOCALAPPDATA%\XuruVoip\Screenshots`），并在 HUD 覆盖层上闪烁绿色边框。

### 29. 面罩 HUD 麦克风削波指示器
* **实时过载检查：** 在钳位之前检查采集到的样本。
* **保持 800ms：** 当样本达到 16 位极限后，保持激活 800ms。
* **HUD 覆盖层警报：** 激活期间在 HUD 覆盖层周围显示红色边框（并在 Stream Deck 的语音命令按键上显示 `CLIP!`）。

### 30. 自定义无线电静噪与音调发生器
* **提示音配置：** Military、Industrial、Alien、Vintage 和 Custom 无线电提示音配置。
* **合成参数：** 用于音调频率、音调时长和静噪时长的滑块，以及自定义提示音设计器（波形、频率扫描、起音/衰减）。

### 31. 本地语音回环诊断模式
* **延迟测试模式：** 将处理后的麦克风音频回送到您的耳机。
* **200ms 延迟：** 以 200ms 延迟回放，以模拟网络延迟并避免啸叫。

### 32. Companion App OLED 高对比度主题
* **纯黑模式：** 将 Companion 仪表板切换为纯黑扁平主题 (`#000000`)。
* **主题状态记忆：** 将选择保存在浏览器的 `localStorage` 中。

### 33. 噪声门 DSP
* **RMS 阈值门限：** 在发射前将低于可配置阈值（默认 -45 dB）的采集音频帧静音。

### 34. 按键通话 (PTT) 锁定模式
* **切换语音发射：** 按一下 PTT 键即开始发射，直到再次按下同一按键为止。

### 35. 文字转语音 (TTS) 无障碍中继
* **本地语音合成：** 使用 Windows 语音合成在本地朗读字幕和通话通知。
* **游戏聊天：** 自 Star Citizen 4.10 起不再可用（聊天消息不再写入 Game.log）。

### 36. 语音宏序列执行器
* **可视化宏构建器：** 一个设置选项卡，用于创建宏、录制模拟按键、调整步骤顺序以及设置步骤延迟。内置两个宏：“prepare for landing”和“prepare for combat”。

### 37. 制造商专属呼叫铃声配置
* **企业风格音效：** 以 Aegis、Anvil、Drake、Origin 和 RSI 风格合成的呼叫铃声。

### 38. 交互式音频校准向导
* **5 秒麦克风测试：** 在 **设备与音量** 中，**测试麦克风 (5 秒)** 会录制您的麦克风（应用增益和噪声门，不发送任何内容），并通过变声器在本地回放（可选近距离、无线电或广播）。需要连接服务器。

### 39. Companion App 网络图表
* **网络诊断：** 绘制最近一次诊断得到的延迟、抖动、丢包率和估算的信号强度，并提供开始新一次诊断的按钮。

### 40. 语音唤醒词引擎
* **免提激活：** 当您转写后的语音以唤醒词（`aegis`、`computer`、`ordinateur` 或 `computadora`）开头时，执行相应的语音命令。

---

## 🛠️ 安装客户端

系统要求：Windows 10 或 11 (x64)。[客户端指南](../doc/client_guide.md#-installing-the-client) 提供了详细步骤，包括如何解除对未签名文件的阻止。

* **winget（仅限正式版本）：** `winget install XuruDragon.XuruVOIPClient`
* **MSI 安装程序：** 从 [发布页面][releases] 获取 `XuruVoipClient-win-x64.msi`。
* **便携版 ZIP：** 从 [发布页面][releases] 获取 `XuruVoipClient-win-x64.zip`。
* **从源代码运行：** 安装 .NET 9 SDK，然后在 `client` 文件夹中运行 `dotnet run`。

预发布版本（例如 1.0.0-RC2）仅以 MSI 和 ZIP 形式提供。每个版本都附带 `SHA256SUMS` 文件和构建来源证明 (build provenance attestation)。

安装完成后，打开 **设置**：[设置窗口概览](../doc/client_guide.md#️-settings-window-overview) 列出了十个选项卡，[位置跟踪](../doc/client_guide.md#-position-tracking-star-citizen-410) 说明了 Star Citizen 4.10 所需的 OCR 设置。

---

## 🖥️ XuruVoip 服务器 (Go)

服务器负责协调玩家位置、对玩家进行认证，并根据距离、分片、区域和无线电频道路由音频数据包。

### 主要功能

* **服务器端邻近控制：** 仅将邻近音频中继给范围内（50m，耳语模式下为 10m）、位于同一分片且处于同一区域或同一行星/星系坐标系的玩家。
* **空间配置：** `XURUVOIP_SPATIAL_AUDIO` 决定向客户端发送说话者位置还是仅发送距离。
* **多频道无线电路由：** 玩家可以收听多个无线电频道，同时在当前频道上发射。
* **音频配置系统：** 为玩家分配音频配置。
* **SQLite 持久化：** 在重启后保留账户、频道、配置和封禁记录。
* **防绕过安全机制：** 按用户名、IP 和硬件指纹 (HWID/MachineGuid) 封禁。
* **Web 管理门户：** HTTPS 门户，提供实时仪表板、日志、频道/配置管理、封禁、2D 雷达地图和 AAR 录音。
* **启动时日志轮换：** 启动时，如果 `xuruvoip.log` 包含前一天的条目，则将其轮换为 `xuruvoip.YYYY-MM-DD.log`，并保留最近的 5 个文件。

### 快速入门

1. 从 [发布页面][releases] 下载 `xuruvoip-server-windows-x64.exe` 或 `xuruvoip-server-linux-x64`（使用 `SHA256SUMS` 进行校验）。
2. 运行一次：它会创建 `.env` 设置文件、数据库和自签名 TLS 证书，并输出主管理员账户和证书指纹。
3. 开放端口：TCP `8888`（位置和管理门户）、UDP `8888`（网络诊断）和 UDP `8889`（音频）。
4. 将您的地址、端口和服务器密码（`.env` 中的 `XURUVOIP_SERVER_PASSWORD`，公开服务器除外）告知玩家。
5. 在 `https://<server>:8888/admin` 打开管理门户。

[服务器配置指南](../doc/server_guide.md) 涵盖以下内容：
* 使用加固单元 `server/xuruvoip.service`（专用 `xuruvoip` 用户，数据位于 `/var/lib/xuruvoip`）[作为 Linux 服务运行 (systemd)](../doc/server_guide.md#running-as-a-linux-service-systemd)，以及 [作为 Windows 服务运行 (NSSM)](../doc/server_guide.md#running-as-a-windows-service-nssm)。
* 列出所有键及其默认值的 [`.env` 设置文件](../doc/server_guide.md#️-step-2-customizing-settings-the-env-file)。
* [Discord 语音桥](../doc/server_guide.md#️-step-3-setting-up-the-discord-voice-bridge) 的设置。
* [从源代码构建](../doc/server_guide.md#building-from-source)（Go 1.26）。

发布版本号遵循 Git 标签（`vX.Y.Z` 或 `vX.Y.Z-PRE`，[语义化版本][semver]）。

---

## 📱 Companion App 与 Stream Deck 集成

XuruVOIP 内置 Companion App Web 服务和官方 Stream Deck 插件，可通过辅助设备或物理按键监控和触发语音操作。

### 1. Companion App
1. 在客户端中打开 **设置** > **外部集成**，勾选 **启用 Companion HTTP 服务器**（默认端口 `8891`）。如需使用地图选项卡，可另外勾选 **启用战术副驾驶地图 (MFD)**。
2. 在同一台 PC 上打开 `http://localhost:8891`。
3. 对于手机或平板电脑，勾选 **允许从局域网访问（手机）**，点击 **显示二维码** 并扫描二维码。二维码中包含网络设备必须出示的访问令牌。

有关仪表板选项卡，请参阅 [使用 Companion App](../doc/client_guide.md#-using-the-companion-app)。

### 2. Stream Deck 插件
1. 从 [发布页面][releases] 下载 `com.xurudragon.xuruvoip.streamDeckPlugin` 并双击安装（需要 Stream Deck 软件 7.4 或更高版本）。
2. 在客户端中启用 Companion HTTP 服务器（见上面的第 1 步）。插件与客户端运行在同一台 PC 上，无需令牌。
3. 将 **XuruVOIP** 类别中的操作拖到按键上；如果更改过端口，请在 Property Inspector 中设置 **Companion Port**。

适用于 Mini、Classic、XL、+ 和 + XL 的现成配置文件以 `XuruVOIP_<device>_<layout>.streamDeckProfile` 的形式发布。[Stream Deck 插件指南](../doc/streamdeck_guide.md) 列出了 32 个操作和配置文件布局。

---

## 👥 致谢

开发者：**[@XuruDragon](https://github.com/XuruDragon)**。

[^ocr]: 光学字符识别 (Optical Character Recognition)：从图像（此处为游戏屏幕截图）中读取文字。
[^dpapi]: Data Protection API：一项 Windows 服务，使用与 Windows 用户账户绑定的密钥加密数据。
[^tofu]: 首次使用时信任 (Trust on first use)：首次看到的服务器证书会被信任并固定；之后的任何变化都会被视为可能的拦截。

[releases]: https://github.com/XuruDragon/XuruVOIP/releases
[semver]: https://semver.org/
