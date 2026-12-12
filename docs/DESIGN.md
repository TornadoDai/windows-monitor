# Windows Monitor (Windows 监视器) 系统架构与规格设计文档

## 1. 产品定位与核心原则

### 1.1 产品定位

**Windows Monitor（Windows 监视器）** 是一款专注 Windows 10 / Windows 11 平台的桌面常驻级全能系统监控与硬件控制软件。产品将系统性能、硬件传感器、进程与网络连接、应用使用行为、外设与系统服务、网络质量探测、深度系统控制、长期时序归档以及智能告警联动集成于统一平台。

### 1.2 核心工程原则

1. **纯监控极致低占用**：用户仅开启核心指标监控与托盘展示时，后台总内存占用控制在约 `20 ~ 35 MB`，CPU 平均占用 `< 0.5%`。
2. **按需进程隔离（Zero-Cost When Off）**：全部 9 个功能采集/控制/服务模块均作为独立子进程按需启动。模块关闭后立即退出对应进程，释放全部内存、句柄、定时器与驱动资源（`0 MB RAM` / `0% CPU`）。
3. **权限分级与零高危注入**：
   - 不注入 Explorer 进程加载 DeskBand DLL（避免任务栏崩溃）。
   - 不对游戏进程执行 DXGI/Vulkan Hook 注入（兼容反作弊系统）。
   - 不引入 WinDivert 等高危内核网络过滤驱动，应用级断网通过系统原生 Windows 防火墙 COM 接口实现。
   - 硬件传感器与风扇控制通过后台提权任务运行，避免日常弹窗干扰。
4. **硬件安全优先**：任何风扇接管均配备双层硬件看门狗，程序正常退出、异常崩溃或核心温度越限时自动恢复主板 BIOS 默认调速或拉满安全转速。
5. **UI 克制与标准化**：严格遵循 Radix UI Colors 色板与 10 条界面设计准则，确保高信息密度下的视觉冷静与低认知负担。

---

## 2. 总体架构与按需进程隔离设计

### 2.1 架构拓扑

系统采用 **核心调度器（Supervisor） + 按需工作进程（On-Demand Workers） + 原生展示壳（WinMon.UI）** 的微内核分离架构：

```mermaid
flowchart TD
    UI["WinMon.UI (原生桌面壳: 仪表盘 / 托盘 / 悬浮窗 / 任务栏条 / 游戏 HUD)"]
    SUP["WinMon.Supervisor (轻量调度宿主 / 生命周期管理 / IPC 路由 / 看门狗)"]
    IPC["IPC 总线 (Named Pipes 控制通道 + Memory-Mapped Ring 实时遥测流)"]

    W1["WinMon.Worker.CorePerf (CPU / 内存 / 磁盘 / 网卡 / 基础 GPU)"]
    W2["WinMon.Worker.Hardware (提权: 温度 / 风扇 / 功耗 / SMART / 风扇曲线)"]
    W3["WinMon.Worker.ProcessNet (进程树 / 端口 / 杀进程 / 防火墙断网 / 内存清理)"]
    W4["WinMon.Worker.Activity (前台窗口时长 / 活跃与空闲状态)"]
    W5["WinMon.Worker.System (电源计划 / USB 与蓝牙 / 服务 / 启动项 / 事件日志)"]
    W6["WinMon.Worker.NetProbe (ICMP Ping / TCP 探测 / Wi-Fi 信号)"]
    W7["WinMon.Worker.Telemetry (SQLite WAL 分级归档 / Prometheus / InfluxDB)"]
    W8["WinMon.Worker.Automation (阈值与复合规则 / 多渠道通知 / 自动联动)"]
    W9["WinMon.Worker.WebMirror (局域网只读 Web 镜像 / Token 鉴权)"]

    UI <--> IPC
    SUP <--> IPC
    SUP -- "按需拉起 / 优雅停止 / 心跳看门狗" --> W1
    SUP -- "按需拉起 / 优雅停止 / 心跳看门狗" --> W2
    SUP -- "按需拉起 / 优雅停止 / 心跳看门狗" --> W3
    SUP -- "按需拉起 / 优雅停止 / 心跳看门狗" --> W4
    SUP -- "按需拉起 / 优雅停止 / 心跳看门狗" --> W5
    SUP -- "按需拉起 / 优雅停止 / 心跳看门狗" --> W6
    SUP -- "按需拉起 / 优雅停止 / 心跳看门狗" --> W7
    SUP -- "按需拉起 / 优雅停止 / 心跳看门狗" --> W8
    SUP -- "按需拉起 / 优雅停止 / 心跳看门狗" --> W9
    W1 --> IPC
    W2 --> IPC
    W3 --> IPC
    W4 --> IPC
    W5 --> IPC
    W6 --> IPC
    W7 --> IPC
    W8 --> IPC
    W9 --> IPC
```

### 2.2 技术栈选型与低占用理由

| 层级 | 技术选型 | 选型依据 |
| :--- | :--- | :--- |
| **运行时与语言** | `C# 12` / `.NET 8` | 原生 P/Invoke 调用 Win32 / COM / NT API 零桥接开销；`WinMon.Contracts` 与轻量 Worker 可编译为 NativeAOT 或裁剪单文件；原生集成 `LibreHardwareMonitorLib`。 |
| **桌面主界面与皮肤** | 原生 `WPF`（`.NET 8`） | 相比 Electron（~200 MB+）或常驻 WebView2（~120 MB+），WPF 共享 .NET 运行时，且主窗口关闭后直接 `Close` 并释放可视化树与缓存，后台仅保留几兆级托盘与小组件开销。 |
| **常驻覆盖层** | 原生 `Win32 Layered Window` + `WPF` / `GDI+` / `Direct2D` | 任务栏嵌入条与游戏 HUD 使用 `WS_EX_TOOLWINDOW \| WS_EX_NOACTIVATE \| WS_EX_LAYERED` 实现零焦点抢占、毫秒级局部重绘。 |
| **本地持久化** | `Microsoft.Data.Sqlite`（WAL 模式） | 零外部数据库进程依赖，单文件存储，配合内存环形缓冲批量刷盘以最小化 SSD 写入。 |
| **局域网 Web 镜像** | 内嵌轻量 `HttpListener` / 精简 `Kestrel` + 原生 HTML/Canvas/SSE | 仅在用户主动启用 `WebMirror` 模块时拉起进程；不携带重型前端打包框架，实现与桌面端一致的 Radix 配色镜像视图。 |

