using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using WinMon.Contracts.Config;
using WinMon.Contracts.Hardware;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;

namespace WinMon.UI.Services;

public sealed class SupervisorClient : IDisposable
{
    private SharedSnapshotBus? _bus;

    public bool EnsureSupervisorRunning()
    {
        try
        {
            var resp = PipeFraming.SendRequestAsync(IpcConstants.SupervisorPipeName, new IpcRequest(IpcCommands.Ping), 250)
                .GetAwaiter().GetResult();
            if (resp.Success)
            {
                EnsureBus();
                return true;
            }
        }
        catch { }

        var supPath = Path.Combine(AppContext.BaseDirectory, "WinMon.Supervisor.exe");
        if (!File.Exists(supPath))
            return false;

        Process.Start(new ProcessStartInfo
        {
            FileName = supPath,
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        });

        for (var i = 0; i < 20; i++)
        {
            Thread.Sleep(150);
            try
            {
                var ping = PipeFraming.SendRequestAsync(IpcConstants.SupervisorPipeName, new IpcRequest(IpcCommands.Ping), 250)
                    .GetAwaiter().GetResult();
                if (ping.Success)
                {
                    EnsureBus();
                    return true;
                }
            }
            catch { }
        }
        return false;
    }

    private void EnsureBus()
    {
        if (_bus is not null) return;
        try
        {
            _bus = new SharedSnapshotBus(create: false, readOnly: true);
        }
        catch (FileNotFoundException)
        {
            try
            {
                // Supervisor may still be initializing the MMF; create section with ReadWrite max
                // protection while keeping only a Read handle & Read view for this UI client.
                _bus = new SharedSnapshotBus(create: true, readOnly: true);
            }
            catch
            {
                // Retry cleanly on next telemetry tick
            }
        }
        catch
        {
            // Retry cleanly if MMF is temporarily unavailable
        }
    }

    public bool TryReadSnapshots(out CorePerfSnapshot core, out HardwareSnapshot hw)
    {
        EnsureBus();
        core = default;
        hw = default;
        if (_bus is null) return false;
        var hasCore = _bus.TryReadCorePerf(out core);
        var hasHw = _bus.TryReadHardware(out hw);
        return hasCore || hasHw;
    }

    public Task<SystemStateDto?> GetSystemStateAsync(CancellationToken ct = default)
        => QueryAsync(IpcCommands.GetSystemState, WinMonJsonContext.Default.SystemStateDto, 1200, ct);

    public async Task<ModuleStatusDto?> SetModuleEnabledAsync(ModuleId id, bool enabled, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(new SetModuleEnabledRequest(id, enabled), WinMonJsonContext.Default.SetModuleEnabledRequest);
        var resp = await SendRawAsync(IpcCommands.SetModuleEnabled, payload, 3500, ct).ConfigureAwait(false);
        return resp.Success && !string.IsNullOrEmpty(resp.PayloadJson)
            ? JsonSerializer.Deserialize(resp.PayloadJson, WinMonJsonContext.Default.ModuleStatusDto)
            : null;
    }

    public Task SetUiPresenceAsync(bool dashboardOpen)
    {
        var payload = JsonSerializer.Serialize(new SetUiPresenceRequest(dashboardOpen), WinMonJsonContext.Default.SetUiPresenceRequest);
        return SendRawAsync(IpcCommands.SetUiPresence, payload, 500);
    }

    public Task UpdateConfigAsync(AppConfig config)
    {
        var payload = JsonSerializer.Serialize(config, WinMonJsonContext.Default.AppConfig);
        return SendRawAsync(IpcCommands.UpdateConfig, payload, 1500);
    }

    public Task<CoreDetailsDto?> GetCoreDetailsAsync(CancellationToken ct = default)
        => QueryAsync(IpcCommands.GetCoreDetails, WinMonJsonContext.Default.CoreDetailsDto, 1200, ct);

    public Task<HardwareDetailsDto?> GetHardwareDetailsAsync(CancellationToken ct = default)
        => QueryAsync(IpcCommands.GetHardwareDetails, WinMonJsonContext.Default.HardwareDetailsDto, 1500, ct);

    public Task<IpcResponse> ApplyFanConfigAsync(FanControlConfig config)
        => SendRawAsync(IpcCommands.ApplyFanConfig, JsonSerializer.Serialize(config, WinMonJsonContext.Default.FanControlConfig), 1500);

