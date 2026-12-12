using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;

namespace WinMon.Workers.WebMirror;

public static class Program
{
    private static int _activeClients;

    public static async Task<int> Main(string[] args)
    {
        var desc = ModuleCatalog.Get(ModuleId.WebMirror);
        var cmdArgs = WorkerCommandArgs.Parse(args, desc.PipeName, desc.DefaultSampleMs);
        var cfg = ConfigStore.LoadOrCreate();
        var webCfg = cfg.WebMirror;

        using var cts = new CancellationTokenSource();
        SupervisorWatchdog.Start(cmdArgs.SupervisorPid, cts);

        using var bus = new SharedSnapshotBus(create: true);
        var listener = new HttpListener();
        var host = string.IsNullOrWhiteSpace(webCfg.BindAddress) || webCfg.BindAddress == "0.0.0.0" ? "+" : webCfg.BindAddress;
        var listenUrl = $"http://{host}:{webCfg.Port}/";

        var listening = false;
        try
        {
            listener.Prefixes.Add(listenUrl);
            listener.Start();
            listening = true;
        }
        catch
        {
            try
            {
                listener.Prefixes.Clear();
                listenUrl = $"http://127.0.0.1:{webCfg.Port}/";
                listener.Prefixes.Add(listenUrl);
                listener.Start();
                listening = true;
            }
            catch
            {
                listening = false;
            }
        }

        var httpTask = listening
            ? Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested && listener.IsListening)
                {
                    try
                    {
                        var ctx = await listener.GetContextAsync().WaitAsync(cts.Token).ConfigureAwait(false);
                        _ = HandleHttpAsync(ctx, bus, cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch
                    {
                        if (cts.IsCancellationRequested) break;
                    }
                }
            }, CancellationToken.None)
            : Task.CompletedTask;