### 2.3 IPC 通信机制

为了兼顾低延迟与极低内存分配，进程间通信拆分为两条通道：

1. **控制与配置通道（Named Pipes）**
   - 管道命名：`WinMon.Control.Supervisor` 及各 Worker 私有通道 `WinMon.Control.{WorkerId}`。
   - 协议格式：长度前缀帧 + `System.Text.Json` 源生成序列化（无反射分配）。
   - 承载内容：模块启停指令、采样频率动态调整、风扇曲线下发、进程终止/防火墙放行/服务启停等控制请求与回执、审计事件上报。
2. **高频遥测快照通道（Memory-Mapped File + Event Signal）**
   - 共享内存：`WinMon.Telemetry.Snapshot`（固定槽位结构体环形区，按 Worker 划分只写偏移区间）。
   - 机制：高频采样指标（如 CPU、内存、网速、温度）直接写入固定结构偏移位并通过 `EventWaitHandle` 通知订阅方（`WinMon.UI`、`Telemetry`、`Automation`、`WebMirror`），实现每秒 1 次刷新几乎零 GC 分配。
   - 列表类不定长快照（进程列表、网络连接、外设列表、日志事件）仅在 UI 处于对应页面、WebMirror 活跃连接存在或 Automation 规则订阅时通过 Named Pipe 按需拉取，避免后台无效序列化开销。

### 2.4 模块按需生命周期与资源预算

`WinMon.Supervisor` 维护模块状态机：`Disabled` -> `Starting` -> `Running` -> `Degraded` / `Stopping`。

| 进程 / 模块 | 默认状态 | 关闭时占用 | 运行时预估内存 | 运行时预估 CPU |
| :--- | :--- | :--- | :--- | :--- |
| `WinMon.Supervisor`（含纯 Win32 系统托盘） | 常驻 | — | `12 ~ 16 MB` | `< 0.1%` |
| `WinMon.UI`（按需 WPF 桌面壳与悬浮形态） | 按需开启 | `0 MB` | 关闭主窗与悬浮形态即退出释放（开主窗约 `80 ~ 135 MB`） | `< 0.2%` |
| `WinMon.Worker.CorePerf` | 开启 | `0 MB` | `6 ~ 10 MB` | `< 0.2%` |
| `WinMon.Worker.Hardware` | 按需开启 | `0 MB` | `15 ~ 25 MB`（含硬件传感器映射） | `0.2% ~ 0.5%` |
| `WinMon.Worker.ProcessNet` | 按需开启 | `0 MB` | `10 ~ 18 MB` | `0.2% ~ 0.6%`（页面关闭自动降频） |
| `WinMon.Worker.Activity` | 按需开启 | `0 MB` | `5 ~ 8 MB` | `< 0.05%`（纯事件钩子） |
| `WinMon.Worker.System` | 按需开启 | `0 MB` | `8 ~ 12 MB` | `< 0.1%`（低频轮询 + 事件） |
| `WinMon.Worker.NetProbe` | 按需开启 | `0 MB` | `5 ~ 8 MB` | `< 0.1%` |
| `WinMon.Worker.Telemetry` | 按需开启 | `0 MB` | `10 ~ 18 MB` | `< 0.2%` |
| `WinMon.Worker.Automation` | 按需开启 | `0 MB` | `8 ~ 12 MB` | `< 0.1%` |
| `WinMon.Worker.WebMirror` | 默认关闭 | `0 MB` | `14 ~ 22 MB` | `< 0.3%`（无客户端连接时休眠） |

---

## 3. 功能模块矩阵（全部支持独立启停）

所有模块均可在「模块控制中心」一键启用或停止，并附带实时显示该模块独立进程的内存与 CPU 消耗。

### 3.1 `WinMon.Worker.CorePerf`（核心性能监控）

- **采集指标**：
  - CPU：总占用率、用户态/内核态占比、逻辑核心独立负载、实时主频（`CallNtPowerInformation`）、上下文切换/中断率。
  - 内存：物理总内存、已用、可用、缓存/备用列表（Standby List）、提交内存（Commit Charge）、页面错误率。
  - 磁盘：各物理盘与逻辑卷读写速率（MB/s）、IOPS、活动时间百分比、队列深度、剩余容量。
  - 网络：各物理/虚拟网卡上传/下载瞬时速率、累计收发字节数、连接状态。
  - 基础 GPU：通过 Windows `PDH` / `D3DKMT` 采集 3D / Copy / Video Encode / Video Decode 引擎占用与专用/共享显存使用量（无需额外厂商驱动）。
- **实现接口**：`NtQuerySystemInformation`、`GlobalMemoryStatusEx`、`GetIfTable2`、`DeviceIoControl(IOCTL_DISK_PERFORMANCE)`、`PDH`。
- **默认采样频率**：`1s`。

### 3.2 `WinMon.Worker.Hardware`（硬件深度传感器与风扇调速）

- **权限要求**：管理员权限（用于加载 `PawnIO` 或受限硬件底层读取）。
- **采集指标**：
  - 温度：CPU 封装与核心温度、GPU 核心与热点温度、主板芯片组/VRM 温度、NVMe/SATA 硬盘温度。
  - 风扇与水冷：主板各风扇通道 RPM、GPU 风扇 RPM/百分比、水泵转速。
  - 功耗与电气：CPU Package/Core 功耗（W）、GPU 整卡功耗（W）、核心电压（V）、时钟频率。
  - 硬盘健康：SMART 属性读取（通电时间、通电次数、健康度百分比、剩余寿命、关键错误计数、ECC/坏块告警）。
