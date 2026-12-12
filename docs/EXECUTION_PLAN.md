# Windows Monitor (Windows 监视器) 工程执行手册

本手册依据 [系统架构与规格设计文档](DESIGN.md) 编写，将全项目拆解为 **第 0 阶段准备** 与 **3 个可独立编译、运行并验收的里程碑**。所有任务均包含明确的前置依赖、涉及工程、关键实现要点及完成定义（DoD）。

---

## 1. 第 0 阶段：开发环境与构建基础设施（Phase 0）

在开始编写任何业务代码前，必须完成以下环境准备与解决方案标准化配置：

| 任务编号 | 任务名称 | 执行命令 / 实施要点 | 完成定义（DoD） |
| :--- | :--- | :--- | :--- |
| `P0-01` | 安装 `.NET 8 SDK` | 当前开发机尚未安装 `dotnet`，通过 `winget install Microsoft.DotNet.SDK.8` 安装并重启终端环境变量 | `dotnet --list-sdks` 输出 `8.0.x` 且包含 `Microsoft.WindowsDesktop.App 8.0.x` 运行时 |
| `P0-02` | 初始化解决方案与集中配置 | 创建 `WindowsMonitor.sln`，编写根目录 `Directory.Build.props`（统一 `TargetFramework=net8.0-windows`、`Nullable=enable`、`ImplicitUsings=enable`、`LangVersion=12`）与 `Directory.Packages.props`（集中锁定 `LibreHardwareMonitorLib`、`Microsoft.Data.Sqlite`、`System.Diagnostics.EventLog` 等版本） | `dotnet restore` 与空白模板编译零警告通过 |
| `P0-03` | 准备构建与发布脚本 | 创建 `scripts/build.ps1`、`scripts/test.ps1`、`scripts/publish-portable.ps1`（Windows PowerShell 5.1 兼容语法） | 脚本可一键完成 Debug/Release 编译、单元测试及绿色单目录产物输出至 `publish/WindowsMonitor/` |

---

## 2. 开发协作与工程约定

1. **分支与提交规范**：
   - `main` 分支始终保持可编译、可运行状态；每个任务或特性组在独立分支（`feat/m1-*`、`feat/m2-*`、`feat/m3-*`）完成后合并。
   - 提交信息遵循 Conventional Commits：`feat(scope): ...`、`fix(scope): ...`、`docs: ...`、`test(scope): ...`。
2. **契约先行（Contract-First）**：
   - 每个里程碑启动前，先冻结 `WinMon.Contracts` 中的 IPC 消息枚举、JSON 源生成序列化上下文与 Memory-Mapped File 结构体偏移量，再并行开发 `Supervisor`、`Workers` 与 `UI`。
3. **低占用与零分配守卫**：
   - `CorePerf`、`Hardware`、`UI` 的 1 秒高频刷新链路禁止使用反射序列化、频繁 `LINQ` 堆分配与每帧新建画刷对象（画刷全部由当前皮肤资源字典复用并冻结 `Freeze()`）。
   - `WinMon.UI` 主窗口必须保持可彻底销毁重建，不得在关闭后保留隐形窗口树。
4. **安全与界面红线**：
   - 所有 UI 文案与控件严格遵守 [DESIGN.md](DESIGN.md) 第 6 节定义的 10 项界面准则与 Radix UI Colors 色阶，验收阶段由 [ACCEPTANCE.md](ACCEPTANCE.md) 逐项核查。

---

## 3. 里程碑 1 执行拆解（M1：核心底座与基础监控闭环）

**阶段目标**：跑通微内核按需进程隔离架构，交付极低占用的核心监控、硬件只读传感器、双皮肤主仪表盘与 3 种轻量常驻桌面形态。

