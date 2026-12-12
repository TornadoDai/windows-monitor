using System.Text.Json.Serialization;
using WinMon.Contracts.Config;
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
    IReadOnlyList<NetworkAdapterDto> Adapters);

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
    IReadOnlyList<FanChannelDto> Fans);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = false)]
[JsonSerializable(typeof(AppConfig))]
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
public sealed partial class WinMonJsonContext : JsonSerializerContext
{
}
