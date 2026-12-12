using System.Text.Json;
using WinMon.Contracts.Audit;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;
using WinMon.Contracts.Security;

namespace WinMon.Workers.SystemInfo;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var desc = ModuleCatalog.Get(ModuleId.SystemInfo);
        var cmdArgs = WorkerCommandArgs.Parse(args, desc.PipeName, desc.DefaultSampleMs);

        using var cts = new CancellationTokenSource();
        SupervisorWatchdog.Start(cmdArgs.SupervisorPid, cts);

        var detailsLock = new object();
        var latestDetails = CollectSnapshot();

        void RefreshNow()
        {
            var next = CollectSnapshot();
            lock (detailsLock)
            {
                latestDetails = next;
            }
        }

        var sampleTask = Task.Run(async () =>
        {
            var count = 0;
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(cmdArgs.SampleIntervalMs, cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                RefreshNow();
                count++;
                if (count == 1 || count % 10 == 0)
                {
                    MemoryTrimHelper.TrimCurrentProcessWorkingSet();
                }
            }
        }, CancellationToken.None);

        var pipeTask = PipeServerRunner.RunAsync(cmdArgs.PipeName, (req, _) =>
        {
            switch (req.Command)
            {
                case IpcCommands.Ping:
                    return Task.FromResult(IpcResponse.Ok(
                        ElevationHelper.IsAdministrator() ? "SystemInfo" : "DEGRADED:部分系统控制需管理员权限"));

                case IpcCommands.GetSystemInfoDetails:
                {
                    RefreshNow();
                    SystemInfoDetailsDto copy;
                    lock (detailsLock)
                    {
                        copy = latestDetails;
                    }
                    return Task.FromResult(IpcResponse.Ok(JsonSerializer.Serialize(copy, WinMonJsonContext.Default.SystemInfoDetailsDto)));
                }

                case IpcCommands.SetPowerPlan:
                {
                    var body = string.IsNullOrEmpty(req.PayloadJson)
                        ? null
                        : JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.SetPowerPlanRequest);
                    if (body is null) return Task.FromResult(IpcResponse.Fail("无效请求"));
                    var ok = PowerBatteryCollector.SetActivePlan(body.PlanGuid, out var err);
                    AuditTrail.Record("user", "power_plan", body.PlanGuid, ok ? "Switched power plan" : err, ok ? "success" : "failed");
                    return Task.FromResult(ok ? IpcResponse.Ok() : IpcResponse.Fail(err));
                }

                case IpcCommands.ControlService:
                {
                    var body = string.IsNullOrEmpty(req.PayloadJson)
                        ? null
                        : JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.ControlServiceRequest);
                    if (body is null) return Task.FromResult(IpcResponse.Fail("无效请求"));
                    var isDenied = SafetyPolicy.IsProtectedService(body.ServiceName) &&
                                   !string.Equals(body.Action, "Start", StringComparison.OrdinalIgnoreCase);
                    var ok = SystemCollectors.ControlService(body.ServiceName, body.Action, out var err);
                    AuditTrail.Record(
                        "user",
                        "service_ctrl",
                        body.ServiceName,
                        ok ? body.Action : err,
                        ok ? "success" : (isDenied ? "denied" : "failed"));
                    return Task.FromResult(ok ? IpcResponse.Ok() : IpcResponse.Fail(err));
                }

                case IpcCommands.SetStartupItemEnabled:
                {
                    var body = string.IsNullOrEmpty(req.PayloadJson)
                        ? null
                        : JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.SetStartupItemEnabledRequest);
                    if (body is null) return Task.FromResult(IpcResponse.Fail("无效请求"));
                    var ok = SystemCollectors.SetStartupItemEnabled(body.ItemId, body.Enabled, out var err);
                    AuditTrail.Record("user", "startup_ctrl", body.ItemId, $"Enabled={body.Enabled} {err}".Trim(), ok ? "success" : "failed");
                    return Task.FromResult(ok ? IpcResponse.Ok() : IpcResponse.Fail(err));
                }

                case IpcCommands.Shutdown:
                    cts.Cancel();
                    return Task.FromResult(IpcResponse.Ok());

                default:
                    return Task.FromResult(IpcResponse.Fail($"Unsupported command: {req.Command}"));
            }
        }, cts.Token);

        await Task.WhenAll(sampleTask, pipeTask).ConfigureAwait(false);
        return 0;
    }

    private static SystemInfoDetailsDto CollectSnapshot()
    {
        var (battery, plans) = PowerBatteryCollector.Sample();
        return new SystemInfoDetailsDto(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ElevationHelper.IsAdministrator(),
            battery,
            plans,
            SystemCollectors.SamplePeripherals(),
            SystemCollectors.SampleServices(),
            SystemCollectors.SampleStartupItems(),
            SystemCollectors.SampleRecentErrors());
    }
}