- **深度控制：自定义风扇调速曲线**：
  - 支持将任意受支持的风扇通道（主板 PWM / GPU 风扇）绑定到指定温度源（如 CPU Package、GPU Core 或两者的 `Max(CPU, GPU)`）。
  - 可视化多点折线曲线编辑器（温度 °C 映射 PWM %）。
  - 调速防抖动机制：支持迟滞温度区间（Hysteresis，例如上升立即响应、下降延迟 `3°C` 或平滑步进速率限制 `% / s`），避免风扇频繁起停啸叫。
  - 多场景配置方案（静音、均衡、性能、全速），支持在托盘菜单或告警规则中一键切换。
- **默认采样频率**：`2s`（SMART 信息每 `60s` 更新一次）。

### 3.3 `WinMon.Worker.ProcessNet`（进程、网络与深度系统控制）

- **采集指标**：
  - 进程列表与父子进程树：PID、PPID、进程名、数字签名状态、路径、CPU %、工作集/私有内存、磁盘读写速率、网络收发速率（ETW `KernelTraceControl` 按需启用）。
  - 端口与连接：活跃 TCP / UDP 监听端口、本地与远端 IP/端口、连接状态（`ESTABLISHED` / `LISTEN` 等）、归属进程（`GetExtendedTcpTable` / `GetExtendedUdpTable`）。
- **深度控制能力**：
  - 结束进程 / 结束进程树（内置关键系统进程防误杀名单）。
  - 调整进程优先级（RealTime 限制防误操作）与 CPU 亲和性掩码。
  - 打开文件所在位置 / 复制命令行参数。
  - 断开指定 TCP 连接（`SetTcpEntry(MIB_TCP_STATE_DELETE_TCB)`）。
  - **应用级联网阻断与放行**：调用 Windows 防火墙 COM 接口（`INetFwPolicy2`）为指定可执行文件创建/移除出站阻断规则，规则带统一前缀 `WinMon_Block_` 便于管理与卸载清理。
  - **网卡启用与禁用**：通过 WMI / `NetSh` / `SetupDiSetClassInstallParams` 切换指定网络适配器状态。
  - **一键内存清理**：支持组合触发进程工作集修剪（`EmptyWorkingSet`）与系统 Standby List 清理（`NtSetSystemInformation(SystemMemoryListInformation)`）。
- **自适应降频**：当主界面未停留在「进程与网络」页、且无进程类告警规则激活时，停止 ETW 网络流跟踪并暂停高频进程树枚举。

### 3.4 `WinMon.Worker.Activity`（应用使用行为追踪）

- **采集指标**：
  - 前台应用切换记录：通过 `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` 监听焦点切换，精确统计每个应用每日/每周/自定义周期的活跃使用时长。
  - 活跃与空闲状态：结合 `GetLastInputInfo` 检测键鼠空闲阈值（如超过 `5 分钟` 无操作标记为空闲并暂停累计），并通过 `WTSRegisterSessionNotification` 感知锁屏、休眠与解锁事件。
- **性能特征**：纯事件驱动 + 低频空闲检测（每 `10s` 检查一次输入空闲时间），几乎零 CPU 开销。

### 3.5 `WinMon.Worker.System`（系统状态与外设管理）

- **采集与管理范围**：
  - **电池与电源**：电池电量、充放电功率（mW）、设计容量与当前满充容量对比（健康度损耗）、当前电源计划；支持一键切换电源计划（`PowerSetActiveScheme`）。
  - **USB 与蓝牙外设**：监听 `WM_DEVICECHANGE` 热插拔事件，通过 `SetupAPI` 与 Windows Radio / Bluetooth API 展示已连接外设型号、驱动状态与电量（若设备上报）。
  - **Windows 服务管理**：枚举系统服务状态与启动类型，支持启动、停止、重启操作（内置关键基础服务防误停标记）。
  - **开机启动项管理**：扫描 `HKCU/HKLM Run`、启动文件夹与计划任务启动项，支持安全禁用（备份移至可控暂存键）与恢复。
  - **系统事件日志**：订阅 `System` 与 `Application` 日志中的 `Critical` 与 `Error` 级事件，聚合蓝屏前兆、驱动重置与磁盘报错。
- **默认采样频率**：`15 ~ 30s` 轮询 + 硬件插拔与日志事件触发。

### 3.6 `WinMon.Worker.NetProbe`（网络质量探测）

- **采集指标**：
  - 目标连通性探测：支持用户自定义多个目标（默认网关、DNS 如 `223.5.5.5` / `1.1.1.1`、自定义域名或游戏服务器 IP），支持 ICMP Ping 与 TCP 端口探测，计算实时延迟、抖动（Jitter）与滚动丢包率。
  - Wi-Fi 与接口详情：通过 `WlanApi.dll` 读取当前 SSID、信号强度百分比与 RSSI（dBm）、频段（2.4G / 5G / 6G）、协商上下行速率（PHY Speed），以及本机内外网 IP 与 DNS 信息。
- **默认探测间隔**：可配置 `2s ~ 10s`（默认 `3s`）。

### 3.7 `WinMon.Worker.Telemetry`（分级归档与外部时序库）

- **SQLite 本地分级归档**：
  - 开启后以 `WAL` 模式写入本地数据库，内置内存批量缓冲（默认每 `10s` 批量提交一次事务，大幅降低 SSD 写入放大）。
  - 自动执行后台分级降采样任务与过期清理（详见第 4 节）。
  - 支持按时间范围与指标维度导出 `CSV` 与 `JSON` 报表。
- **外部时序库兼容**：
  - **Prometheus Exporter**：内嵌轻量 HTTP 端点（默认仅监听 `127.0.0.1:9188/metrics`，可选开放局域网），输出标准 OpenMetrics 文本格式。
  - **InfluxDB 推送器**：可选配置 InfluxDB v2 Endpoint、Org、Bucket 与 Token，按批通过 HTTP Line Protocol 定时推送。

