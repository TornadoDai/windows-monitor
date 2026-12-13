using System.Text.Json;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;

namespace WinMon.Workers.Hardware;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var desc = ModuleCatalog.Get(ModuleId.Hardware);
        var cmdArgs = WorkerCommandArgs.Parse(args, desc.PipeName, desc.DefaultSampleMs);
        var sampleIntervalMs = cmdArgs.SampleIntervalMs;

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        };
        SupervisorWatchdog.Start(cmdArgs.SupervisorPid, cts);

        using var snapshotBus = new SharedSnapshotBus(create: true);
        using var collector = new HardwareCollector();

        AppDomain.CurrentDomain.ProcessExit += (_, _) => collector.Dispose();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => collector.Dispose();

        HardwareDetailsDto latestDetails = new(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            collector.IsElevated,
            collector.IsDegraded,
            collector.StatusNote,
            [],
            [],
            []);
        var detailsLock = new object();

        var sampleTask = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                var details = collector.Sample(out var snap);
                snapshotBus.WriteHardware(snap);

                lock (detailsLock)
                {
                    latestDetails = details;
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

        var pipeTask = PipeServerRunner.RunAsync(cmdArgs.PipeName, (req, ct) =>
        {
            switch (req.Command)
            {
                case IpcCommands.Ping:
                    return Task.FromResult(IpcResponse.Ok(
                        collector.IsDegraded ? $"DEGRADED:{collector.StatusNote}" : "Hardware"));

                case IpcCommands.GetHardwareDetails:
                {
                    HardwareDetailsDto copy;
                    lock (detailsLock)
                    {
                        copy = latestDetails;
                    }
                    return Task.FromResult(IpcResponse.Ok(JsonSerializer.Serialize(copy, WinMonJsonContext.Default.HardwareDetailsDto)));
                }

                case IpcCommands.ApplyFanConfig:
                {
                    if (!string.IsNullOrEmpty(req.PayloadJson))
                    {
                        var fanCfg = JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.FanControlConfig);
                        if (fanCfg is not null)
                        {
                            collector.UpdateFanConfig(fanCfg);
                        }
                    }
                    return Task.FromResult(IpcResponse.Ok());
                }

                case IpcCommands.SetFanProfile:
                {
                    if (!string.IsNullOrEmpty(req.PayloadJson))
                    {
                        var body = JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.SetFanProfileRequest);
                        if (body is not null)
                        {
                            collector.SetFanProfile(body.ProfileName);
                        }
                    }
                    return Task.FromResult(IpcResponse.Ok());
                }

                case IpcCommands.RestoreFanDefaults:
                    collector.RestoreFanDefaults();
                    return Task.FromResult(IpcResponse.Ok());

                case IpcCommands.SimulateOverheatTest:
                {
                    var body = string.IsNullOrEmpty(req.PayloadJson)
                        ? new SimulateOverheatTestRequest(98f, 3500)
                        : JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.SimulateOverheatTestRequest)
                          ?? new SimulateOverheatTestRequest(98f, 3500);
                    var triggered = collector.SimulateOverheatTest(body.TempC, body.DurationMs);
                    return Task.FromResult(triggered ? IpcResponse.Ok("overheat_triggered") : IpcResponse.Fail("Not triggered"));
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
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(25).ConfigureAwait(false);
                        try { cts.Cancel(); } catch (ObjectDisposedException) { }
                    }, CancellationToken.None);
                    return Task.FromResult(IpcResponse.Ok());

                default:
                    return Task.FromResult(IpcResponse.Fail($"Unsupported command: {req.Command}"));
            }
        }, cts.Token);

        try
        {
            await Task.WhenAll(sampleTask, pipeTask).ConfigureAwait(false);
        }
        finally
        {
            collector.Dispose();
        }
        return 0;
    }
}