| 任务编号 | 任务名称 | 前置依赖 | 涉及项目 | 核心技术点与实施要点 | 完成定义（DoD） |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `M1-01` | 契约层与 IPC 总线规范 | `P0-02` | `WinMon.Contracts` | 定义 `ModuleId` 枚举、模块状态机（`Disabled`/`Starting`/`Running`/`Degraded`/`Stopping`）、Named Pipe 长度前缀帧协议、`System.Text.Json` 源生成上下文，以及固定布局 `TelemetrySnapshotStruct`（Memory-Mapped File `WinMon.Telemetry.Snapshot`） | 单元测试验证结构体大小、跨进程字节序/对齐与 JSON 序列化零反射通过 |
| `M1-02` | 核心守护宿主与生命周期管理 | `M1-01` | `WinMon.Supervisor` | 持久化 `config.json`；按需拉起与优雅停止 Worker（发送退出帧后等待 `2s`，超时则强杀）；每 `2s` 心跳探活；采样各活跃 Worker 的工作集内存与 CPU 占用；路由控制消息 | 启停任意 Worker 在 `1.5s` 内响应；关闭模块后操作系统进程表无残留 |
| `M1-03` | 核心性能采集 Worker | `M1-01` | `WinMon.Workers.CorePerf` | P/Invoke `NtQuerySystemInformation` 计算 CPU 总占用与分核负载；`CallNtPowerInformation` 读取实时主频；`GlobalMemoryStatusEx` 读取物理/提交/备用内存；`DeviceIoControl` 与逻辑卷统计；`GetIfTable2` 统计网卡速率；`PDH` / `D3DKMT` 读取基础 GPU 引擎与显存；支持主窗关闭后降频至 `3s`（托盘可见项保持 `1~2s`） | 数据与 Windows 任务管理器对齐；独立运行时内存稳定在 `6~10 MB` |
| `M1-04` | 硬件只读传感器 Worker | `M1-01` | `WinMon.Workers.Hardware` | 集成 `LibreHardwareMonitorLib`（优先 `PawnIO`）；读取 CPU/GPU/主板/硬盘温度、风扇 RPM、功耗、电压；每 `60s` 读取一次硬盘 SMART；检测非管理员启动时上报 `Degraded` 权限受限原因而非崩溃 | 管理员模式下稳定采集传感器树；标准用户模式不崩溃且准确反馈权限提示 |
| `M1-05` | 双皮肤引擎与 UI 基础设施 | `M1-01` | `WinMon.UI` | 构建 Radix UI Colors 资源字典 `PrecisionDark`（`Slate Dark` + `Blue Dark`）与 `CyberCockpit`（`Mauve Dark` + `Cyan Dark` + `Iris Dark`），外加 `Slate Light`；封装 `0.5px` 边框、同心圆角转换器、`12/14/18/28px` 字体样式与 `250ms ease-out` 过渡资源；建立 `Strings.zh-CN.resx` 与 `Strings.en-US.resx` 占位键；实现 Named Pipe 与 MMF 客户端 | 运行期瞬间切换皮肤无重启；静态扫描无 `·` 分隔符与 `< 12px` 字号 |
| `M1-06` | 主仪表盘窗口实现 | `M1-02`, `M1-03`, `M1-04`, `M1-05` | `WinMon.UI` | 惰性创建主窗口，点击关闭后彻底 `Close()` 并触发可视树清理；实现侧边栏一级导航、概览页（实时卡片与 Canvas/Drawing 折线图）、硬件详情页、模块控制中心（展示每个 Worker 开关及实时自身内存/CPU 占用）、设置页（皮肤切换与降频设置） | 关闭主窗口后 `10s` 内 `WinMon.UI` 内存回落至关闭前基线；模块控制中心可实时启停各模块 |
| `M1-07` | 轻量常驻展示形态 | `M1-05` | `WinMon.UI` | 实现动态系统托盘图标（GDI+ 位图实时绘制与右键快捷菜单）；桌面悬浮小组件（拖拽、屏幕贴边吸附、自定义指标、位置锁定、点击穿透 `WS_EX_TRANSPARENT`）；任务栏嵌入监控条（`Shell_TrayWnd` 与 `TrayNotifyWnd` 几何探测 + `WS_EX_TOOLWINDOW \| WS_EX_NOACTIVATE` 零注入跟随，适配 Win10/Win11 与自动隐藏） | 托盘、悬浮窗与任务栏条均支持独立开关；不向 `explorer.exe` 注入任何 DLL |
| `M1-08` | M1 集成联调与低占用基线验收 | `M1-06`, `M1-07` | 全部 M1 项目 | 仅开启 `CorePerf` + `Supervisor` + 托盘进行 30 分钟基线观测，调优 GC（Server/Workstation GC 配置、`GC.Collect` 窗口关闭后温和回收）与轮询间隔 | 满足 [ACCEPTANCE.md](ACCEPTANCE.md) 中 `PERF-01` ~ `PERF-04` 及 `AC-M1-01` ~ `AC-M1-10` |

