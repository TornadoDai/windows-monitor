using System.Runtime.InteropServices;

namespace WinMon.Contracts.Ipc;

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public unsafe struct CorePerfSnapshot
{
    public long Sequence;
    public long TimestampUtcMs;
    public float CpuTotalPercent;
    public float CpuKernelPercent;
    public float CpuUserPercent;
    public float CpuFrequencyMhz;
    public int CoreCount;
    public fixed float CoreLoads[IpcConstants.CorePerfMaxCores];
    public ulong MemTotalBytes;
    public ulong MemUsedBytes;
    public ulong MemAvailableBytes;
    public ulong MemCommitBytes;
    public ulong MemStandbyBytes;
    public ulong DiskReadBytesPerSec;
    public ulong DiskWriteBytesPerSec;
    public float DiskActivePercent;
    public ulong NetRxBytesPerSec;
    public ulong NetTxBytesPerSec;
    public ulong NetTotalRxBytes;
    public ulong NetTotalTxBytes;
    public float Gpu3DPercent;
    public ulong GpuVramUsedBytes;
    public ulong GpuVramTotalBytes;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct HardwareSnapshot
{
    public long Sequence;
    public long TimestampUtcMs;
    public int IsDegraded;
    public float CpuPackageTempC;
    public float GpuCoreTempC;
    public float GpuHotspotTempC;
    public float MotherboardTempC;
    public float StorageMaxTempC;
    public float CpuPackagePowerW;
    public float GpuPowerW;
    public float CpuVoltageV;
    public float PrimaryFanRpm;
    public float GpuFanRpm;
    public int SensorCount;
    public int FanControlActive;
    public int OverheatOverrideActive;
}