    public Task<IpcResponse> SetFanProfileAsync(string profileName)
        => SendRawAsync(IpcCommands.SetFanProfile, JsonSerializer.Serialize(new SetFanProfileRequest(profileName), WinMonJsonContext.Default.SetFanProfileRequest), 1500);

    public Task<IpcResponse> RestoreFanDefaultsAsync()
        => SendRawAsync(IpcCommands.RestoreFanDefaults, null, 1500);

    public Task<ProcessNetDetailsDto?> GetProcessNetDetailsAsync(CancellationToken ct = default)
        => QueryAsync(IpcCommands.GetProcessNetDetails, WinMonJsonContext.Default.ProcessNetDetailsDto, 2500, ct);

    public Task SetProcessNetActiveViewAsync(bool active)
        => SendRawAsync(IpcCommands.SetProcessNetActiveView, JsonSerializer.Serialize(new SetProcessNetActiveViewRequest(active), WinMonJsonContext.Default.SetProcessNetActiveViewRequest), 500);

    public Task<IpcResponse> KillProcessAsync(int pid, bool includeTree)
        => SendRawAsync(IpcCommands.KillProcess, JsonSerializer.Serialize(new KillProcessRequest(pid, includeTree), WinMonJsonContext.Default.KillProcessRequest), 2000);

    public Task<IpcResponse> CloseTcpConnectionAsync(string localIp, int localPort, string remoteIp, int remotePort)
        => SendRawAsync(IpcCommands.CloseTcpConnection, JsonSerializer.Serialize(new CloseTcpConnectionRequest(localIp, localPort, remoteIp, remotePort), WinMonJsonContext.Default.CloseTcpConnectionRequest), 1500);

    public Task<IpcResponse> SetAppFirewallBlockAsync(string exePath, bool block)
        => SendRawAsync(IpcCommands.SetAppFirewallBlock, JsonSerializer.Serialize(new SetAppFirewallBlockRequest(exePath, block), WinMonJsonContext.Default.SetAppFirewallBlockRequest), 2500);

    public Task<IpcResponse> SetNicEnabledAsync(string interfaceName, bool enabled)
        => SendRawAsync(IpcCommands.SetNicEnabled, JsonSerializer.Serialize(new SetNicEnabledRequest(interfaceName, enabled), WinMonJsonContext.Default.SetNicEnabledRequest), 5000);

    public async Task<CleanMemoryResultDto?> CleanMemoryAsync()
    {
        var resp = await SendRawAsync(IpcCommands.CleanMemory, null, 5000).ConfigureAwait(false);
        return resp.Success && !string.IsNullOrEmpty(resp.PayloadJson)
            ? JsonSerializer.Deserialize(resp.PayloadJson, WinMonJsonContext.Default.CleanMemoryResultDto)
            : null;
    }

    public Task<ActivityDetailsDto?> GetActivityDetailsAsync(CancellationToken ct = default)
        => QueryAsync(IpcCommands.GetActivityDetails, WinMonJsonContext.Default.ActivityDetailsDto, 1500, ct);

    public Task<SystemInfoDetailsDto?> GetSystemInfoDetailsAsync(CancellationToken ct = default)
        => QueryAsync(IpcCommands.GetSystemInfoDetails, WinMonJsonContext.Default.SystemInfoDetailsDto, 3000, ct);

    public Task<IpcResponse> SetPowerPlanAsync(string planGuid)
        => SendRawAsync(IpcCommands.SetPowerPlan, JsonSerializer.Serialize(new SetPowerPlanRequest(planGuid), WinMonJsonContext.Default.SetPowerPlanRequest), 2000);

    public Task<IpcResponse> ControlServiceAsync(string serviceName, string action)
        => SendRawAsync(IpcCommands.ControlService, JsonSerializer.Serialize(new ControlServiceRequest(serviceName, action), WinMonJsonContext.Default.ControlServiceRequest), 8000);

    public Task<IpcResponse> SetStartupItemEnabledAsync(string itemId, bool enabled)
        => SendRawAsync(IpcCommands.SetStartupItemEnabled, JsonSerializer.Serialize(new SetStartupItemEnabledRequest(itemId, enabled), WinMonJsonContext.Default.SetStartupItemEnabledRequest), 2000);

