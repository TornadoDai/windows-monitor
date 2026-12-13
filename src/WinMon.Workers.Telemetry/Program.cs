using System.Text.Json;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;

namespace WinMon.Workers.Telemetry;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var desc = ModuleCatalog.Get(ModuleId.Telemetry);
        var cmdArgs = WorkerCommandArgs.Parse(args, desc.PipeName, desc.DefaultSampleMs);
        var cfg = ConfigStore.LoadOrCreate().Telemetry;

        using var cts = new CancellationTokenSource();
        SupervisorWatchdog.Start(cmdArgs.SupervisorPid, cts);

        using var bus = new SharedSnapshotBus(create: false, readOnly: true);
        using var db = new TelemetryDatabase();
        using var influx = new InfluxPusher();

        CorePerfSnapshot latestCore = default;
        HardwareSnapshot latestHw = default;
        SystemStateDto? latestState = null;
        var stateLock = new object();

        using var prom = cfg.PrometheusEnabled
            ? new PrometheusExporter(cfg.PrometheusBindAddress, cfg.PrometheusPort, () =>
            {
                lock (stateLock)
                {
                    return (latestCore, latestHw, latestState);
                }
            })
            : null;

        var pending = new List<(long TsUtc, string Key, string Target, double Val)>(256);
        var batchLock = new object();
        var lastFlushUtc = DateTimeOffset.UtcNow;
        var lastRollupUtc = DateTimeOffset.UtcNow;
        var tick = 0;

        var sampleTask = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                bus.TryReadCorePerf(out var core);
                bus.TryReadHardware(out var hw);
                lock (stateLock)
                {
                    latestCore = core;
                    latestHw = hw;
                }

                var tsSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (cfg.SqliteEnabled)
                {
                    lock (batchLock)
                    {
                        if (core.TimestampUtcMs > 0)
                        {
                            pending.Add((tsSec, "cpu.total", "total", core.CpuTotalPercent));
                            var memPct = core.MemTotalBytes > 0 ? (core.MemUsedBytes * 100.0 / core.MemTotalBytes) : 0;
                            pending.Add((tsSec, "mem.used_percent", "system", memPct));
                            pending.Add((tsSec, "gpu.3d_percent", "gpu0", core.Gpu3DPercent));
                            pending.Add((tsSec, "net.rx_bps", "total", core.NetRxBytesPerSec));
                            pending.Add((tsSec, "net.tx_bps", "total", core.NetTxBytesPerSec));
                            pending.Add((tsSec, "disk.read_bps", "total", core.DiskReadBytesPerSec));
                            pending.Add((tsSec, "disk.write_bps", "total", core.DiskWriteBytesPerSec));
                        }
                        if (hw.TimestampUtcMs > 0)
                        {
                            if (hw.CpuPackageTempC > 0)
                                pending.Add((tsSec, "cpu.temp_c", "cpu", hw.CpuPackageTempC));
                            if (hw.GpuCoreTempC > 0)
                                pending.Add((tsSec, "gpu.temp_c", "gpu0", hw.GpuCoreTempC));
                            if (hw.PrimaryFanRpm > 0)
                                pending.Add((tsSec, "fan.primary_rpm", "primary", hw.PrimaryFanRpm));
                        }
                    }
                }

                var now = DateTimeOffset.UtcNow;
                if ((now - lastFlushUtc).TotalSeconds >= Math.Max(5, cfg.FlushIntervalSeconds))
                {
                    List<(long TsUtc, string Key, string Target, double Val)> toFlush;
                    lock (batchLock)
                    {
                        toFlush = new List<(long, string, string, double)>(pending);
                        pending.Clear();
                    }
                    if (toFlush.Count > 0)
                    {
                        db.FlushBatch(toFlush);
                        await influx.PushBatchAsync(cfg, toFlush, cts.Token).ConfigureAwait(false);
                    }
                    lastFlushUtc = now;

                    // Refresh supervisor module memory stats for Prometheus
                    try
                    {
                        var stResp = await PipeFraming.SendRequestAsync(IpcConstants.SupervisorPipeName, new IpcRequest(IpcCommands.GetSystemState), 500, cts.Token).ConfigureAwait(false);
                        if (stResp.Success && !string.IsNullOrEmpty(stResp.PayloadJson))
                        {
                            var st = JsonSerializer.Deserialize(stResp.PayloadJson, WinMonJsonContext.Default.SystemStateDto);
                            lock (stateLock) { latestState = st; }
                        }
                    }
                    catch { }
                }

                if ((now - lastRollupUtc).TotalMinutes >= 5)
                {
                    db.RunRollupAndRetention(cfg.RawRetentionHours, cfg.Rollup1mRetentionDays);
                    lastRollupUtc = now;
                }

                tick++;
                if (tick == 3 || tick % 30 == 0)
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

            // Final flush on graceful shutdown
            List<(long TsUtc, string Key, string Target, double Val)> finalBatch;
            lock (batchLock)
            {
                finalBatch = new List<(long, string, string, double)>(pending);
                pending.Clear();
            }
            if (finalBatch.Count > 0)
            {
                db.FlushBatch(finalBatch);
            }
        }, CancellationToken.None);

        var pipeTask = PipeServerRunner.RunAsync(cmdArgs.PipeName, (req, _) =>
        {
            switch (req.Command)
            {
                case IpcCommands.Ping:
                    return Task.FromResult(IpcResponse.Ok("Telemetry"));

                case IpcCommands.TriggerTelemetryRollup:
                {
                    List<(long TsUtc, string Key, string Target, double Val)> flushNow;
                    lock (batchLock)
                    {
                        flushNow = new List<(long, string, string, double)>(pending);
                        pending.Clear();
                    }
                    if (flushNow.Count > 0) db.FlushBatch(flushNow);
                    db.RunRollupAndRetention(cfg.RawRetentionHours, cfg.Rollup1mRetentionDays);
                    return Task.FromResult(IpcResponse.Ok());
                }

                case IpcCommands.QueryTelemetryHistory:
                {
                    var body = string.IsNullOrEmpty(req.PayloadJson)
                        ? null
                        : JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.TelemetryHistoryRequest);
                    if (body is null) return Task.FromResult(IpcResponse.Fail("无效查询请求"));

                    List<(long TsUtc, string Key, string Target, double Val)> flushNow;
                    lock (batchLock)
                    {
                        flushNow = new List<(long, string, string, double)>(pending);
                        pending.Clear();
                    }
                    if (flushNow.Count > 0) db.FlushBatch(flushNow);

                    var pts = db.QueryHistory(body.MetricKey, body.Granularity, body.FromUtcSec, body.ToUtcSec);
                    var resp = new TelemetryHistoryResponse(body.MetricKey, body.Granularity, pts);
                    return Task.FromResult(IpcResponse.Ok(JsonSerializer.Serialize(resp, WinMonJsonContext.Default.TelemetryHistoryResponse)));
                }

                case IpcCommands.ExportTelemetry:
                {
                    var body = string.IsNullOrEmpty(req.PayloadJson)
                        ? null
                        : JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.ExportTelemetryRequest);
                    if (body is null) return Task.FromResult(IpcResponse.Fail("无效导出请求"));

                    var count = db.Export(body.Format, body.OutputPath, body.FromUtcSec, body.ToUtcSec);
                    var resp = new ExportTelemetryResponse(body.OutputPath, count);
                    return Task.FromResult(IpcResponse.Ok(JsonSerializer.Serialize(resp, WinMonJsonContext.Default.ExportTelemetryResponse)));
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