---

## 4. 里程碑 2 执行拆解（M2：深度控制与全维监控）

**阶段目标**：完成 6 大监控领域全覆盖，交付硬件调速曲线与双层安全看门狗、防火墙应用断网与内存清理等深度控制功能。

| 任务编号 | 任务名称 | 前置依赖 | 涉及项目 | 核心技术点与实施要点 | 完成定义（DoD） |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `M2-01` | 风扇调速曲线与硬件看门狗 | `M1-04` | `WinMon.Workers.Hardware`, `WinMon.FanReset`, `WinMon.Supervisor`, `WinMon.UI` | 实现多点温控曲线插值、温度源绑定（支持 `Max(CPU, GPU)`）、上升/下降迟滞与步进平滑限制；多方案（静音/均衡/性能/全速）切换；硬编码 `>= 95°C` 持续 `3s` 强制 `100%` 满速；开发独立 `WinMon.FanReset.exe`；`Supervisor` 检测到 Hardware 断连 `3s` 内触发 BIOS 恢复；UI 提供曲线拖拽编辑器 | 强杀 `Hardware` 进程后 `<= 3s` 内风扇恢复 BIOS 自动调速；支持超温保护联调 |
| `M2-02` | 进程与网络采集侧 | `M1-02` | `WinMon.Workers.ProcessNet` | 枚举进程树（PID/PPID/签名/命令行/CPU/私有内存/磁盘读写）；`iphlpapi.dll` `GetExtendedTcpTable`/`GetExtendedUdpTable` 获取端口与活跃连接；按需启用 ETW 统计逐进程网速；离开页面且无告警订阅时自动停用 ETW 与高频遍历 | 进程树与端口列表准确实时；页面关闭后 CPU 占用迅速回落至 `< 0.2%` |
| `M2-03` | 进程与网络深度控制侧 | `M2-02` | `WinMon.Workers.ProcessNet`, `WinMon.UI` | 维护关键系统进程防误杀名单；支持结束进程/进程树、优先级与亲和性、打开文件位置、`SetTcpEntry` 断开连接；`INetFwPolicy2` 创建与删除 `WinMon_Block_` 前缀出站规则；网卡启用/禁用；`EmptyWorkingSet` + `NtSetSystemInformation` 清理 Standby List；高危操作弹出确认窗并记录审计 | 关键进程拒绝终止；应用断网规则生效且移除后恢复；无 WinDivert 驱动引入 |
| `M2-04` | 应用使用行为追踪 Worker | `M1-02` | `WinMon.Workers.Activity`, `WinMon.UI` | `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` 事件驱动记录前台软件切换；`GetLastInputInfo` 检测用户空闲（默认 `5 min`）自动暂停计时；`WTSRegisterSessionNotification` 感知锁屏/休眠；UI 展示今日与本周软件时长排行及时间轴 | 后台常驻 CPU `< 0.05%`；锁屏与空闲时段不被计入活跃使用时长 |
| `M2-05` | 系统与外设管理 Worker | `M1-02` | `WinMon.Workers.System`, `WinMon.UI` | 电池容量与充放电功率读取、`PowerSetActiveScheme` 电源计划切换；`WM_DEVICECHANGE` + `SetupAPI`/蓝牙 API 热插拔感知；Windows 服务查询与启停控制（保护关键基础服务）；启动项扫描与安全暂存禁用/恢复；`System`/`Application` 错误日志订阅聚合 | 外设插拔 `2s` 内刷新；电源切换、服务启停、启动项管理操作可审计且可逆 |
| `M2-06` | 网络质量探测 Worker | `M1-02` | `WinMon.Workers.NetProbe`, `WinMon.UI` | 多目标并发 ICMP Ping 与 TCP 端口探测（计算延迟、Jitter、滚动丢包率）；`WlanApi.dll` 读取 SSID、RSSI、频段与 PHY 速率；本机网卡与内外网 IP 汇总；UI 展示实时波动折线与探测表 | 自定义目标延迟与丢包准确统计；断网重连能正确恢复探测 |
| `M2-07` | M2 集成测试与故障注入验收 | `M2-01` ~ `M2-06` | 全部 M2 项目 | 执行风扇 Worker `taskkill /F` 故障注入演练、关键进程防误杀边界测试、标准用户无管理员权限降级测试与零 DLL 注入检查 | 通过 [ACCEPTANCE.md](ACCEPTANCE.md) 中 `SEC-01` ~ `SEC-04`、`SEC-06` 及 `AC-M2-01` ~ `AC-M2-10` |

