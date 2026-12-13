using System.Text.Json.Serialization;
using WinMon.Contracts.Audit;
using WinMon.Contracts.Automation;
using WinMon.Contracts.Config;
using WinMon.Contracts.Hardware;
using WinMon.Contracts.Modules;

namespace WinMon.Contracts.Ipc;

public static class IpcCommands
{
    public const string Ping = "Ping";
    public const string Shutdown = "Shutdown";
    public const string ShutdownAll = "ShutdownAll";
    public const string GetSystemState = "GetSystemState";
    public const string SetModuleEnabled = "SetModuleEnabled";
    public const string SetUiPresence = "SetUiPresence";
    public const string UpdateConfig = "UpdateConfig";
    public const string SetSampleRate = "SetSampleRate";
    public const string GetCoreDetails = "GetCoreDetails";
    public const string GetHardwareDetails = "GetHardwareDetails";
    public const string ShowDashboard = "ShowDashboard";
    public const string ReloadConfig = "ReloadConfig";
    public const string ShowNotification = "ShowNotification";

    // M2: Fan Control
    public const string ApplyFanConfig = "ApplyFanConfig";
    public const string SetFanProfile = "SetFanProfile";
    public const string RestoreFanDefaults = "RestoreFanDefaults";
    public const string SimulateOverheatTest = "SimulateOverheatTest";

    // M2: ProcessNet
    public const string GetProcessNetDetails = "GetProcessNetDetails";
    public const string SetProcessNetActiveView = "SetProcessNetActiveView";
    public const string KillProcess = "KillProcess";
    public const string SetProcessPriority = "SetProcessPriority";
    public const string CloseTcpConnection = "CloseTcpConnection";
    public const string SetAppFirewallBlock = "SetAppFirewallBlock";
    public const string SetNicEnabled = "SetNicEnabled";
    public const string CleanMemory = "CleanMemory";

    // M2: Activity
    public const string GetActivityDetails = "GetActivityDetails";

    // M2: SystemInfo
    public const string GetSystemInfoDetails = "GetSystemInfoDetails";
    public const string SetPowerPlan = "SetPowerPlan";
    public const string ControlService = "ControlService";
    public const string SetStartupItemEnabled = "SetStartupItemEnabled";

    // M2: NetProbe
    public const string GetNetProbeDetails = "GetNetProbeDetails";
    public const string UpdateNetProbeTargets = "UpdateNetProbeTargets";

    // M2: Audit
    public const string GetAuditLogs = "GetAuditLogs";

    // M3: Telemetry
    public const string QueryTelemetryHistory = "QueryTelemetryHistory";
    public const string ExportTelemetry = "ExportTelemetry";
    public const string TriggerTelemetryRollup = "TriggerTelemetryRollup";

    // M3: Automation
    public const string GetAlertEvents = "GetAlertEvents";
    public const string SimulateAlertMetric = "SimulateAlertMetric";
    public const string TestWebhook = "TestWebhook";

    // M3: WebMirror & Setup
    public const string GetWebMirrorStatus = "GetWebMirrorStatus";
    public const string RegenerateWebMirrorToken = "RegenerateWebMirrorToken";
    public const string ConfigureAutoStart = "ConfigureAutoStart";
}

public sealed record IpcRequest(string Command, string? PayloadJson = null);

public sealed record IpcResponse(bool Success, string? PayloadJson = null, string? Error = null)
{
    public static IpcResponse Ok(string? payloadJson = null) => new(true, payloadJson, null);
    public static IpcResponse Fail(string error) => new(false, null, error);
}

public sealed record SetModuleEnabledRequest(ModuleId ModuleId, bool Enabled);

public sealed record SetUiPresenceRequest(bool DashboardOpen);

public sealed record SetSampleRateRequest(int SampleIntervalMs);

public sealed record ProcessResourceDto(
    string Name,
    int Pid,
    long WorkingSetBytes,
    long PrivateMemoryBytes,
    double CpuPercent);

public sealed record SystemStateDto(
    ProcessResourceDto Supervisor,
    IReadOnlyList<ModuleStatusDto> Modules,
    AppConfig Config,
    bool IsElevated);

public sealed record LogicalDiskDto(
    string Name,
    string VolumeLabel,
    string FileSystem,
    ulong TotalBytes,
    ulong FreeBytes);

public sealed record NetworkAdapterDto(
    string Name,
    string Description,
    string Status,
    ulong SpeedBps,
    ulong RxBytesPerSec,
    ulong TxBytesPerSec,
    ulong TotalRxBytes,
    ulong TotalTxBytes);

public sealed record CoreDetailsDto(
    long TimestampUtcMs,
    string CpuModel,
    float[] CoreLoads,
    IReadOnlyList<LogicalDiskDto> Disks,
    IReadOnlyList<NetworkAdapterDto> Adapters,
    string GpuModel = "");

public sealed record HardwareSensorDto(
    string Id,
    string HardwareName,
    string HardwareType,
    string SensorName,
    string SensorType,
    float Value,
    float? MinValue,
    float? MaxValue);