### 3.8 `WinMon.Worker.Automation`（智能告警与自动联动）

- **规则引擎**：
  - 支持单指标阈值与多条件组合规则（例如：`CPU 温度 > 88°C 持续 10 秒` 且 `风扇方案 != 全速`）。
  - 内置触发持续时间（Duration）与冷却时间（Cooldown）防抖动，避免重复刷屏。
- **多渠道通知**：
  - Windows 原生 Toast 通知弹窗（支持跳转至对应告警上下文）。
  - 本地声音提示（内置柔和提示音或自定义 `.wav` 音频）。
  - 托盘图标状态色与闪烁提醒。
  - **Webhook 推送**：内置适配模板支持企业微信、钉钉、Telegram Bot、Bark（iOS）以及通用自定义 JSON Payload Webhook。
- **自动联动动作**：
  - 切换指定风扇调速方案（如高温自动拉高风扇）。
  - 自动终止满足条件的非系统保护异常进程（如内存泄漏超阈值且处于非白名单）。
  - 自动启用/解除指定应用防火墙阻断规则。
  - 执行用户配置的外部脚本或命令行（`.bat` / `.ps1` / `.exe`，强制配置超时时间、工作目录隔离及标准输出捕获）。
  - **所有自动联动均强制写入操作审计日志**。

### 3.9 `WinMon.Worker.WebMirror`（局域网 Web 镜像）

- **默认状态**：关闭（进程不启动，不监听任何端口）。
- **安全模型**：
  - 开启后可绑定指定网卡或局域网端口（默认如 `0.0.0.0:9200`）。
  - **强制鉴权**：首次开启自动生成高强度随机访问密码或访问 Token，所有 API 与 SSE 流均需验证 `Authorization` 或会话 Cookie。
  - **严格只读**：仅提供实时状态面板镜像（复用桌面端核心指标、传感器、进程排行与告警记录），不对外暴露任何控制接口，杜绝局域网越权风险。
- **前端实现**：内嵌极简无构建依赖静态页面（HTML + CSS + 原生 Canvas 折线图 + SSE 实时推送），同步适配「精密深色」与「赛博监控舱」两套 Radix 配色变量。

### 3.10 `WinMon.UI`（5 大常驻展示形态，均支持独立开关）

1. **主仪表盘窗口（Main Dashboard）**：
   - 采用按需进程与惰性创建机制，仅在用户打开时启动 `WinMon.UI`；当主窗口与全部桌面悬浮形态关闭后，`WinMon.UI` 进程直接退出，确保后台纯监控状态零 WPF 图形内存残留。
2. **系统托盘常驻（System Tray）**：
   - 由 `WinMon.Supervisor` 内部纯 Win32（`Shell_NotifyIconW` + `GDI32`）消息线程直接托管，不依赖 WPF 或 `System.Drawing.Common`；动态渲染实时 CPU 负载柱图标，悬停展示精简摘要，右键菜单提供打开主仪表盘、切换皮肤、启停悬浮窗与任务栏条、安全退出。
3. **桌面悬浮小组件（Desktop Floating Widget）**：
   - 轻量半透明卡片，支持自由拖拽、屏幕边缘自动吸附、自定义展示指标组合（如 CPU/GPU 温度、占用率、实时上传下载网速）、位置锁定与鼠标点击穿透（配合托盘或快捷键恢复交互）。
4. **任务栏嵌入监控条（Taskbar Embedded Monitor Strip）**：
   - **零注入同步方案**：不向 `explorer.exe` 注入 DLL；通过 Win32 API 探测 `Shell_TrayWnd` 及系统托盘区（`TrayNotifyWnd`）几何边界，利用高刷新周期位置同步的无边框置顶工具窗（`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`）无缝停靠在任务栏空白区域，兼容 Windows 10 与 Windows 11，随任务栏自动隐藏/多屏切换自适应调整。
5. **全屏 / 游戏 HUD 覆盖层（Game HUD Overlay）**：
   - **反作弊安全架构**：采用操作系统级透明顶层穿透窗口（`WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_NOACTIVATE`），完全不挂钩目标游戏渲染管线。
   - **智能场景行为**：自动探测前台全屏/无边框窗口化应用（通过 `SHQueryUserNotificationState` 与窗口矩形比对），支持三种模式切换：「全屏时自动切换为轻量半透明角标 HUD」「全屏时自动隐藏桌面悬浮窗」「手动快捷键呼出/隐藏」。注：独占全屏（Exclusive Fullscreen）下 Windows 合成器会绕过常规置顶窗口，产品文档与设置项中会简明标注建议游戏使用无边框窗口模式以获得最佳 HUD 覆盖体验。

---

## 4. 数据采集、分级存储与外部时序库设计

### 4.1 采集频率与自适应降频策略

| 数据类别 | 活跃窗口打开 / 归档开启 | 仅托盘或小组件可见（无归档） | 模块关闭 |
| :--- | :--- | :--- | :--- |
| 核心性能（CPU/RAM/Disk/Net/GPU） | `1s` | 托盘/小组件所需项 `1~2s`，其余 `3s` | 进程退出 |
| 硬件传感器（温度/风扇/功耗） | `2s`（调速激活时保持 `1~2s`） | 无调速且无显示时降频至 `5s` | 进程退出 |
| 进程与网络连接 | 页面激活时 `2s` | 暂停枚举（除非有活跃告警规则） | 进程退出 |
| 硬盘 SMART / 系统服务 / 启动项 | `30~60s` + 事件触发 | 暂停轮询 | 进程退出 |
| 网络质量探测（Ping/Wi-Fi） | `3s` | 面板未展示且无告警时暂停 | 进程退出 |

### 4.2 SQLite 分级存储 Schema

数据库路径：`%LOCALAPPDATA%\WindowsMonitor\telemetry.db`（绿色便携模式下可配置存放于程序同级 `data\telemetry.db`）。

