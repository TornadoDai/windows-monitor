using System.Text.Json;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;

namespace WinMon.Workers.CorePerf;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var desc = ModuleCatalog.Get(ModuleId.CorePerf);
        var cmdArgs = WorkerCommandArgs.Parse(args, desc.PipeName, desc.DefaultSampleMs);
        var sampleIntervalMs = cmdArgs.SampleIntervalMs;

        using var cts = new CancellationTokenSource();
        SupervisorWatchdog.Start(cmdArgs.SupervisorPid, cts);

        using var snapshotBus = new SharedSnapshotBus(create: true);
        using var cpu = new CpuCollector();
        var mem = new MemoryCollector();
        var net = new NetworkCollector();
        using var diskGpu = new DiskGpuCollector();

        CoreDetailsDto latestDetails = new(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            cpu.CpuModel,
            [],
            [],
            [],
            diskGpu.GpuModel);
        var detailsLock = new object();

        var sampleTask = Task.Run(async () =>
        {
            var sampleCount = 0;
            while (!cts.IsCancellationRequested)
            {
                var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var snap = new CorePerfSnapshot { TimestampUtcMs = nowMs };

                cpu.Sample(ref snap, out var coreLoads);
                mem.Sample(ref snap);
                var adapters = net.Sample(ref snap, nowMs);
                var disks = diskGpu.Sample(ref snap);

                snapshotBus.WriteCorePerf(snap);

                var dto = new CoreDetailsDto(nowMs, cpu.CpuModel, coreLoads, disks, adapters, diskGpu.GpuModel);
                lock (detailsLock)
                {
                    latestDetails = dto;
                }

                sampleCount++;
                if (sampleCount == 2 || sampleCount % 5 == 0)
                {
                    MemoryTrimHelper.TrimCurrentProcessWorkingSet();
                }

                try
                {
                    await Task.Delay(Volatile.Read(ref sampleIntervalMs), cts.Token).ConfigureAwait(false);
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
                    return Task.FromResult(IpcResponse.Ok("CorePerf"));

                case IpcCommands.GetCoreDetails:
                {
                    CoreDetailsDto copy;
                    lock (detailsLock)
                    {
                        copy = latestDetails;
                    }
                    return Task.FromResult(IpcResponse.Ok(JsonSerializer.Serialize(copy, WinMonJsonContext.Default.CoreDetailsDto)));
                }

                case IpcCommands.SetSampleRate:
                {
                    if (!string.IsNullOrEmpty(req.PayloadJson))
                    {
                        var body = JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.SetSampleRateRequest);
                        if (body is not null && body.SampleIntervalMs >= 500)
                        {
                            Volatile.Write(ref sampleIntervalMs, body.SampleIntervalMs);
                        }
                    }
                    return Task.FromResult(IpcResponse.Ok());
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
}