public sealed record SmartDriveDto(
    string Name,
    string Model,
    float? TemperatureC,
    float? HealthPercent,
    int? PowerOnHours,
    bool WarningFlag);

public sealed record FanChannelDto(
    string ControlId,
    string Name,
    float? CurrentRpm,
    float? CurrentPercent,
    bool Controllable);

public sealed record HardwareDetailsDto(
    long TimestampUtcMs,
    bool IsElevated,
    bool IsDegraded,
    string StatusNote,
    IReadOnlyList<HardwareSensorDto> Sensors,
    IReadOnlyList<SmartDriveDto> Drives,
    IReadOnlyList<FanChannelDto> Fans,
    bool FanControlActive = false,
    bool OverheatOverrideActive = false,
    string ActiveFanProfile = "均衡");

public sealed record SetFanProfileRequest(string ProfileName);

public sealed record SimulateOverheatTestRequest(float TempC, int DurationMs);

public sealed record ProcessItemDto(
    int Pid,
    int ParentPid,
    string Name,
    string ExePath,
    double CpuPercent,
    long WorkingSetBytes,
    long PrivateMemoryBytes,
    ulong DiskReadBps,
    ulong DiskWriteBps,
    bool IsProtected,
    bool IsBlockedByFirewall);

public sealed record NetworkConnectionDto(
    string Protocol,
    string LocalAddress,
    int LocalPort,
    string RemoteAddress,
    int RemotePort,
    string State,
    int Pid,
    string ProcessName);

public sealed record FirewallBlockedAppDto(
    string RuleName,
    string ExePath,
    bool Enabled);

public sealed record ProcessNetDetailsDto(
    long TimestampUtcMs,
    bool IsElevated,
    IReadOnlyList<ProcessItemDto> Processes,
    IReadOnlyList<NetworkConnectionDto> Connections,
    IReadOnlyList<FirewallBlockedAppDto> BlockedApps,
    IReadOnlyList<NetworkAdapterDto> Adapters);

public sealed record SetProcessNetActiveViewRequest(bool Active);
public sealed record KillProcessRequest(int Pid, bool IncludeTree);
public sealed record SetProcessPriorityRequest(int Pid, string PriorityClass);
public sealed record CloseTcpConnectionRequest(string LocalAddress, int LocalPort, string RemoteAddress, int RemotePort);
public sealed record SetAppFirewallBlockRequest(string ExePath, bool Block);
public sealed record SetNicEnabledRequest(string InterfaceName, bool Enabled);

public sealed record CleanMemoryResultDto(
    int TrimmedProcessCount,
    long FreedWorkingSetBytes,
    bool StandbyListPurged,
    string Message);

public sealed record AppUsageSummaryDto(
    string ProcessName,
    string ExePath,
    long ActiveSeconds,
    int SessionCount,
    double SharePercent);

public sealed record AppUsageSessionDto(
    string ProcessName,
    string ExePath,
    string WindowTitle,
    long StartUtcMs,
    long EndUtcMs,
    long ActiveSeconds,
    bool IsIdle);

public sealed record ActivityDetailsDto(
    long TimestampUtcMs,
    long TotalActiveSecondsToday,
    long TotalIdleSecondsToday,
    bool CurrentlyIdle,
    string CurrentApp,
    IReadOnlyList<AppUsageSummaryDto> Summaries,
    IReadOnlyList<AppUsageSessionDto> RecentSessions);

public sealed record BatteryStatusDto(
    bool HasBattery,
    int ChargePercent,
    bool IsCharging,
    string PowerLineStatus,
    double? ChargeRateMw,
    double? HealthPercent,
    string ActivePlanGuid,
    string ActivePlanName);

public sealed record PowerPlanDto(string Guid, string Name, bool IsActive);

public sealed record PeripheralDeviceDto(string DeviceId, string Name, string Category, string Status);

public sealed record WindowsServiceDto(
    string ServiceName,
    string DisplayName,
    string Status,
    string StartType,
    bool IsProtected);

public sealed record StartupItemDto(
    string Id,
    string Name,
    string Command,
    string Location,
    bool Enabled);

public sealed record SystemEventItemDto(
    long TimestampUtcMs,
    string LogName,
    string Level,
    string Source,
    int EventId,
    string Message);

public sealed record SystemInfoDetailsDto(
    long TimestampUtcMs,
    bool IsElevated,
    BatteryStatusDto Battery,
    IReadOnlyList<PowerPlanDto> PowerPlans,
    IReadOnlyList<PeripheralDeviceDto> Peripherals,
    IReadOnlyList<WindowsServiceDto> Services,
    IReadOnlyList<StartupItemDto> StartupItems,
    IReadOnlyList<SystemEventItemDto> RecentErrors);

public sealed record SetPowerPlanRequest(string PlanGuid);
public sealed record ControlServiceRequest(string ServiceName, string Action);
public sealed record SetStartupItemEnabledRequest(string ItemId, bool Enabled);

public sealed record NetProbeTargetResultDto(
    string Id,
    string Name,
    string Host,
    string Mode,
    int Port,
    double? CurrentMs,
    double AvgMs,
    double JitterMs,
    double LossPercent,
    bool Reachable,
    double[] HistoryMs);

