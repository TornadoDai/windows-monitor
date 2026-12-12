namespace WinMon.Contracts.Modules;

public enum ModuleId
{
    CorePerf = 0,
    Hardware = 1,
    ProcessNet = 2,
    Activity = 3,
    SystemInfo = 4,
    NetProbe = 5,
    Telemetry = 6,
    Automation = 7,
    WebMirror = 8
}

public enum ModuleState
{
    Disabled = 0,
    Starting = 1,
    Running = 2,
    Degraded = 3,
    Stopping = 4,
    Faulted = 5
}

public sealed record ModuleDescriptor(
    ModuleId Id,
    string ExecutableName,
    string PipeName,
    bool RequiresAdmin,
    bool DefaultEnabled,
    int DefaultSampleMs,
    int ImplementedMilestone);

public static class ModuleCatalog
{
    public static IReadOnlyList<ModuleDescriptor> All { get; } =
    [
        new(ModuleId.CorePerf, "WinMon.Workers.CorePerf.exe", "WinMon.Control.Worker.CorePerf", false, true, 1000, 1),
        new(ModuleId.Hardware, "WinMon.Workers.Hardware.exe", "WinMon.Control.Worker.Hardware", true, false, 2000, 1),
        new(ModuleId.ProcessNet, "WinMon.Workers.ProcessNet.exe", "WinMon.Control.Worker.ProcessNet", true, false, 2000, 2),
        new(ModuleId.Activity, "WinMon.Workers.Activity.exe", "WinMon.Control.Worker.Activity", false, false, 10000, 2),
        new(ModuleId.SystemInfo, "WinMon.Workers.System.exe", "WinMon.Control.Worker.SystemInfo", true, false, 15000, 2),
        new(ModuleId.NetProbe, "WinMon.Workers.NetProbe.exe", "WinMon.Control.Worker.NetProbe", false, false, 3000, 2),
        new(ModuleId.Telemetry, "WinMon.Workers.Telemetry.exe", "WinMon.Control.Worker.Telemetry", false, false, 1000, 3),
        new(ModuleId.Automation, "WinMon.Workers.Automation.exe", "WinMon.Control.Worker.Automation", true, false, 1000, 3),
        new(ModuleId.WebMirror, "WinMon.Workers.WebMirror.exe", "WinMon.Control.Worker.WebMirror", false, false, 1000, 3)
    ];

    public static ModuleDescriptor Get(ModuleId id)
        => All.First(x => x.Id == id);
}

public sealed record ModuleStatusDto(
    ModuleId ModuleId,
    ModuleState State,
    bool Enabled,
    int Pid,
    long WorkingSetBytes,
    long PrivateMemoryBytes,
    double CpuPercent,
    int SampleIntervalMs,
    string StatusMessage,
    long LastHeartbeatUtcMs);