```sql
PRAGMA journal_mode = WAL;
PRAGMA synchronous = NORMAL;

-- 1. 原始 1 秒级明细（默认保留 24 小时）
CREATE TABLE IF NOT EXISTS metrics_raw_1s (
    ts_utc          INTEGER NOT NULL, -- Unix 秒级时间戳
    metric_key      TEXT NOT NULL,    -- 如 cpu.total, gpu.0.temp, mem.used_bytes, net.rx_bps
    target_id       TEXT NOT NULL DEFAULT '',
    val             REAL NOT NULL,
    PRIMARY KEY (ts_utc, metric_key, target_id)
) WITHOUT ROWID;

-- 2. 1 分钟级聚合表（默认保留 30 天）
CREATE TABLE IF NOT EXISTS metrics_rollup_1m (
    ts_bucket_utc   INTEGER NOT NULL, -- 对齐至整分钟
    metric_key      TEXT NOT NULL,
    target_id       TEXT NOT NULL DEFAULT '',
    val_avg         REAL NOT NULL,
    val_min         REAL NOT NULL,
    val_max         REAL NOT NULL,
    sample_count    INTEGER NOT NULL,
    PRIMARY KEY (ts_bucket_utc, metric_key, target_id)
) WITHOUT ROWID;

-- 3. 1 小时级长期归档表（默认永久保留，支持按年清理）
CREATE TABLE IF NOT EXISTS metrics_rollup_1h (
    ts_bucket_utc   INTEGER NOT NULL, -- 对齐至整小时
    metric_key      TEXT NOT NULL,
    target_id       TEXT NOT NULL DEFAULT '',
    val_avg         REAL NOT NULL,
    val_min         REAL NOT NULL,
    val_max         REAL NOT NULL,
    sample_count    INTEGER NOT NULL,
    PRIMARY KEY (ts_bucket_utc, metric_key, target_id)
) WITHOUT ROWID;

-- 4. 应用使用行为会话表
CREATE TABLE IF NOT EXISTS app_usage_sessions (
    id              INTEGER PRIMARY KEY AUTOINCREMENT,
    process_name    TEXT NOT NULL,
    exe_path        TEXT NOT NULL,
    window_title    TEXT,
    start_utc       INTEGER NOT NULL,
    end_utc         INTEGER NOT NULL,
    active_seconds  INTEGER NOT NULL,
    is_idle_split   INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS idx_app_usage_time ON app_usage_sessions(start_utc, process_name);

-- 5. 告警事件历史表
CREATE TABLE IF NOT EXISTS alert_events (
    id              INTEGER PRIMARY KEY AUTOINCREMENT,
    ts_utc          INTEGER NOT NULL,
    rule_id         TEXT NOT NULL,
    rule_name       TEXT NOT NULL,
    severity        TEXT NOT NULL, -- info / warning / critical
    metric_key      TEXT NOT NULL,
    observed_val    REAL NOT NULL,
    threshold_val   REAL NOT NULL,
    actions_taken   TEXT,          -- JSON 描述已触发的通知与联动动作
    resolved_utc    INTEGER
);
CREATE INDEX IF NOT EXISTS idx_alert_events_ts ON alert_events(ts_utc DESC);

-- 6. 控制与自动化操作审计日志表
CREATE TABLE IF NOT EXISTS audit_logs (
    id              INTEGER PRIMARY KEY AUTOINCREMENT,
    ts_utc          INTEGER NOT NULL,
    actor           TEXT NOT NULL, -- user / automation:{rule_id} / watchdog
    action_type     TEXT NOT NULL, -- kill_process / firewall_block / fan_profile / run_script / service_ctrl
    target          TEXT NOT NULL,
    detail          TEXT,
    result          TEXT NOT NULL  -- success / denied / failed
);
CREATE INDEX IF NOT EXISTS idx_audit_logs_ts ON audit_logs(ts_utc DESC);

-- 7. 模块状态与运行配置表
CREATE TABLE IF NOT EXISTS module_config (
    module_id       TEXT PRIMARY KEY,
    enabled         INTEGER NOT NULL,
    sample_ms       INTEGER NOT NULL,
    config_json     TEXT NOT NULL,
    updated_utc     INTEGER NOT NULL
);
```

**归档调度策略**：每 5 分钟执行一次轻量事务将已过期的 `metrics_raw_1s` 聚合写入 `metrics_rollup_1m`；每小时将已完成的分钟数据聚合写入 `metrics_rollup_1h`；每日低负载时段执行过期数据清理与增量 `PRAGMA wal_checkpoint(TRUNCATE)`。

### 4.3 Prometheus 与 InfluxDB 指标规范

Prometheus `/metrics` 端点暴露示例：

```text
# HELP winmon_cpu_usage_ratio Total CPU utilization ratio (0.0 to 1.0)
# TYPE winmon_cpu_usage_ratio gauge
winmon_cpu_usage_ratio{core="total"} 0.245

# HELP winmon_sensor_temperature_celsius Hardware sensor temperature in Celsius
# TYPE winmon_sensor_temperature_celsius gauge
winmon_sensor_temperature_celsius{device="cpu",sensor="Package"} 56.0
winmon_sensor_temperature_celsius{device="gpu0",sensor="Core"} 48.0

# HELP winmon_fan_rpm Fan rotation speed in RPM
# TYPE winmon_fan_rpm gauge
winmon_fan_rpm{controller="mainboard",channel="Chassis 1"} 1120

# HELP winmon_memory_bytes System physical memory usage in bytes
# TYPE winmon_memory_bytes gauge
winmon_memory_bytes{state="used"} 18452013056
winmon_memory_bytes{state="available"} 15880757248

# HELP winmon_network_bytes_total Cumulative network traffic bytes
# TYPE winmon_network_bytes_total counter
winmon_network_bytes_total{interface="Ethernet",direction="rx"} 9482710421

# HELP winmon_worker_memory_bytes Working set memory of each active WinMon worker
# TYPE winmon_worker_memory_bytes gauge
winmon_worker_memory_bytes{module="CorePerf"} 8421376
```

