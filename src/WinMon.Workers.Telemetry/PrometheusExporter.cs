using System.Globalization;
using System.Net;
using System.Text;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.Telemetry;

internal sealed class PrometheusExporter : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<(CorePerfSnapshot Core, HardwareSnapshot Hw, SystemStateDto? State)> _snapshotProvider;
    private Task? _loopTask;

    public bool IsListening { get; private set; }

    public PrometheusExporter(
        string bindAddress,
        int port,
        Func<(CorePerfSnapshot Core, HardwareSnapshot Hw, SystemStateDto? State)> snapshotProvider)
    {
        _snapshotProvider = snapshotProvider;
        var host = string.IsNullOrWhiteSpace(bindAddress) || bindAddress == "0.0.0.0" ? "+" : bindAddress;
        var prefix = $"http://{host}:{port}/";
        try
        {
            _listener.Prefixes.Add(prefix);
            _listener.Start();
            IsListening = true;
        }
        catch
        {
            // Fallback to localhost if non-elevated HTTP ACL blocks wildcard '+'
            try
            {
                _listener.Prefixes.Clear();
                _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                _listener.Start();
                IsListening = true;
            }
            catch
            {
                IsListening = false;
            }
        }

        if (IsListening)
        {
            _loopTask = Task.Run(() => ServeLoopAsync(_cts.Token));
        }
    }

    private async Task ServeLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener.IsListening)
        {
            try
            {
                var ctx = await _listener.GetContextAsync().WaitAsync(ct).ConfigureAwait(false);
                _ = HandleContextAsync(ctx);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleContextAsync(HttpListenerContext ctx)
    {
        try
        {
            if (!string.Equals(ctx.Request.Url?.AbsolutePath, "/metrics", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                return;
            }

            var (core, hw, state) = _snapshotProvider();
            var text = BuildOpenMetricsText(core, hw, state);
            var bytes = Encoding.UTF8.GetBytes(text);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "text/plain; version=0.0.4; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            ctx.Response.Close();
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { }
        }
    }

    private static string BuildOpenMetricsText(CorePerfSnapshot core, HardwareSnapshot hw, SystemStateDto? state)
    {
        var sb = new StringBuilder(2048);
        sb.AppendLine("# HELP winmon_cpu_usage_ratio CPU utilization ratio (0.0 to 1.0)");
        sb.AppendLine("# TYPE winmon_cpu_usage_ratio gauge");
        sb.AppendLine(FormattableString.Invariant($"winmon_cpu_usage_ratio{{core=\"total\"}} {core.CpuTotalPercent / 100.0:F4}"));

        sb.AppendLine("# HELP winmon_cpu_frequency_mhz Average CPU clock frequency in MHz");
        sb.AppendLine("# TYPE winmon_cpu_frequency_mhz gauge");
        sb.AppendLine(FormattableString.Invariant($"winmon_cpu_frequency_mhz {core.CpuFrequencyMhz:F1}"));

        sb.AppendLine("# HELP winmon_memory_bytes System physical memory bytes");
        sb.AppendLine("# TYPE winmon_memory_bytes gauge");
        sb.AppendLine(FormattableString.Invariant($"winmon_memory_bytes{{state=\"used\"}} {core.MemUsedBytes}"));
        sb.AppendLine(FormattableString.Invariant($"winmon_memory_bytes{{state=\"available\"}} {core.MemAvailableBytes}"));

        sb.AppendLine("# HELP winmon_gpu_usage_ratio GPU 3D engine utilization ratio");
        sb.AppendLine("# TYPE winmon_gpu_usage_ratio gauge");
        sb.AppendLine(FormattableString.Invariant($"winmon_gpu_usage_ratio {core.Gpu3DPercent / 100.0:F4}"));

        sb.AppendLine("# HELP winmon_disk_bytes_per_sec Disk I/O throughput in bytes per second");
        sb.AppendLine("# TYPE winmon_disk_bytes_per_sec gauge");
        sb.AppendLine(FormattableString.Invariant($"winmon_disk_bytes_per_sec{{direction=\"read\"}} {core.DiskReadBytesPerSec}"));
        sb.AppendLine(FormattableString.Invariant($"winmon_disk_bytes_per_sec{{direction=\"write\"}} {core.DiskWriteBytesPerSec}"));

        sb.AppendLine("# HELP winmon_network_bytes_per_sec Current network rate in bytes per second");
        sb.AppendLine("# TYPE winmon_network_bytes_per_sec gauge");
        sb.AppendLine(FormattableString.Invariant($"winmon_network_bytes_per_sec{{direction=\"rx\"}} {core.NetRxBytesPerSec}"));
        sb.AppendLine(FormattableString.Invariant($"winmon_network_bytes_per_sec{{direction=\"tx\"}} {core.NetTxBytesPerSec}"));

        sb.AppendLine("# HELP winmon_network_bytes_total Cumulative network bytes");
        sb.AppendLine("# TYPE winmon_network_bytes_total counter");
        sb.AppendLine(FormattableString.Invariant($"winmon_network_bytes_total{{direction=\"rx\"}} {core.NetTotalRxBytes}"));
        sb.AppendLine(FormattableString.Invariant($"winmon_network_bytes_total{{direction=\"tx\"}} {core.NetTotalTxBytes}"));

        if (hw.TimestampUtcMs > 0)
        {
            sb.AppendLine("# HELP winmon_sensor_temperature_celsius Hardware sensor temperature in Celsius");
            sb.AppendLine("# TYPE winmon_sensor_temperature_celsius gauge");
            sb.AppendLine(FormattableString.Invariant($"winmon_sensor_temperature_celsius{{device=\"cpu\",sensor=\"Package\"}} {hw.CpuPackageTempC:F1}"));
            sb.AppendLine(FormattableString.Invariant($"winmon_sensor_temperature_celsius{{device=\"gpu0\",sensor=\"Core\"}} {hw.GpuCoreTempC:F1}"));

            sb.AppendLine("# HELP winmon_fan_rpm Fan rotation speed in RPM");
            sb.AppendLine("# TYPE winmon_fan_rpm gauge");
            sb.AppendLine(FormattableString.Invariant($"winmon_fan_rpm{{channel=\"primary\"}} {hw.PrimaryFanRpm:F0}"));
            sb.AppendLine(FormattableString.Invariant($"winmon_fan_rpm{{channel=\"gpu0\"}} {hw.GpuFanRpm:F0}"));
        }

        if (state is not null)
        {
            sb.AppendLine("# HELP winmon_worker_memory_bytes Working set memory of active WinMon components");
            sb.AppendLine("# TYPE winmon_worker_memory_bytes gauge");
            sb.AppendLine(FormattableString.Invariant($"winmon_worker_memory_bytes{{module=\"Supervisor\"}} {state.Supervisor.WorkingSetBytes}"));
            foreach (var m in state.Modules)
            {
                if (m.WorkingSetBytes > 0)
                {
                    sb.AppendLine(FormattableString.Invariant($"winmon_worker_memory_bytes{{module=\"{m.ModuleId}\"}} {m.WorkingSetBytes}"));
                }
            }
        }

        return sb.ToString();
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        try { _listener.Close(); } catch { }
        _cts.Dispose();
    }
}
