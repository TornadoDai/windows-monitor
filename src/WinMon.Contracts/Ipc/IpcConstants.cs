namespace WinMon.Contracts.Ipc;

public static class IpcConstants
{
    public const string SupervisorPipeName = "WinMon.Control.Supervisor";
    public const string UiPipeName = "WinMon.Control.UI";
    public const string SnapshotMmfName = "WinMon.Telemetry.Snapshot.v1";
    public const int SnapshotMmfCapacity = 65536;
    public const int CorePerfOffset = 0;
    public const int HardwareOffset = 4096;
    public const int CorePerfMaxCores = 64;
    public const int PipeConnectTimeoutMs = 2500;
}