        var trimTask = Task.Run(async () =>
        {
            await Task.Delay(3000, cts.Token).ConfigureAwait(false);
            MemoryTrimHelper.TrimCurrentProcessWorkingSet();
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(30000, cts.Token).ConfigureAwait(false);
                    MemoryTrimHelper.TrimCurrentProcessWorkingSet();
                }
                catch (OperationCanceledException) { break; }
            }
        }, CancellationToken.None);

        var pipeTask = PipeServerRunner.RunAsync(cmdArgs.PipeName, (req, _) =>
        {
            switch (req.Command)
            {
                case IpcCommands.Ping:
                    return Task.FromResult(IpcResponse.Ok(listening ? "WebMirror" : "DEGRADED:HTTP 监听绑定失败"));

                case IpcCommands.GetWebMirrorStatus:
                {
                    var currentCfg = ConfigStore.LoadOrCreate().WebMirror;
                    var status = new WebMirrorStatusDto(
                        listening,
                        listenUrl,
                        currentCfg.AccessToken,
                        Volatile.Read(ref _activeClients));
                    return Task.FromResult(IpcResponse.Ok(JsonSerializer.Serialize(status, WinMonJsonContext.Default.WebMirrorStatusDto)));
                }

                case IpcCommands.Shutdown:
                    cts.Cancel();
                    return Task.FromResult(IpcResponse.Ok());

                default:
                    return Task.FromResult(IpcResponse.Fail($"Unsupported command: {req.Command}"));
            }
        }, cts.Token);

        await Task.WhenAll(httpTask, trimTask, pipeTask).ConfigureAwait(false);
        try { listener.Stop(); } catch { }
        try { listener.Close(); } catch { }
        return 0;
    }

    private static async Task HandleHttpAsync(HttpListenerContext ctx, SharedSnapshotBus bus, CancellationToken ct)
    {
        try
        {
            var req = ctx.Request;
            var resp = ctx.Response;

            // SEC-05: Strictly read-only — reject all non-GET/HEAD requests
            if (!string.Equals(req.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(req.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
            {
                resp.StatusCode = 405;
                resp.Close();
                return;
            }

            var path = req.Url?.AbsolutePath ?? "/";
            if (path == "/")
            {
                var html = Encoding.UTF8.GetBytes(DashboardHtml);
                resp.StatusCode = 200;
                resp.ContentType = "text/html; charset=utf-8";
                resp.ContentLength64 = html.Length;
                await resp.OutputStream.WriteAsync(html, ct).ConfigureAwait(false);
                resp.Close();
                return;
            }

            var cfg = ConfigStore.LoadOrCreate();
            if (!IsAuthorized(req, cfg.WebMirror.AccessToken))
            {
                resp.StatusCode = 401;
                var unauth = Encoding.UTF8.GetBytes("{\"error\":\"Unauthorized\"}");
                resp.ContentType = "application/json; charset=utf-8";
                resp.ContentLength64 = unauth.Length;
                await resp.OutputStream.WriteAsync(unauth, ct).ConfigureAwait(false);
                resp.Close();
                return;
            }

            if (path == "/api/snapshot")
            {
                var json = BuildSnapshotJson(bus, cfg.Skin);
                var bytes = Encoding.UTF8.GetBytes(json);
                resp.StatusCode = 200;
                resp.ContentType = "application/json; charset=utf-8";
                resp.ContentLength64 = bytes.Length;
                await resp.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
                resp.Close();
                return;
            }

            if (path == "/api/stream")
            {
                resp.StatusCode = 200;
                resp.ContentType = "text/event-stream; charset=utf-8";
                resp.Headers.Add("Cache-Control", "no-cache");
                Interlocked.Increment(ref _activeClients);
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        var liveCfg = ConfigStore.LoadOrCreate();
                        var line = $"data: {BuildSnapshotJson(bus, liveCfg.Skin)}\n\n";
                        var bytes = Encoding.UTF8.GetBytes(line);
                        await resp.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
                        await resp.OutputStream.FlushAsync(ct).ConfigureAwait(false);
                        await Task.Delay(1000, ct).ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Client disconnected
                }
                finally
                {
                    Interlocked.Decrement(ref _activeClients);
                    try { resp.Close(); } catch { }
                }
                return;
            }

            resp.StatusCode = 404;
            resp.Close();
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { }
        }
    }

    private static bool IsAuthorized(HttpListenerRequest req, string expectedToken)
    {
        if (string.IsNullOrEmpty(expectedToken)) return false;

        string? provided = null;
        var auth = req.Headers["Authorization"];
        if (!string.IsNullOrEmpty(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            provided = auth["Bearer ".Length..].Trim();
        }
        provided ??= req.Headers["X-WinMon-Token"];
        provided ??= req.QueryString["token"];
        if (string.IsNullOrEmpty(provided))
        {
            provided = req.Cookies["winmon_token"]?.Value;
        }
        if (string.IsNullOrEmpty(provided)) return false;

        var a = Encoding.UTF8.GetBytes(provided);
        var b = Encoding.UTF8.GetBytes(expectedToken);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static string BuildSnapshotJson(SharedSnapshotBus bus, SkinId skin)
    {
        bus.TryReadCorePerf(out var core);
        bus.TryReadHardware(out var hw);
        var memPct = core.MemTotalBytes > 0 ? (core.MemUsedBytes * 100.0 / core.MemTotalBytes) : 0;
        var skinName = skin == SkinId.CyberCockpit ? "cyber" : "precision";

        return FormattableString.Invariant(
            $"{{\"skin\":\"{skinName}\",\"cpu\":{core.CpuTotalPercent:F1},\"freq\":{core.CpuFrequencyMhz:F0},\"memPct\":{memPct:F1},\"memUsedGb\":{core.MemUsedBytes / 1073741824.0:F1},\"memTotalGb\":{core.MemTotalBytes / 1073741824.0:F1},\"gpu\":{core.Gpu3DPercent:F1},\"rxBps\":{core.NetRxBytesPerSec},\"txBps\":{core.NetTxBytesPerSec},\"cpuTemp\":{hw.CpuPackageTempC:F1},\"gpuTemp\":{hw.GpuCoreTempC:F1},\"fanRpm\":{hw.PrimaryFanRpm:F0}}}");
    }

    private const string DashboardHtml = """
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>Windows 监视器</title>
<style>
:root {
  --step1: #111113; --step2: #18191B; --step3: #212225; --step6: #363A3F;
  --step11: #B0B4BA; --step12: #EDEEF0;
  --accent9: #0090FF; --accent11: #70B8FF; --success11: #71D083; --sec11: #70B8FF;
}
body[data-skin="cyber"] {
  --step1: #121113; --step2: #1A191B; --step3: #232225; --step6: #3C393F;
  --step11: #B5B2BC; --step12: #EEEEF0;
  --accent9: #00A2C7; --accent11: #4CCCE6; --success11: #1FD8A4; --sec11: #B1A9FF;
}
* { box-sizing: border-box; margin: 0; padding: 0; }
body { font-family: "Segoe UI", system-ui, sans-serif; background: var(--step1); color: var(--step12); font-size: 14px; padding: 16px; }
.header { display: flex; justify-content: space-between; align-items: center; margin-bottom: 14px; padding-bottom: 10px; border-bottom: 0.5px solid var(--step6); }
.title { font-size: 18px; font-weight: 600; }
.badge { font-size: 12px; color: var(--step11); }
.grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: 12px; margin-bottom: 12px; }
.card { background: var(--step2); border: 0.5px solid var(--step6); border-radius: 8px; padding: 16px; }
.label { font-size: 12px; color: var(--step11); }
.hero { font-size: 28px; font-weight: 600; margin: 6px 0 4px 0; }
.auth { max-width: 360px; margin: 64px auto; background: var(--step2); border: 0.5px solid var(--step6); border-radius: 8px; padding: 20px; }
input { width: 100%; margin: 10px 0; padding: 8px 10px; font-size: 14px; background: var(--step3); color: var(--step12); border: 0.5px solid var(--step6); border-radius: 6px; }
button { padding: 8px 14px; font-size: 14px; background: var(--accent9); color: var(--step12); border: 0.5px solid var(--step6); border-radius: 6px; cursor: pointer; transition: opacity 250ms ease-out; }
canvas { width: 100%; height: 140px; display: block; background: var(--step3); border: 0.5px solid var(--step6); border-radius: 4px; margin-top: 10px; }
</style>
</head>
<body>
<div id="authBox" class="auth">
  <div class="title">Windows 监视器只读镜像</div>
  <input id="tokInput" type="password" placeholder="输入访问 Token" />
  <button onclick="connectMirror()">连接镜像</button>
  <div id="authErr" class="badge" style="margin-top:8px;"></div>
</div>
<div id="dash" style="display:none;">
  <div class="header">
    <div class="title">Windows 监视器</div>
    <div class="badge">局域网只读镜像</div>
  </div>
  <div class="grid">
    <div class="card"><div class="label">处理器</div><div id="vCpu" class="hero" style="color:var(--accent11)">0%</div><div id="sCpu" class="badge">-- MHz</div></div>
    <div class="card"><div class="label">物理内存</div><div id="vMem" class="hero" style="color:var(--success11)">0%</div><div id="sMem" class="badge">0 / 0 GB</div></div>
    <div class="card"><div class="label">图形处理器</div><div id="vGpu" class="hero" style="color:var(--sec11)">0%</div><div id="sGpu" class="badge">-- °C</div></div>
    <div class="card"><div class="label">网络吞吐</div><div id="vNet" class="hero">0 KB/s</div><div id="sNet" class="badge">上传 0 KB/s</div></div>
  </div>
  <div class="card">
    <div class="label">CPU 与内存实时走势</div>
    <canvas id="chart" width="800" height="140"></canvas>
  </div>
</div>
<script>
const cpuHist = [], memHist = [];
function fmtSpeed(b) {
  if (b >= 1048576) return (b / 1048576).toFixed(1) + " MB/s";
  if (b >= 1024) return (b / 1024).toFixed(0) + " KB/s";
  return b + " B/s";
}
function draw() {
  const c = document.getElementById("chart"), ctx = c.getContext("2d");
  ctx.clearRect(0, 0, c.width, c.height);
  const cs = getComputedStyle(document.body);
  drawLine(ctx, cpuHist, cs.getPropertyValue("--accent9").trim(), c.width, c.height);
  drawLine(ctx, memHist, cs.getPropertyValue("--success11").trim(), c.width, c.height);
}
function drawLine(ctx, arr, color, w, h) {
  if (arr.length < 2) return;
  ctx.strokeStyle = color; ctx.lineWidth = 2; ctx.beginPath();
  for (let i = 0; i < arr.length; i++) {
    const x = (i / 59) * w, y = h - (arr[i] / 100) * (h - 10) - 5;
    if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
  }
  ctx.stroke();
}
function connectMirror() {
  const tok = document.getElementById("tokInput").value.trim();
  if (!tok) return;
  fetch("/api/snapshot", { headers: { "Authorization": "Bearer " + tok } }).then(r => {
    if (!r.ok) { document.getElementById("authErr").textContent = "Token 无效"; return; }
    document.getElementById("authBox").style.display = "none";
    document.getElementById("dash").style.display = "block";
    const es = new EventSource("/api/stream?token=" + encodeURIComponent(tok));
    es.onmessage = e => {
      const d = JSON.parse(e.data);
      document.body.setAttribute("data-skin", d.skin);
      document.getElementById("vCpu").textContent = d.cpu.toFixed(1) + "%";
      document.getElementById("sCpu").textContent = d.freq + " MHz | " + (d.cpuTemp > 0 ? d.cpuTemp.toFixed(0) + " °C" : "-- °C");
      document.getElementById("vMem").textContent = d.memPct.toFixed(1) + "%";
      document.getElementById("sMem").textContent = d.memUsedGb.toFixed(1) + " / " + d.memTotalGb.toFixed(1) + " GB";
      document.getElementById("vGpu").textContent = d.gpu.toFixed(1) + "%";
      document.getElementById("sGpu").textContent = d.gpuTemp > 0 ? d.gpuTemp.toFixed(0) + " °C" : "-- °C";
      document.getElementById("vNet").textContent = fmtSpeed(d.rxBps);
      document.getElementById("sNet").textContent = "上传 " + fmtSpeed(d.txBps);
      cpuHist.push(d.cpu); if (cpuHist.length > 60) cpuHist.shift();
      memHist.push(d.memPct); if (memHist.length > 60) memHist.shift();
      draw();
    };
  });
}
</script>
</body>
</html>
""";
}
