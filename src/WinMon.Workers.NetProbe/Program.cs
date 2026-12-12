using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;

namespace WinMon.Workers.NetProbe;

public static class Program
{
    private sealed class TargetHistory
    {
        public Queue<double?> Samples { get; } = new();
    }

    public static async Task<int> Main(string[] args)
    {
        var desc = ModuleCatalog.Get(ModuleId.NetProbe);
        var cmdArgs = WorkerCommandArgs.Parse(args, desc.PipeName, desc.DefaultSampleMs);

        using var cts = new CancellationTokenSource();
        SupervisorWatchdog.Start(cmdArgs.SupervisorPid, cts);

        var targets = ConfigStore.LoadOrCreate().NetProbeTargets;
        var histories = new Dictionary<string, TargetHistory>(StringComparer.OrdinalIgnoreCase);
        var stateLock = new object();
        var latestDetails = new NetProbeDetailsDto(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            [],
            WifiCollector.Sample(),
            ReadInterfaces());

        async Task ProbeAllOnceAsync(CancellationToken ct)
        {
            List<NetProbeTargetConfig> snapshotTargets;
            lock (stateLock)
            {
                snapshotTargets = targets.ToList();
            }

            var tasks = snapshotTargets.Select(t => ProbeOneAsync(t, ct)).ToArray();
            var raw = await Task.WhenAll(tasks).ConfigureAwait(false);

            var results = new List<NetProbeTargetResultDto>(snapshotTargets.Count);
            lock (stateLock)
            {
                for (var i = 0; i < snapshotTargets.Count; i++)
                {
                    var t = snapshotTargets[i];
                    var rtt = raw[i];
                    if (!histories.TryGetValue(t.Id, out var hist))
                    {
                        hist = new TargetHistory();
                        histories[t.Id] = hist;
                    }
                    if (hist.Samples.Count >= 30)
                        hist.Samples.Dequeue();
                    hist.Samples.Enqueue(rtt);

                    var list = hist.Samples.ToList();
                    var okList = list.Where(x => x.HasValue).Select(x => x!.Value).ToList();
                    var avg = okList.Count > 0 ? okList.Average() : 0.0;
                    double jitter = 0;
                    if (okList.Count > 1)
                    {
                        double diffs = 0;
                        for (var k = 1; k < okList.Count; k++)
                            diffs += Math.Abs(okList[k] - okList[k - 1]);
                        jitter = diffs / (okList.Count - 1);
                    }
                    var loss = list.Count > 0 ? ((list.Count - okList.Count) * 100.0 / list.Count) : 0.0;
                    var histArr = list.Select(x => x ?? -1.0).ToArray();

                    results.Add(new NetProbeTargetResultDto(
                        t.Id,
                        t.Name,
                        t.Host,
                        t.Mode,
                        t.Port,
                        rtt,
                        Math.Round(avg, 1),
                        Math.Round(jitter, 1),
                        Math.Round(loss, 1),
                        rtt.HasValue,
                        histArr));
                }

                latestDetails = new NetProbeDetailsDto(
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    results,
                    WifiCollector.Sample(),
                    ReadInterfaces());
            }
        }

        var sampleTask = Task.Run(async () =>
        {
            var count = 0;
            while (!cts.IsCancellationRequested)
            {
                await ProbeAllOnceAsync(cts.Token).ConfigureAwait(false);
                count++;
                if (count == 2 || count % 20 == 0)
                {
                    MemoryTrimHelper.TrimCurrentProcessWorkingSet();
                }

                try
                {
                    await Task.Delay(cmdArgs.SampleIntervalMs, cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, CancellationToken.None);

        var pipeTask = PipeServerRunner.RunAsync(cmdArgs.PipeName, async (req, ct) =>
        {
            switch (req.Command)
            {
                case IpcCommands.Ping:
                    return IpcResponse.Ok("NetProbe");

                case IpcCommands.GetNetProbeDetails:
                {
                    NetProbeDetailsDto copy;
                    lock (stateLock)
                    {
                        copy = latestDetails;
                    }
                    return IpcResponse.Ok(JsonSerializer.Serialize(copy, WinMonJsonContext.Default.NetProbeDetailsDto));
                }

                case IpcCommands.UpdateNetProbeTargets:
                {
                    if (!string.IsNullOrEmpty(req.PayloadJson))
                    {
                        var body = JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.UpdateNetProbeTargetsRequest);
                        if (body is not null)
                        {
                            lock (stateLock)
                            {
                                targets = body.Targets;
                            }
                            await ProbeAllOnceAsync(ct).ConfigureAwait(false);
                        }
                    }
                    return IpcResponse.Ok();
                }

                case IpcCommands.Shutdown:
                    cts.Cancel();
                    return IpcResponse.Ok();

                default:
                    return IpcResponse.Fail($"Unsupported command: {req.Command}");
            }
        }, cts.Token);

        await Task.WhenAll(sampleTask, pipeTask).ConfigureAwait(false);
        return 0;
    }

    private static async Task<double?> ProbeOneAsync(NetProbeTargetConfig target, CancellationToken ct)
    {
        if (string.Equals(target.Mode, "TCP", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var tcp = new TcpClient();
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(1800);
                var sw = Stopwatch.StartNew();
                await tcp.ConnectAsync(target.Host, target.Port > 0 ? target.Port : 443, timeoutCts.Token).ConfigureAwait(false);
                sw.Stop();
                return Math.Round(sw.Elapsed.TotalMilliseconds, 1);
            }
            catch
            {
                return null;
            }
        }

        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(target.Host, 1800).ConfigureAwait(false);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch
        {
            return null;
        }
    }

    private static List<NetInterfaceIpDto> ReadInterfaces()
    {
        var list = new List<NetInterfaceIpDto>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;

            var props = nic.GetIPProperties();
            var ips = props.UnicastAddresses.Select(u => u.Address.ToString()).ToArray();
            var gws = props.GatewayAddresses.Select(g => g.Address.ToString()).ToArray();
            var dns = props.DnsAddresses.Select(d => d.ToString()).ToArray();
            list.Add(new NetInterfaceIpDto(nic.Name, nic.Description, nic.OperationalStatus.ToString(), ips, gws, dns));
        }
        return list;
    }
}
