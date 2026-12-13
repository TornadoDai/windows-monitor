using System.Text.Json.Serialization;

namespace WinMon.Workers.WebMirror;

internal sealed record AuthRequest(string? Token);

internal sealed record AuthResultDto(bool Authenticated);

internal sealed record ErrorResponseDto(string Error, int? RetryAfter = null);

internal sealed record AuthRevokedEventDto(string Reason);

internal sealed record WebMirrorSnapshotDto(
    string Skin,
    string Host,
    long Ts,
    long UptimeSec,
    double Cpu,
    double CpuUser,
    double CpuKernel,
    double Freq,
    int CoreCount,
    double[] Cores,
    double MemPct,
    double MemUsedGb,
    double MemTotalGb,
    double MemAvailGb,
    double MemCommitGb,
    double Gpu,
    double VramUsedGb,
    double VramTotalGb,
    double VramPct,
    ulong DiskReadBps,
    ulong DiskWriteBps,
    double DiskActive,
    ulong RxBps,
    ulong TxBps,
    double RxTotalGb,
    double TxTotalGb,
    double CpuTemp,
    double GpuTemp,
    double GpuHotspot,
    double MoboTemp,
    double StorageTemp,
    double CpuPowerW,
    double GpuPowerW,
    double CpuVoltV,
    double FanRpm,
    double GpuFanRpm,
    bool HwDegraded,
    bool FanControl,
    bool Overheat,
    int Clients);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(AuthRequest))]
[JsonSerializable(typeof(AuthResultDto))]
[JsonSerializable(typeof(ErrorResponseDto))]
[JsonSerializable(typeof(AuthRevokedEventDto))]
[JsonSerializable(typeof(WebMirrorSnapshotDto))]
internal sealed partial class WebMirrorJsonContext : JsonSerializerContext
{
}
