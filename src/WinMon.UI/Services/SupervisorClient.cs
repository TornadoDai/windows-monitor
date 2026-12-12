using System.Diagnostics;
using System.IO;
using System.Text.Json;
using WinMon.Contracts.Config;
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
        catch
        {
            // Not running yet
        }

        var supPath = Path.Combine(AppContext.BaseDirectory, "WinMon.Supervisor.exe");
        if (!File.Exists(supPath))
        {
            return false;
        }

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
            catch
            {
                // Wait for pipe
            }
        }
        return false;
    }

    private void EnsureBus()
    {
        _bus ??= new SharedSnapshotBus(create: true);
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

    public async Task<SystemStateDto?> GetSystemStateAsync(CancellationToken ct = default)
    {
        try
        {
            var resp = await PipeFraming.SendRequestAsync(
                IpcConstants.SupervisorPipeName,
                new IpcRequest(IpcCommands.GetSystemState),
                1200,
                ct).ConfigureAwait(false);
            if (resp.Success && !string.IsNullOrEmpty(resp.PayloadJson))
            {
                return JsonSerializer.Deserialize(resp.PayloadJson, WinMonJsonContext.Default.SystemStateDto);
            }
        }
        catch
        {
            // Supervisor temporarily unreachable
        }
        return null;
    }

    public async Task<ModuleStatusDto?> SetModuleEnabledAsync(ModuleId id, bool enabled, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(new SetModuleEnabledRequest(id, enabled), WinMonJsonContext.Default.SetModuleEnabledRequest);
        var resp = await PipeFraming.SendRequestAsync(
            IpcConstants.SupervisorPipeName,
            new IpcRequest(IpcCommands.SetModuleEnabled, payload),
            3500,
            ct).ConfigureAwait(false);
        if (resp.Success && !string.IsNullOrEmpty(resp.PayloadJson))
        {
            return JsonSerializer.Deserialize(resp.PayloadJson, WinMonJsonContext.Default.ModuleStatusDto);
        }
        return null;
    }

    public async Task SetUiPresenceAsync(bool dashboardOpen)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new SetUiPresenceRequest(dashboardOpen), WinMonJsonContext.Default.SetUiPresenceRequest);
            await PipeFraming.SendRequestAsync(
                IpcConstants.SupervisorPipeName,
                new IpcRequest(IpcCommands.SetUiPresence, payload),
                500).ConfigureAwait(false);
        }
        catch
        {
            // Ignore transient
        }
    }

    public async Task UpdateConfigAsync(AppConfig config)
    {
        try
        {
            var payload = JsonSerializer.Serialize(config, WinMonJsonContext.Default.AppConfig);
            await PipeFraming.SendRequestAsync(
                IpcConstants.SupervisorPipeName,
                new IpcRequest(IpcCommands.UpdateConfig, payload),
                1200).ConfigureAwait(false);
        }
        catch
        {
            // Ignore transient
        }
    }

    public async Task<CoreDetailsDto?> GetCoreDetailsAsync(CancellationToken ct = default)
    {
        try
        {
            var resp = await PipeFraming.SendRequestAsync(
                IpcConstants.SupervisorPipeName,
                new IpcRequest(IpcCommands.GetCoreDetails),
                1200,
                ct).ConfigureAwait(false);
            if (resp.Success && !string.IsNullOrEmpty(resp.PayloadJson))
            {
                return JsonSerializer.Deserialize(resp.PayloadJson, WinMonJsonContext.Default.CoreDetailsDto);
            }
        }
        catch
        {
            // Ignore
        }
        return null;
    }

    public async Task<HardwareDetailsDto?> GetHardwareDetailsAsync(CancellationToken ct = default)
    {
        try
        {
            var resp = await PipeFraming.SendRequestAsync(
                IpcConstants.SupervisorPipeName,
                new IpcRequest(IpcCommands.GetHardwareDetails),
                1500,
                ct).ConfigureAwait(false);
            if (resp.Success && !string.IsNullOrEmpty(resp.PayloadJson))
            {
                return JsonSerializer.Deserialize(resp.PayloadJson, WinMonJsonContext.Default.HardwareDetailsDto);
            }
        }
        catch
        {
            // Ignore
        }
        return null;
    }

    public async Task ShutdownSupervisorAsync()
    {
        try
        {
            await PipeFraming.SendRequestAsync(
                IpcConstants.SupervisorPipeName,
                new IpcRequest(IpcCommands.ShutdownAll),
                1000).ConfigureAwait(false);
        }
        catch
        {
            // Ignore
        }
    }

    public void Dispose()
    {
        _bus?.Dispose();
        _bus = null;
    }
}