InfluxDB v2 推送将上述相同指标映射为 Measurement `winmon_telemetry`（Tag：`host`、`module`、`device`、`sensor`；Field：`value`），批量压缩推送以减少网络开销。

---

## 5. 安全边界、权限分级与硬件兜底机制

### 5.1 权限分级与静默提权启动

- **绿色标准运行模式（无需安装）**：直接双击运行。基础性能、进程查看、应用使用时长、网络探测与 UI 展示均可正常使用；需要管理员权限的操作（如硬件底层传感器读取、风扇控制、修改系统防火墙、启停系统服务）在界面上明确标注「需管理员权限」，并提供一键以管理员身份重启提权入口。
- **静默提权自启向导**：在向导中勾选开机自启并开启硬件控制时，软件通过 Windows 任务计划程序（Task Scheduler）创建一个以 `HighestAvailable` 权限运行的登录触发任务。开机后直接静默拉起 `WinMon.Supervisor`，既具备完整硬件权限又无 UAC 确认弹窗打断。

### 5.2 硬件级风扇安全兜底机制（双层看门狗）

自定义风扇曲线直接影响硬件散热安全，系统实施强制性三道防线：

1. **进程内优雅与异常捕获兜底**：`WinMon.Worker.Hardware` 订阅 `AppDomain.CurrentDomain.UnhandledException`、`ProcessExit` 与控制台关闭信号，一旦退出立即遍历所有曾接管的 `ISensor.Control` 通道调用 `SetDefault()`，交还主板 BIOS 自动调速。
2. **跨进程心跳看门狗**：`WinMon.Supervisor` 每 `2s` 检测 `WinMon.Worker.Hardware` 心跳与进程存活状态。若 Worker 意外崩溃或无响应，`Supervisor` 在 `3s` 内触发应急复位（尝试重启 Worker 并在启动阶段立即执行控制通道重置，或启动独立轻量 `WinMon.FanReset.exe` 执行一次性 `SetDefault()` 后退出）。
3. **硬编码超温应急保护**：无论用户设置何种静音曲线，当检测到 CPU 封装温度或 GPU 核心温度持续 `3s` 超过安全阈值（默认 `95°C`，可上调但不可关闭），强制临时覆盖 PWM 至 `100%` 并在恢复安全区间（低于 `82°C`）后交还自定义曲线。

### 5.3 关键系统进程保护名单与操作审计

- **内置绝对防误杀名单（不可被手动或自动化规则终止）**：
  `System`、`Idle`、`Registry`、`smss.exe`、`csrss.exe`、`wininit.exe`、`services.exe`、`lsass.exe`、`winlogon.exe`、`fontdrvhost.exe`、`dwm.exe`、`Memory Compression`，以及与当前用户桌面会话/核心网络栈强绑定的系统关键 `svchost.exe` 实例。
- **二次确认与审计**：
  - 所有手动高危操作（结束进程、断开连接、阻断应用联网、禁用网卡、停止系统服务、启用自定义自动化脚本）在操作触发前保留清晰的确认弹窗。
  - 所有手动控制与自动化联动动作均记录进 SQLite `audit_logs` 表，支持在界面中按时间与操作主体追溯。

---

## 6. UI/UX 设计规范与双皮肤系统（Radix UI Colors）

本节定义的所有设计规则均为 **硬性验收标准**，贯穿主仪表盘、悬浮窗、任务栏条、游戏 HUD 及 Web 镜像。

### 6.1 强制遵循的 10 项界面设计准则

1. **严禁使用中点 `·` 作为文案分隔符**：所有状态标签、副标题、面包屑、托盘摘要与表格字段中禁止出现 `·`（改用间距、`|` 或独立字段排版）。
2. **禁止冗余解释性文案**：不堆砌教学式废话与多余描述句，依靠清晰的标签、数值与单位直接传达信息。
3. **专业克制的文案规范**：面向关注电脑运行状态的 Windows 进阶与日常用户，用词准确凝练（如「可用内存」「写入速率」「核心封装温度」「应用联网阻断」），避免口语化与生造词。
4. **100% Radix UI Colors 色板与 1-12 色阶语义规范**：禁止自定义散乱十六进制色值，所有背景、卡片、边框、文字、状态徽章与曲线色均严格映射 Radix UI Colors 对应色阶。
5. **光学对齐与嵌套同心圆圆角**：图标与文本基线保持光学居中对齐；所有嵌套容器严格遵循同心圆角公式：$r_{\text{inner}} = \max(0,\; r_{\text{outer}} - \text{padding})$。例如外层容器圆角 `8px`、内边距 `4px`，则内层按钮或高亮块圆角必须为 `4px`。
6. **统一 `0.5px` 细边框**：所有卡片轮廓、分割线、表格线与输入框边框在标准与高分屏下使用物理像素对齐的 `0.5px` 逻辑边框（`BorderThickness="0.5"` 并开启 `UseLayoutRounding` / `SnapsToDevicePixels`）。
7. **极简动画策略**：默认关闭花哨装饰动画，数据数字与曲线变化直接响应更新；仅在视图切换、抽屉展开、开关切换等必要交互状态反馈中使用 `ease-out` 曲线，时长固定为 `250ms`。
8. **严格字号层级（最多 4 级，最小 `12px`）**：全界面禁止出现小于 `12px` 的文字；仅允许使用以下 4 个字号，通过字重（Regular `400` / Medium `500` / SemiBold `600`）、Radix Step 11/12 文字色差与间距建立层次：
   - `12px`：辅助标签、表格内容、图例、状态徽章、悬浮窗与任务栏条紧凑指标
   - `14px`：正文、导航菜单、按钮、设置项标题
   - `18px`：模块区块标题、次级关键汇总指标
   - `28px`：主仪表盘核心大数字（如 CPU 总占用、核心温度主读数）