---

## 5. 里程碑 3 执行拆解（M3：长期归档、智能联动与远程镜像）

**阶段目标**：构建长期时序数据存储与外部监控对接、全自动智能联动与审计、反作弊安全的全屏游戏 HUD、局域网只读 Web 镜像与绿色打包交付。

| 任务编号 | 任务名称 | 前置依赖 | 涉及项目 | 核心技术点与实施要点 | 完成定义（DoD） |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `M3-01` | SQLite 分级归档与导出 | `M1-02` | `WinMon.Workers.Telemetry`, `WinMon.UI` | 创建 [DESIGN.md](DESIGN.md) 第 4.2 节全部 7 张 SQLite WAL 表；内存环形缓冲每 `10s` 批量提交事务；定时降采样任务（`1s -> 1m -> 1h`）与过期清理 + `wal_checkpoint`；实现历史趋势查询 UI 与 `CSV`/`JSON` 导出 | 连续运行 SSD 写入周期稳定 `>= 10s`；各时间粒度聚合查询与导出数据一致 |
| `M3-02` | Prometheus 与 InfluxDB 对接 | `M3-01` | `WinMon.Workers.Telemetry`, `WinMon.UI` | 内嵌轻量 HTTP 服务暴露 `127.0.0.1:9188/metrics`（支持配置局域网监听）按 OpenMetrics 规范输出 `winmon_*` 指标；实现 InfluxDB v2 Line Protocol 定时批量推送与连通性测试 | Prometheus / curl 可正常抓取指标；InfluxDB 测试写入成功且失败有退避重试 |
| `M3-03` | 智能告警引擎与自动联动 | `M3-01` | `WinMon.Workers.Automation`, `WinMon.UI` | 支持复合条件规则、持续时长与冷却期计算；接入 Windows Toast、本地音频、企业微信/钉钉/Telegram/Bark/自定义 JSON Webhook；实现联动动作（切换风扇方案、结束非保护进程、切换防火墙规则、超时受控执行外部脚本）；落地 `audit_logs` 审计追溯页 | 告警防抖准确；Webhook 实际送达；所有自动联动均完整写入审计日志 |
| `M3-04` | 全屏 / 游戏 HUD 覆盖层 | `M1-07` | `WinMon.UI` | 创建纯操作系统级透传角标窗口（`WS_EX_TRANSPARENT \| WS_EX_LAYERED \| WS_EX_TOPMOST \| WS_EX_NOACTIVATE`）；通过 `SHQueryUserNotificationState` 与前台窗口尺寸探测全屏状态，支持「切为轻量 HUD」「全屏自动隐藏悬浮窗」「快捷键开关」；无任何目标进程渲染 Hook | 无边框全屏游戏下稳定显示且不抢占焦点；反作弊检查无进程注入 |
| `M3-05` | 局域网只读 Web 镜像 | `M1-02` | `WinMon.Workers.WebMirror`, `WinMon.UI` | 默认关闭；首次启用自动生成高强度随机密码/Token；内嵌无构建依赖静态网页 + Canvas 实时曲线 + SSE 推送，同步双 Radix 皮肤；所有接口强制鉴权且严格只读，拒绝任何控制类请求 | 手机/平板浏览器凭 Token 可实时查看全部镜像面板；无鉴权返回 `401`，写请求返回 `403`/`404`/`405` |
| `M3-06` | 绿色便携打包、自启向导与烤机 | `M3-01` ~ `M3-05` | `scripts/`, `WinMon.UI`, `WinMon.Supervisor` | 完善 `publish-portable.ps1` 输出绿色单目录；实现首次运行三步引导向导（选择模块、创建 Task Scheduler `HighestAvailable` 静默提权自启任务、选择皮肤）；完成 24 小时稳定性烤机与全部门禁验收 | 通过 [ACCEPTANCE.md](ACCEPTANCE.md) 全量签收门禁并发布首个里程碑打包产物 |

