using System.Diagnostics;
using System.Text.Json;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;

namespace WinMon.Supervisor;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var singleInstance = new Mutex(true, @"Local\WinMon.Supervisor.Instance", out var createdNew);
        if (!createdNew)
        {
            return 0;
        }

        var noTray = args.Any(a => a == "--no-tray");
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        using var snapshotBus = new SharedSnapshotBus(create: true, readOnly: true);
        await using var manager = new ModuleManager();
        await manager.StartEnabledModulesAsync(cts.Token).ConfigureAwait(false);

        using var trayHost = noTray
            ? null
            : new Win32TrayHost(
                snapshotBus,
                manager.GetConfigSnapshot,
                () => LaunchOrActivateUi(overlaysOnly: false),
                enabled =>
                {
                    var cfg = manager.GetConfigSnapshot();
                    cfg.Surfaces.ShowFloatingWidget = enabled;
                    _ = ApplyConfigFromTrayAsync(manager, cfg, cts.Token);
                },
                enabled =>
                {
                    var cfg = manager.GetConfigSnapshot();
                    cfg.Surfaces.ShowTaskbarStrip = enabled;
                    _ = ApplyConfigFromTrayAsync(manager, cfg, cts.Token);
                },
                () =>
                {
                    var cfg = manager.GetConfigSnapshot();
                    cfg.Skin = cfg.Skin switch
                    {
                        SkinId.PrecisionDark => SkinId.CyberCockpit,
                        SkinId.CyberCockpit => SkinId.PrecisionLight,
                        _ => SkinId.PrecisionDark
                    };
                    _ = ApplyConfigFromTrayAsync(manager, cfg, cts.Token);
                },
                () =>
                {
                    _ = NotifyUiShutdownAsync();
                    cts.Cancel();
                });

        var monitorTask = Task.Run(async () =>
        {
            var tickCount = 0;
            while (!cts.IsCancellationRequested)
            {
                await manager.MonitorTickAsync(cts.Token).ConfigureAwait(false);
                tickCount++;
                // Trim WorkingSet after startup JIT settles (~4s) and every ~10s
                if (tickCount == 4 || tickCount % 10 == 0)
                {
                    MemoryTrimHelper.TrimCurrentProcessWorkingSet();
                }

                try
                {
                    await Task.Delay(1000, cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, CancellationToken.None);

        var pipeTask = PipeServerRunner.RunAsync(IpcConstants.SupervisorPipeName, async (req, ct) =>
        {
            switch (req.Command)
            {
                case IpcCommands.Ping:
                    return IpcResponse.Ok("Supervisor");

                case IpcCommands.GetSystemState:
                    var state = manager.GetSystemState();
                    return IpcResponse.Ok(JsonSerializer.Serialize(state, WinMonJsonContext.Default.SystemStateDto));

                case IpcCommands.SetModuleEnabled:
                {
                    if (string.IsNullOrEmpty(req.PayloadJson))
                        return IpcResponse.Fail("Missing payload");
                    var body = JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.SetModuleEnabledRequest);
                    if (body is null)
                        return IpcResponse.Fail("Invalid payload");
                    var status = await manager.SetModuleEnabledAsync(body.ModuleId, body.Enabled, ct).ConfigureAwait(false);
                    if (!body.Enabled)
                    {
                        _ = Task.Run(async () =>
                        {
                            await Task.Delay(500).ConfigureAwait(false);
                            MemoryTrimHelper.TrimCurrentProcessWorkingSet();
                        });
                    }
                    return IpcResponse.Ok(JsonSerializer.Serialize(status, WinMonJsonContext.Default.ModuleStatusDto));
                }

                case IpcCommands.SetUiPresence:
                {
                    if (!string.IsNullOrEmpty(req.PayloadJson))
                    {
                        var body = JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.SetUiPresenceRequest);
                        if (body is not null)
                        {
                            await manager.SetUiPresenceAsync(body.DashboardOpen, ct).ConfigureAwait(false);
                        }
                    }
                    return IpcResponse.Ok();
                }

                case IpcCommands.UpdateConfig:
                {
                    if (string.IsNullOrEmpty(req.PayloadJson))
                        return IpcResponse.Fail("Missing payload");
                    var cfg = JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.AppConfig);
                    if (cfg is null)
                        return IpcResponse.Fail("Invalid config");
                    await manager.UpdateConfigAsync(cfg, ct).ConfigureAwait(false);
                    trayHost?.SetVisible(cfg.Surfaces.ShowTray);
                    return IpcResponse.Ok();
                }

                case IpcCommands.GetCoreDetails:
                    return await manager.ProxyToWorkerAsync(ModuleId.CorePerf, req, ct).ConfigureAwait(false);

                case IpcCommands.GetHardwareDetails:
                case IpcCommands.ApplyFanConfig:
                case IpcCommands.SetFanProfile:
                case IpcCommands.RestoreFanDefaults:
                case IpcCommands.SimulateOverheatTest:
                    return await manager.ProxyToWorkerAsync(ModuleId.Hardware, req, ct).ConfigureAwait(false);

                case IpcCommands.GetProcessNetDetails:
                case IpcCommands.SetProcessNetActiveView:
                case IpcCommands.KillProcess:
                case IpcCommands.SetProcessPriority:
                case IpcCommands.CloseTcpConnection:
                case IpcCommands.SetAppFirewallBlock:
                case IpcCommands.SetNicEnabled:
                case IpcCommands.CleanMemory:
                    return await manager.ProxyToWorkerAsync(ModuleId.ProcessNet, req, ct).ConfigureAwait(false);

                case IpcCommands.GetActivityDetails:
                    return await manager.ProxyToWorkerAsync(ModuleId.Activity, req, ct).ConfigureAwait(false);

                case IpcCommands.GetSystemInfoDetails:
                case IpcCommands.SetPowerPlan:
                case IpcCommands.ControlService:
                case IpcCommands.SetStartupItemEnabled:
                    return await manager.ProxyToWorkerAsync(ModuleId.SystemInfo, req, ct).ConfigureAwait(false);

                case IpcCommands.GetNetProbeDetails:
                case IpcCommands.UpdateNetProbeTargets:
                    return await manager.ProxyToWorkerAsync(ModuleId.NetProbe, req, ct).ConfigureAwait(false);

                case IpcCommands.QueryTelemetryHistory:
                case IpcCommands.ExportTelemetry:
                case IpcCommands.TriggerTelemetryRollup:
                    return await manager.ProxyToWorkerAsync(ModuleId.Telemetry, req, ct).ConfigureAwait(false);

                case IpcCommands.GetAlertEvents:
                case IpcCommands.SimulateAlertMetric:
                case IpcCommands.TestWebhook:
                    return await manager.ProxyToWorkerAsync(ModuleId.Automation, req, ct).ConfigureAwait(false);

                case IpcCommands.GetWebMirrorStatus:
                    return await manager.ProxyToWorkerAsync(ModuleId.WebMirror, req, ct).ConfigureAwait(false);

                case IpcCommands.RegenerateWebMirrorToken:
                {
                    var token = await manager.RegenerateWebMirrorTokenAsync(ct).ConfigureAwait(false);
                    return IpcResponse.Ok(token);
                }

                case IpcCommands.ConfigureAutoStart:
                {
                    var body = string.IsNullOrEmpty(req.PayloadJson)
                        ? null
                        : JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.ConfigureAutoStartRequest);
                    if (body is null) return IpcResponse.Fail("无效请求");
                    var ok = ConfigureScheduledAutoStart(body.Enable, out var err);
                    return ok ? IpcResponse.Ok() : IpcResponse.Fail(err);
                }

                case IpcCommands.GetAuditLogs:
                {
                    var entries = WinMon.Contracts.Audit.AuditTrail.ReadRecent(200);
                    return IpcResponse.Ok(JsonSerializer.Serialize(new AuditLogListDto(entries), WinMonJsonContext.Default.AuditLogListDto));
                }

                case IpcCommands.ShowNotification:
                {
                    if (string.IsNullOrEmpty(req.PayloadJson))
                        return IpcResponse.Fail("Missing payload");
                    var body = JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.ShowNotificationRequest);
                    if (body is null)
                        return IpcResponse.Fail("Invalid payload");
                    trayHost?.ShowBalloon(body.Title, body.Message, body.Severity);
                    return IpcResponse.Ok();
                }

                case IpcCommands.ShutdownAll:
                    _ = Task.Run(async () =>
                    {
                        await NotifyUiShutdownAsync().ConfigureAwait(false);
                        await Task.Delay(80).ConfigureAwait(false);
                        cts.Cancel();
                    }, CancellationToken.None);
                    return IpcResponse.Ok();

                default:
                    return IpcResponse.Fail($"Unknown command: {req.Command}");
            }
        }, cts.Token);

        await Task.WhenAll(monitorTask, pipeTask).ConfigureAwait(false);
        await manager.StopAllAsync().ConfigureAwait(false);
        return 0;
    }

    private static async Task ApplyConfigFromTrayAsync(ModuleManager manager, AppConfig cfg, CancellationToken ct)
    {
        await manager.UpdateConfigAsync(cfg, ct).ConfigureAwait(false);

        var uiNotified = false;
        try
        {
            var resp = await PipeFraming.SendRequestAsync(IpcConstants.UiPipeName, new IpcRequest(IpcCommands.ReloadConfig), 300, ct).ConfigureAwait(false);
            uiNotified = resp.Success;
        }
        catch
        {
            // UI not running
        }

        if (!uiNotified && (cfg.Surfaces.ShowFloatingWidget || cfg.Surfaces.ShowTaskbarStrip || cfg.Surfaces.ShowGameHud))
        {
            LaunchOrActivateUi(overlaysOnly: true);
        }
    }

    private static void LaunchOrActivateUi(bool overlaysOnly)
    {
        if (!overlaysOnly)
        {
            try
            {
                var resp = PipeFraming.SendRequestAsync(IpcConstants.UiPipeName, new IpcRequest(IpcCommands.ShowDashboard), 300)
                    .GetAwaiter().GetResult();
                if (resp.Success) return;
            }
            catch
            {
                // UI not running; spawn below
            }
        }

        var uiExe = Path.Combine(AppContext.BaseDirectory, "WinMon.UI.exe");
        if (!File.Exists(uiExe)) return;

        Process.Start(new ProcessStartInfo
        {
            FileName = uiExe,
            Arguments = overlaysOnly ? "--overlays-only" : string.Empty,
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false
        });
    }

    private static async Task NotifyUiShutdownAsync()
    {
        try
        {
            await PipeFraming.SendRequestAsync(IpcConstants.UiPipeName, new IpcRequest(IpcCommands.Shutdown), 250).ConfigureAwait(false);
        }
        catch
        {
            // UI not running
        }
    }

    private static bool ConfigureScheduledAutoStart(bool enable, out string error)
    {
        error = string.Empty;
        const string taskName = "WindowsMonitor_AutoStart";
        var supExe = Path.Combine(AppContext.BaseDirectory, "WinMon.Supervisor.exe");

        var args = enable
            ? $"/Create /F /TN \"{taskName}\" /SC ONLOGON /TR \"\\\"{supExe}\\\"\" /RL HIGHEST"
            : $"/Delete /F /TN \"{taskName}\"";

        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            p?.WaitForExit(5000);
            var ok = p is { ExitCode: 0 } || (!enable && p is { ExitCode: 1 });
            if (!ok) error = "计划任务配置失败，请确认管理员权限";
            WinMon.Contracts.Audit.AuditTrail.Record("user", "autostart_config", taskName, $"Enable={enable}", ok ? "success" : "failed");
            return ok;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            WinMon.Contracts.Audit.AuditTrail.Record("user", "autostart_config", taskName, ex.Message, "failed");
            return false;
        }
    }
}