9. **低决策摩擦交互架构**：主监控页面避免铺满配置开关；选择类操作仅保留在用户本来就明确要做决定的场景（如「模块控制中心」启停开关、「风扇曲线」方案切换、「设置」页皮肤与采样配置）。
10. **克制圆角与阴影，禁止卡片左侧彩色竖条**：禁止在卡片左侧添加彩色竖条装饰；除浮动菜单、弹窗、桌面悬浮窗外，主仪表盘平铺卡片不使用投影阴影（依靠 Step 2/3 背景差与 `0.5px` Step 6 边框区隔），圆角严格限制在 `4px` / `6px` / `8px` 范围内。

### 6.2 Radix UI Colors 双皮肤 Token 对照表

所有色阶遵循 Radix UI Colors 官方语义规则：
- `Step 1`：主画布背景（App Background）
- `Step 2`：次级表面/卡片背景（Subtle Background）
- `Step 3`：交互组件默认底色（UI Element Background）
- `Step 4`：悬停底色（Hovered UI Element Background）
- `Step 5`：激活/选中底色（Active / Selected UI Element Background）
- `Step 6`：常规 `0.5px` 边框与分割线（Subtle Borders and Separators）
- `Step 7`：交互元素边框与聚焦环（UI Element Border and Focus Rings）
- `Step 8`：强边框与悬停边框（Hovered UI Element Border）
- `Step 9`：实心强调色与核心折线色（Solid Backgrounds）
- `Step 10`：实心悬停色（Hovered Solid Backgrounds）
- `Step 11`：次要文字与低对比标签（Low-contrast Text）
- `Step 12`：高对比度主文字与核心数值（High-contrast Text）

#### 皮肤 A：精密深色（Precision Dark，默认，可选跟随系统切换 Slate Light）

- **中性底色与文字**：`Slate Dark`
  - Step 1 `#111113` | Step 2 `#18191B` | Step 3 `#212225` | Step 4 `#272A2D` | Step 5 `#2E3135`
  - Step 6 `#363A3F` | Step 7 `#43484E` | Step 8 `#5A6169`
  - Step 11 `#B0B4BA` | Step 12 `#EDEEF0`
- **主强调色（CPU / 交互主色）**：`Blue Dark`
  - Step 3 `#0D2847` | Step 6 `#205D9E` | Step 9 `#0090FF` | Step 11 `#70B8FF` | Step 12 `#C2E6FF`
- **状态语义色**：
  - 正常 / 内存健康：`Grass Dark`（Step 3 `#153226` | Step 6 `#2E6B4E` | Step 9 `#46A758` | Step 11 `#71D083`）
  - 警告 / 高负载：`Amber Dark`（Step 3 `#302008` | Step 6 `#694910` | Step 9 `#FFC53D` | Step 11 `#FFCA16`）
  - 危险 / 超温 / 断网：`Crimson Dark`（Step 3 `#3D1827` | Step 6 `#7C2E4E` | Step 9 `#E93D82` | Step 11 `#FF92AD`）

#### 皮肤 B：赛博监控舱（Cyber Cockpit）

在严格遵守 10 项准则（无花哨阴影、无 `·` 分隔符、统一 `0.5px` 边框、清晰高对比）的前提下，采用更具冷冽工业监测舱质感的 Radix 色板组合：

- **中性底色与文字**：`Mauve Dark`（微冷紫炭黑基调）
  - Step 1 `#121113` | Step 2 `#1A191B` | Step 3 `#232225` | Step 4 `#2B292D` | Step 5 `#323035`
  - Step 6 `#3C393F` | Step 7 `#49474E` | Step 8 `#625F69`
  - Step 11 `#B5B2BC` | Step 12 `#EEEEF0`
- **主强调色（核心遥测高亮）**：`Cyan Dark`
  - Step 3 `#0D2B36` | Step 6 `#14576D` | Step 9 `#00A2C7` | Step 11 `#4CCCE6` | Step 12 `#B6ECF7`
- **次强调色（GPU / 辅助通道）**：`Iris Dark`
  - Step 3 `#1D1B3F` | Step 6 `#3D3E82` | Step 9 `#5B5BD6` | Step 11 `#B1A9FF` | Step 12 `#E0DFFE`
- **状态语义色**：
  - 正常 / 活跃速率：`Jade Dark`（Step 3 `#122D28` | Step 6 `#226154` | Step 9 `#29A383` | Step 11 `#1FD8A4`）
  - 警告 / 功耗峰值：`Amber Dark`（Step 9 `#FFC53D` | Step 11 `#FFCA16`）
  - 告警 / 临界状态：`Ruby Dark`（Step 3 `#3D1620` | Step 6 `#7D2A3F` | Step 9 `#E54666` | Step 11 `#FF949D`）

### 6.3 导航结构与国际化（i18n）

- **主仪表盘侧边栏导航**（简明一级结构）：
  1. `概览`（核心指标实时汇总、高频历史曲线、活跃告警摘要）
  2. `硬件与风扇`（全部传感器树状/卡片面板、SMART 健康、自定义风扇曲线编辑器）
  3. `进程与网络`（进程资源排行、进程树、端口与连接、防火墙联网控制、内存清理）
  4. `应用时长`（前台软件每日/每周时长排行、活跃与空闲时间轴）
  5. `系统与外设`（电源计划、电池健康、USB/蓝牙、服务管理、开机启动项、错误日志）
  6. `网络探测`（多目标延迟与丢包曲线、Wi-Fi 信号与网卡状态）
  7. `历史与导出`（SQLite 历史回溯检索、CSV/JSON 导出）
  8. `告警与联动`（阈值规则、通知渠道、自动化动作与审计日志）
  9. `模块控制中心`（全部后台 Worker 开关、实时独立内存与 CPU 占用清单、常驻展示形态开关）
  10. `设置`（皮肤切换、采样与归档策略、Prometheus/InfluxDB 配置、局域网 Web 镜像、自启向导、语言）
- **国际化架构**：所有 UI 文案统一由 `WinMon.UI/Resources/Strings.{culture}.resx`（或强类型资源映射）管理，首版完整交付简体中文 `zh-CN`，同步预留 `en-US` 键结构，支持运行期切换。