---

## 6. 技术风险登记簿与应对措施

| 风险项 | 影响范围 | 缓解与应对措施 |
| :--- | :--- | :--- |
| 硬件传感器驱动（`PawnIO`/底层驱动）被安全软件拦截或签名受限 | `M1-04`, `M2-01` | 优先使用官方签名 `PawnIO`；`Hardware` Worker 捕获加载异常并优雅切换至可用传感器子集与标准 API（如 NVML/PDH），在界面中提供清晰权限与驱动诊断状态 |
| Windows 11 后续大版本变更任务栏 XAML 布局影响嵌入条位置 | `M1-07` | 不侵入 `explorer.exe` 内部结构，仅依赖 `Shell_TrayWnd` 与 `TrayNotifyWnd` 公开窗口句柄矩形；探测异常时自动退避为底部对齐并允许用户手动微调偏移量 |
| 进程级 ETW 网络流量追踪在极高并发下载场景下带来 CPU 上升 | `M2-02` | ETW 会话严格按需开关：仅当「进程与网络」页处于前台或存在逐进程网速告警规则时激活，并配置固定频率聚合窗口 |
| 独占全屏（Exclusive Fullscreen）游戏绕过 DWM 合成导致系统覆盖层不可见 | `M3-04` | 坚决拒绝注入 DXGI/Vulkan 钩子以保反作弊安全；在设置页明确提示建议使用「无边框窗口」模式以获得最佳 HUD 覆盖体验 |
| 调速异常或软件被强杀导致风扇停转在低转速区间 | `M2-01` | `Hardware` 进程内退出钩子 + `Supervisor` 跨进程 `3s` 心跳看门狗 + `WinMon.FanReset.exe` 独立复位工具 + `95°C` 硬编码强制满速四重兜底 |

---

## 7. 任务依赖总览

```mermaid
flowchart LR
    P0["P0: .NET 8 SDK 与解决方案脚手架"] --> M1_1["M1-01: 契约与 IPC 总线"]
    M1_1 --> M1_2["M1-02: Supervisor 守护调度"]
    M1_1 --> M1_3["M1-03: CorePerf 采集"]
    M1_1 --> M1_4["M1-04: Hardware 只读采集"]
    M1_1 --> M1_5["M1-05: Radix 双皮肤与 UI 底座"]
    M1_2 --> M1_6["M1-06: 主仪表盘窗口"]
    M1_3 --> M1_6
    M1_4 --> M1_6
    M1_5 --> M1_6
    M1_5 --> M1_7["M1-07: 托盘 / 悬浮窗 / 任务栏条"]
    M1_6 --> M1_8["M1-08: M1 集成与低占用验收"]
    M1_7 --> M1_8

    M1_4 --> M2_1["M2-01: 风扇曲线与安全看门狗"]
    M1_2 --> M2_2["M2-02: ProcessNet 采集"]
    M2_2 --> M2_3["M2-03: ProcessNet 控制"]
    M1_2 --> M2_4["M2-04: Activity 时长追踪"]
    M1_2 --> M2_5["M2-05: System 与外设管理"]
    M1_2 --> M2_6["M2-06: NetProbe 质量探测"]
    M2_1 --> M2_7["M2-07: M2 安全与集成验收"]
    M2_3 --> M2_7
    M2_4 --> M2_7
    M2_5 --> M2_7
    M2_6 --> M2_7

    M1_2 --> M3_1["M3-01: SQLite 分级归档"]
    M3_1 --> M3_2["M3-02: Prometheus / InfluxDB"]
    M3_1 --> M3_3["M3-03: 智能告警与联动审计"]
    M1_7 --> M3_4["M3-04: 反作弊安全游戏 HUD"]
    M1_2 --> M3_5["M3-05: 局域网只读 Web 镜像"]
    M3_2 --> M3_6["M3-06: 绿色打包与 24h 验收"]
    M3_3 --> M3_6
    M3_4 --> M3_6
    M3_5 --> M3_6
```
