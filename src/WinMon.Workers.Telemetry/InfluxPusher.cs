using System.Net.Http.Headers;
using System.Text;
using WinMon.Contracts.Config;

namespace WinMon.Workers.Telemetry;

internal sealed class InfluxPusher : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };

    public async Task PushBatchAsync(
        TelemetryConfig cfg,
        IReadOnlyList<(long TsUtc, string Key, string Target, double Val)> batch,
        CancellationToken ct)
    {
        if (!cfg.InfluxEnabled || batch.Count == 0 || string.IsNullOrWhiteSpace(cfg.InfluxUrl))
            return;

        var host = Environment.MachineName.Replace(" ", "_");
        var sb = new StringBuilder(batch.Count * 64);
        foreach (var item in batch)
        {
            var tagTarget = string.IsNullOrEmpty(item.Target) ? "default" : item.Target.Replace(" ", "_");
            sb.Append(FormattableString.Invariant($"winmon_telemetry,host={host},metric={item.Key},target={tagTarget} value={item.Val:G} {item.TsUtc}\n"));
        }

        var url = $"{cfg.InfluxUrl.TrimEnd('/')}/api/v2/write?org={Uri.EscapeDataString(cfg.InfluxOrg)}&bucket={Uri.EscapeDataString(cfg.InfluxBucket)}&precision=s";
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(sb.ToString(), Encoding.UTF8, "text/plain")
        };
        if (!string.IsNullOrWhiteSpace(cfg.InfluxToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Token", cfg.InfluxToken);
        }

        try
        {
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        }
        catch
        {
            // Ignore transient external TSDB outage
        }
    }

    public void Dispose() => _http.Dispose();
}