    public Task<NetProbeDetailsDto?> GetNetProbeDetailsAsync(CancellationToken ct = default)
        => QueryAsync(IpcCommands.GetNetProbeDetails, WinMonJsonContext.Default.NetProbeDetailsDto, 2000, ct);

    public Task<IpcResponse> UpdateNetProbeTargetsAsync(List<NetProbeTargetConfig> targets)
        => SendRawAsync(IpcCommands.UpdateNetProbeTargets, JsonSerializer.Serialize(new UpdateNetProbeTargetsRequest(targets), WinMonJsonContext.Default.UpdateNetProbeTargetsRequest), 2500);

    public Task<TelemetryHistoryResponse?> QueryTelemetryHistoryAsync(TelemetryHistoryRequest req)
        => QueryWithPayloadAsync(IpcCommands.QueryTelemetryHistory, JsonSerializer.Serialize(req, WinMonJsonContext.Default.TelemetryHistoryRequest), WinMonJsonContext.Default.TelemetryHistoryResponse, 3000);

    public Task<ExportTelemetryResponse?> ExportTelemetryAsync(ExportTelemetryRequest req)
        => QueryWithPayloadAsync(IpcCommands.ExportTelemetry, JsonSerializer.Serialize(req, WinMonJsonContext.Default.ExportTelemetryRequest), WinMonJsonContext.Default.ExportTelemetryResponse, 5000);

    public Task<IpcResponse> TriggerTelemetryRollupAsync()
        => SendRawAsync(IpcCommands.TriggerTelemetryRollup, null, 3000);

    public Task<AlertEventListDto?> GetAlertEventsAsync()
        => QueryAsync(IpcCommands.GetAlertEvents, WinMonJsonContext.Default.AlertEventListDto, 1500, CancellationToken.None);

    public Task<AuditLogListDto?> GetAuditLogsAsync()
        => QueryAsync(IpcCommands.GetAuditLogs, WinMonJsonContext.Default.AuditLogListDto, 1500, CancellationToken.None);

    public Task<IpcResponse> TestWebhookAsync()
        => SendRawAsync(IpcCommands.TestWebhook, null, 5000);

    public Task<WebMirrorStatusDto?> GetWebMirrorStatusAsync()
        => QueryAsync(IpcCommands.GetWebMirrorStatus, WinMonJsonContext.Default.WebMirrorStatusDto, 1500, CancellationToken.None);

    public Task<IpcResponse> RegenerateWebMirrorTokenAsync()
        => SendRawAsync(IpcCommands.RegenerateWebMirrorToken, null, 4000);

    public Task<IpcResponse> ConfigureAutoStartAsync(bool enable)
        => SendRawAsync(IpcCommands.ConfigureAutoStart, JsonSerializer.Serialize(new ConfigureAutoStartRequest(enable), WinMonJsonContext.Default.ConfigureAutoStartRequest), 5000);

    public Task ShutdownSupervisorAsync() => SendRawAsync(IpcCommands.ShutdownAll, null, 1000);

    private static async Task<T?> QueryWithPayloadAsync<T>(string command, string payloadJson, JsonTypeInfo<T> typeInfo, int timeoutMs)
    {
        var resp = await SendRawAsync(command, payloadJson, timeoutMs).ConfigureAwait(false);
        if (resp.Success && !string.IsNullOrEmpty(resp.PayloadJson))
        {
            return JsonSerializer.Deserialize(resp.PayloadJson, typeInfo);
        }
        return default;
    }

    private static async Task<T?> QueryAsync<T>(string command, JsonTypeInfo<T> typeInfo, int timeoutMs, CancellationToken ct)
    {
        var resp = await SendRawAsync(command, null, timeoutMs, ct).ConfigureAwait(false);
        if (resp.Success && !string.IsNullOrEmpty(resp.PayloadJson))
        {
            return JsonSerializer.Deserialize(resp.PayloadJson, typeInfo);
        }
        return default;
    }

    private static async Task<IpcResponse> SendRawAsync(string command, string? payloadJson, int timeoutMs, CancellationToken ct = default)
    {
        try
        {
            return await PipeFraming.SendRequestAsync(
                IpcConstants.SupervisorPipeName,
                new IpcRequest(command, payloadJson),
                timeoutMs,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return IpcResponse.Fail(ex.Message);
        }
    }

    public void Dispose()
    {
        _bus?.Dispose();
        _bus = null;
    }
}
