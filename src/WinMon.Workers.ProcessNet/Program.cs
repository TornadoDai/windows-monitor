using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.Json;
using WinMon.Contracts.Audit;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;
using WinMon.Contracts.Security;

namespace WinMon.Workers.ProcessNet;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var desc = ModuleCatalog.Get(ModuleId.ProcessNet);
        var cmdArgs = WorkerCommandArgs.Parse(args, desc.PipeName, desc.DefaultSampleMs);
        var activeView = false;

        using var cts = new CancellationTokenSource();
        SupervisorWatchdog.Start(cmdArgs.SupervisorPid, cts);

        var collector = new ProcessCollector();
        var detailsLock = new object();
        var latestDetails = new ProcessNetDetailsDto(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ElevationHelper.IsAdministrator(),
            [],
            [],
            [],
            []);
        long lastRefreshTickMs = 0;
        using var refreshSignal = new SemaphoreSlim(0, 1);

        void TriggerRefresh()
        {
            if (refreshSignal.CurrentCount == 0)
            {
                try
                {
                    refreshSignal.Release();
                }
                catch (SemaphoreFullException)
                {
                    // Refresh already signaled
                }
                catch (ObjectDisposedException)
                {
                    // Worker shutting down
                }
            }
        }

        bool IsSnapshotStale()
        {
            var lastTick = Volatile.Read(ref lastRefreshTickMs);
            return lastTick == 0 || (Environment.TickCount64 - lastTick) >= cmdArgs.SampleIntervalMs;
        }

        void RefreshOnce()
        {
            var blocked = FirewallControl.GetBlockedApps();
            var blockedSet = new HashSet<string>(
                blocked.Where(b => b.Enabled && !string.IsNullOrEmpty(b.ExePath)).Select(b => b.ExePath),
                StringComparer.OrdinalIgnoreCase);

            var procs = collector.Sample(blockedSet, out var pidNames);
            var conns = TcpUdpCollector.Sample(pidNames);
            var adapters = ReadAdapters();

            var dto = new ProcessNetDetailsDto(
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                ElevationHelper.IsAdministrator(),
                procs.Take(200).ToList(),
                conns.Take(250).ToList(),
                blocked,
                adapters);

            lock (detailsLock)
            {
                latestDetails = dto;
            }
            Volatile.Write(ref lastRefreshTickMs, Environment.TickCount64);
        }

        var sampleTask = Task.Run(async () =>
        {
            var count = 0;
            while (!cts.IsCancellationRequested)
            {
                if (Volatile.Read(ref activeView) || count == 0)
                {
                    try
                    {
                        RefreshOnce();
                    }
                    catch
                    {
                        // Keep background sampler alive across transient enumeration failures
                    }
                }

                count++;
                if (count == 2 || count % 15 == 0)
                {
                    MemoryTrimHelper.TrimCurrentProcessWorkingSet();
                }

                var delayMs = Volatile.Read(ref activeView) ? cmdArgs.SampleIntervalMs : 10000;
                try
                {
                    await refreshSignal.WaitAsync(delayMs, cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, CancellationToken.None);

        var pipeTask = PipeServerRunner.RunAsync(cmdArgs.PipeName, (req, _) =>
        {
            switch (req.Command)
            {
                case IpcCommands.Ping:
                    return Task.FromResult(IpcResponse.Ok(
                        ElevationHelper.IsAdministrator() ? "ProcessNet" : "DEGRADED:部分控制需管理员权限"));

                case IpcCommands.SetProcessNetActiveView:
                {
                    if (!string.IsNullOrEmpty(req.PayloadJson))
                    {
                        var body = JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.SetProcessNetActiveViewRequest);
                        if (body is not null)
                        {
                            var wasActive = Volatile.Read(ref activeView);
                            Volatile.Write(ref activeView, body.Active);
                            if (body.Active && (!wasActive || IsSnapshotStale()))
                            {
                                TriggerRefresh();
                            }
                        }
                    }
                    return Task.FromResult(IpcResponse.Ok());
                }

                case IpcCommands.GetProcessNetDetails:
                {
                    var wasActive = Volatile.Read(ref activeView);
                    Volatile.Write(ref activeView, true);
                    if (!wasActive || IsSnapshotStale())
                    {
                        TriggerRefresh();
                    }

                    ProcessNetDetailsDto copy;
                    lock (detailsLock)
                    {
                        copy = latestDetails;
                    }
                    return Task.FromResult(IpcResponse.Ok(JsonSerializer.Serialize(copy, WinMonJsonContext.Default.ProcessNetDetailsDto)));
                }

                case IpcCommands.KillProcess:
                {
                    var resp = HandleKillProcess(req.PayloadJson);
                    if (resp.Success) TriggerRefresh();
                    return Task.FromResult(resp);
                }

                case IpcCommands.SetProcessPriority:
                    return Task.FromResult(HandleSetPriority(req.PayloadJson));

                case IpcCommands.CloseTcpConnection:
                {
                    var resp = HandleCloseTcp(req.PayloadJson);
                    if (resp.Success) TriggerRefresh();
                    return Task.FromResult(resp);
                }

                case IpcCommands.SetAppFirewallBlock:
                {
                    var resp = HandleFirewallBlock(req.PayloadJson);
                    if (resp.Success) TriggerRefresh();
                    return Task.FromResult(resp);
                }

                case IpcCommands.SetNicEnabled:
                {
                    var resp = HandleNicToggle(req.PayloadJson);
                    if (resp.Success) TriggerRefresh();
                    return Task.FromResult(resp);
                }

                case IpcCommands.CleanMemory:
                {
                    var res = MemoryCleaner.CleanAll();
                    AuditTrail.Record("user", "clean_memory", "SystemMemory", res.Message, "success");
                    return Task.FromResult(IpcResponse.Ok(JsonSerializer.Serialize(res, WinMonJsonContext.Default.CleanMemoryResultDto)));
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

    private static IpcResponse HandleKillProcess(string? payloadJson)
    {
        var req = string.IsNullOrEmpty(payloadJson)
            ? null
            : JsonSerializer.Deserialize(payloadJson, WinMonJsonContext.Default.KillProcessRequest);
        if (req is null)
            return IpcResponse.Fail("无效请求");

        if (req.Pid <= 4)
        {
            AuditTrail.Record("user", "kill_process", $"PID:{req.Pid}", "Protected system PID", "denied");
            return IpcResponse.Fail("关键系统进程受保护，禁止终止");
        }

        try
        {
            using var proc = Process.GetProcessById(req.Pid);
            if (SafetyPolicy.IsProtectedProcess(proc.Id, proc.ProcessName))
            {
                AuditTrail.Record("user", "kill_process", $"{proc.ProcessName}({req.Pid})", "Protected system process", "denied");
                return IpcResponse.Fail($"关键系统进程 {proc.ProcessName} 受保护，禁止终止");
            }

            var targetLabel = $"{proc.ProcessName}({req.Pid})";
            proc.Kill(entireProcessTree: req.IncludeTree);
            AuditTrail.Record("user", "kill_process", targetLabel, $"IncludeTree={req.IncludeTree}", "success");
            return IpcResponse.Ok();
        }
        catch (Exception ex)
        {
            AuditTrail.Record("user", "kill_process", $"PID:{req.Pid}", ex.Message, "failed");
            return IpcResponse.Fail(ex.Message);
        }
    }

    private static IpcResponse HandleSetPriority(string? payloadJson)
    {
        var req = string.IsNullOrEmpty(payloadJson)
            ? null
            : JsonSerializer.Deserialize(payloadJson, WinMonJsonContext.Default.SetProcessPriorityRequest);
        if (req is null)
            return IpcResponse.Fail("无效请求");

        if (!Enum.TryParse<ProcessPriorityClass>(req.PriorityClass, true, out var pri) || pri == ProcessPriorityClass.RealTime)
        {
            return IpcResponse.Fail("不允许设置该优先级");
        }

        try
        {
            using var proc = Process.GetProcessById(req.Pid);
            if (SafetyPolicy.IsProtectedProcess(proc.Id, proc.ProcessName))
            {
                AuditTrail.Record("user", "set_priority", $"{proc.ProcessName}({req.Pid})", "Protected process", "denied");
                return IpcResponse.Fail("关键系统进程禁止修改优先级");
            }
            proc.PriorityClass = pri;
            AuditTrail.Record("user", "set_priority", $"{proc.ProcessName}({req.Pid})", pri.ToString(), "success");
            return IpcResponse.Ok();
        }
        catch (Exception ex)
        {
            return IpcResponse.Fail(ex.Message);
        }
    }

    private static IpcResponse HandleCloseTcp(string? payloadJson)
    {
        var req = string.IsNullOrEmpty(payloadJson)
            ? null
            : JsonSerializer.Deserialize(payloadJson, WinMonJsonContext.Default.CloseTcpConnectionRequest);
        if (req is null)
            return IpcResponse.Fail("无效请求");

        var ok = TcpUdpCollector.CloseTcpConnection(req.LocalAddress, req.LocalPort, req.RemoteAddress, req.RemotePort, out var err);
        var target = $"{req.LocalAddress}:{req.LocalPort}->{req.RemoteAddress}:{req.RemotePort}";
        AuditTrail.Record("user", "close_tcp", target, ok ? "Closed" : err, ok ? "success" : "failed");
        return ok ? IpcResponse.Ok() : IpcResponse.Fail(err);
    }

    private static IpcResponse HandleFirewallBlock(string? payloadJson)
    {
        var req = string.IsNullOrEmpty(payloadJson)
            ? null
            : JsonSerializer.Deserialize(payloadJson, WinMonJsonContext.Default.SetAppFirewallBlockRequest);
        if (req is null)
            return IpcResponse.Fail("无效请求");

        var ok = FirewallControl.SetAppBlock(req.ExePath, req.Block, out var ruleName, out var err);
        AuditTrail.Record("user", req.Block ? "firewall_block" : "firewall_unblock", req.ExePath, ok ? ruleName : err, ok ? "success" : "failed");
        return ok ? IpcResponse.Ok(ruleName) : IpcResponse.Fail(err);
    }

    private static IpcResponse HandleNicToggle(string? payloadJson)
    {
        var req = string.IsNullOrEmpty(payloadJson)
            ? null
            : JsonSerializer.Deserialize(payloadJson, WinMonJsonContext.Default.SetNicEnabledRequest);
        if (req is null || string.IsNullOrWhiteSpace(req.InterfaceName))
            return IpcResponse.Fail("网卡名称无效");

        // Sanitize interface name against shell metacharacters
        if (req.InterfaceName.IndexOfAny(['"', '&', '|', ';', '`', '\r', '\n']) >= 0)
            return IpcResponse.Fail("网卡名称包含非法字符");

        var stateArg = req.Enabled ? "enabled" : "disabled";
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = $"interface set interface name=\"{req.InterfaceName}\" admin={stateArg}",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            p?.WaitForExit(5000);
            var ok = p is { ExitCode: 0 };
            AuditTrail.Record("user", "nic_toggle", req.InterfaceName, $"admin={stateArg}", ok ? "success" : "failed");
            return ok ? IpcResponse.Ok() : IpcResponse.Fail("网卡状态切换失败，请确认管理员权限");
        }
        catch (Exception ex)
        {
            AuditTrail.Record("user", "nic_toggle", req.InterfaceName, ex.Message, "failed");
            return IpcResponse.Fail(ex.Message);
        }
    }

    private static List<NetworkAdapterDto> ReadAdapters()
    {
        var list = new List<NetworkAdapterDto>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            var stats = nic.GetIPStatistics();
            list.Add(new NetworkAdapterDto(
                nic.Name,
                nic.Description,
                nic.OperationalStatus.ToString(),
                nic.Speed > 0 ? (ulong)nic.Speed : 0,
                0,
                0,
                (ulong)Math.Max(0, stats.BytesReceived),
                (ulong)Math.Max(0, stats.BytesSent)));
        }
        return list;
    }
}