---

## 7. 仓库目录结构与分发形态

### 7.1 解决方案目录规划

```text
WindowsMonitor.sln
├── docs/
│   └── DESIGN.md                     # 本系统架构与设计规范
├── src/
│   ├── WinMon.Contracts/             # 共享 DTO、IPC 协议模型、共享内存结构、模块定义
│   ├── WinMon.Supervisor/            # 核心守护宿主、Worker 生命周期、IPC 路由、风扇兜底看门狗
│   ├── WinMon.Workers.CorePerf/      # CPU / 内存 / 磁盘 / 网卡 / 基础 GPU 采集服务
│   ├── WinMon.Workers.Hardware/      # LibreHardwareMonitor 传感器、SMART 与风扇曲线控制服务
│   ├── WinMon.Workers.ProcessNet/    # 进程树、TCP/UDP 连接、防火墙阻断、网卡控制、内存清理
│   ├── WinMon.Workers.Activity/      # 前台窗口与空闲时长追踪服务
│   ├── WinMon.Workers.System/        # 电源、USB/蓝牙、系统服务、启动项、事件日志服务
│   ├── WinMon.Workers.NetProbe/      # ICMP/TCP 延迟探测与 Wi-Fi 状态服务
│   ├── WinMon.Workers.Telemetry/     # SQLite WAL 分级归档、导出、Prometheus、InfluxDB 服务
│   ├── WinMon.Workers.Automation/    # 告警规则引擎、Webhook 通知、联动动作与审计服务
│   ├── WinMon.Workers.WebMirror/     # 局域网只读 Web 镜像服务
│   ├── WinMon.UI/                    # WPF 原生桌面壳（主窗、托盘、悬浮窗、任务栏条、游戏 HUD）
│   └── WinMon.FanReset/              # 极简应急风扇恢复命令行工具（看门狗最终兜底）
└── tests/
    ├── WinMon.Contracts.Tests/
    ├── WinMon.Supervisor.Tests/
    ├── WinMon.Telemetry.Tests/
    └── WinMon.Automation.Tests/
```

### 7.2 分发与绿色免安装形态

- **绿色单目录发布**：构建输出至独立目录 `publish/WindowsMonitor/`，包含所有独立模块可执行文件与配置目录，解压即可运行，无强制系统级注册表污染。
- **内置配置向导**：首次启动提供可选配置引导页（极简三步：选择启用模块、是否配置任务计划静默提权自启、选择默认皮肤），全部配置保存在程序本地或 `%LOCALAPPDATA%\WindowsMonitor\config.json`。

---

## 8. 三阶段可运行里程碑路线图

### 里程碑 1：核心底座与基础监控闭环

- **目标**：搭建完整 `.NET 8` 方案骨架，跑通按需进程隔离架构与极低占用常驻监测闭环。
- **核心交付**：
  1. `WinMon.Contracts`：Named Pipes 控制协议与共享内存遥测结构体。
  2. `WinMon.Supervisor`：进程拉起、优雅停止、心跳看门狗与实时自身资源统计。
  3. `WinMon.Workers.CorePerf` + `WinMon.Workers.Hardware`（只读传感器 + SMART）。
  4. `WinMon.UI`：Radix UI Colors 双皮肤引擎（精密深色 / 赛博监控舱）、主仪表盘（概览 / 硬件详情 / 模块控制中心 / 设置）、动态系统托盘、桌面悬浮小组件、Windows 10/11 任务栏嵌入监控条。
- **验收标准**：关闭非必要模块后后台内存保持低水位；主仪表盘关闭后内存彻底回落；两个皮肤与全部常驻形态流畅运行。

### 里程碑 2：深度控制与全维监控

- **目标**：补全 6 大监控领域的数据采集，并落地硬件风扇调速与系统深度控制能力。
- **核心交付**：
  1. `WinMon.Workers.Hardware`：自定义风扇调速曲线编辑器、防抖动控制、超温覆盖与跨进程 BIOS 恢复兜底看门狗 + `WinMon.FanReset`。
  2. `WinMon.Workers.ProcessNet`：进程树、活跃端口与连接、关键进程防误杀名单、防火墙应用级断网/放行、网卡开关与一键内存清理。
  3. `WinMon.Workers.Activity`：前台应用时长统计与空闲/锁屏分割。
  4. `WinMon.Workers.System`：电源计划切换、电池健康、USB/蓝牙外设、Windows 服务、启动项与错误日志。
  5. `WinMon.Workers.NetProbe`：多目标 ICMP/TCP 延迟探测与 Wi-Fi 信号采集。
- **验收标准**：异常终止 Hardware Worker 时风扇在 `3s` 内恢复 BIOS 控制；关键系统进程无法被杀；应用断网规则可精确生效并彻底清理。

### 里程碑 3：长期归档、智能联动与远程镜像

- **目标**：实现企业级可观测性存储、自动化运维联动、游戏覆盖层及局域网访问镜像。
- **核心交付**：
  1. `WinMon.Workers.Telemetry`：SQLite WAL 分级聚合引擎（1s / 1m / 1h）、CSV/JSON 导出、Prometheus `/metrics` 端点、InfluxDB Line Protocol 推送。
  2. `WinMon.Workers.Automation`：多条件复合告警引擎、Windows Toast/音频提醒、企业微信/钉钉/Telegram/Bark Webhook、自动联动动作及 `audit_logs` 追溯界面。
  3. `WinMon.UI`：反作弊安全的全屏/无边框游戏 HUD 覆盖层与自动场景切换。
  4. `WinMon.Workers.WebMirror`：局域网只读 Web 仪表盘（密码/Token 鉴权、SSE 实时推流、同步双皮肤）。
  5. 绿色便携打包脚本与首次运行自启向导。
- **验收标准**：24 小时连续运行无内存泄漏且 SSD 写入受控；告警准确触发联动并可审计；局域网手机端通过 Token 访问实时镜像正常且不可执行写操作。