public sealed record WifiStatusDto(
    bool Connected,
    string Ssid,
    int SignalPercent,
    int RssiDbm,
    string PhyType,
    int RxMbps,
    int TxMbps);

public sealed record NetInterfaceIpDto(
    string Name,
    string Description,
    string Status,
    string[] IpAddresses,
    string[] Gateways,
    string[] DnsServers);

public sealed record NetProbeDetailsDto(
    long TimestampUtcMs,
    IReadOnlyList<NetProbeTargetResultDto> Targets,
    WifiStatusDto Wifi,
    IReadOnlyList<NetInterfaceIpDto> Interfaces);

public sealed record UpdateNetProbeTargetsRequest(List<NetProbeTargetConfig> Targets);

public sealed record AuditLogListDto(IReadOnlyList<AuditEntryDto> Entries);

public sealed record TelemetryPointDto(
    long TimestampUtcSec,
    double AvgValue,
    double MinValue,
    double MaxValue);

public sealed record TelemetryHistoryRequest(
    string MetricKey,
    string Granularity,
    long FromUtcSec,
    long ToUtcSec);

public sealed record TelemetryHistoryResponse(
    string MetricKey,
    string Granularity,
    IReadOnlyList<TelemetryPointDto> Points);

public sealed record ExportTelemetryRequest(
    string Format,
    string OutputPath,
    long FromUtcSec,
    long ToUtcSec);

public sealed record ExportTelemetryResponse(
    string OutputPath,
    int RowCount);

public sealed record AlertEventDto(
    long TimestampUtcMs,
    string RuleId,
    string RuleName,
    string Severity,
    string MetricKey,
    double ObservedValue,
    double ThresholdValue,
    string ActionsTaken);

public sealed record AlertEventListDto(IReadOnlyList<AlertEventDto> Events);

public sealed record SimulateAlertMetricRequest(string MetricKey, double Value, int DurationMs);

public sealed record WebMirrorStatusDto(
    bool Listening,
    string ListenUrl,
    string AccessToken,
    int ActiveClients);

public sealed record ConfigureAutoStartRequest(bool Enable);

public sealed record ShowNotificationRequest(string Title, string Message, string Severity);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = false)]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(FanControlConfig))]
[JsonSerializable(typeof(TelemetryConfig))]
[JsonSerializable(typeof(AutomationConfig))]
[JsonSerializable(typeof(WebMirrorConfig))]
[JsonSerializable(typeof(IpcRequest))]
[JsonSerializable(typeof(IpcResponse))]
[JsonSerializable(typeof(SetModuleEnabledRequest))]
[JsonSerializable(typeof(SetUiPresenceRequest))]
[JsonSerializable(typeof(SetSampleRateRequest))]
[JsonSerializable(typeof(SystemStateDto))]
[JsonSerializable(typeof(ModuleStatusDto))]
[JsonSerializable(typeof(ProcessResourceDto))]
[JsonSerializable(typeof(CoreDetailsDto))]
[JsonSerializable(typeof(HardwareDetailsDto))]
[JsonSerializable(typeof(SetFanProfileRequest))]
[JsonSerializable(typeof(SimulateOverheatTestRequest))]
[JsonSerializable(typeof(ProcessNetDetailsDto))]
[JsonSerializable(typeof(SetProcessNetActiveViewRequest))]
[JsonSerializable(typeof(KillProcessRequest))]
[JsonSerializable(typeof(SetProcessPriorityRequest))]
[JsonSerializable(typeof(CloseTcpConnectionRequest))]
[JsonSerializable(typeof(SetAppFirewallBlockRequest))]
[JsonSerializable(typeof(SetNicEnabledRequest))]
[JsonSerializable(typeof(CleanMemoryResultDto))]
[JsonSerializable(typeof(ActivityDetailsDto))]
[JsonSerializable(typeof(SystemInfoDetailsDto))]
[JsonSerializable(typeof(SetPowerPlanRequest))]
[JsonSerializable(typeof(ControlServiceRequest))]
[JsonSerializable(typeof(SetStartupItemEnabledRequest))]
[JsonSerializable(typeof(NetProbeDetailsDto))]
[JsonSerializable(typeof(UpdateNetProbeTargetsRequest))]
[JsonSerializable(typeof(AuditEntryDto))]
[JsonSerializable(typeof(AuditLogListDto))]
[JsonSerializable(typeof(TelemetryHistoryRequest))]
[JsonSerializable(typeof(TelemetryHistoryResponse))]
[JsonSerializable(typeof(ExportTelemetryRequest))]
[JsonSerializable(typeof(ExportTelemetryResponse))]
[JsonSerializable(typeof(AlertEventDto))]
[JsonSerializable(typeof(AlertEventListDto))]
[JsonSerializable(typeof(SimulateAlertMetricRequest))]
[JsonSerializable(typeof(WebMirrorStatusDto))]
[JsonSerializable(typeof(ConfigureAutoStartRequest))]
[JsonSerializable(typeof(ShowNotificationRequest))]
public sealed partial class WinMonJsonContext : JsonSerializerContext
{
}
