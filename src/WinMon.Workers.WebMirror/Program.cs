using System.Net;
using System.Text;
using System.Text.Json;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;

namespace WinMon.Workers.WebMirror;

public static class Program
{
    private static readonly byte[] AuthRevokedSseBytes =
        Encoding.UTF8.GetBytes("event: auth_revoked\ndata: {\"reason\":\"token_rotated\"}\n\n");

    private static int _activeClients;

    public static async Task<int> Main(string[] args)
    {
        var desc = ModuleCatalog.Get(ModuleId.WebMirror);
        var cmdArgs = WorkerCommandArgs.Parse(args, desc.PipeName, desc.DefaultSampleMs);

        var configCache = new ConfigCache();
        var rateLimiter = new AuthRateLimiter();
        var cfg = configCache.GetCurrent();
        var webCfg = cfg.WebMirror;

        using var cts = new CancellationTokenSource();
        SupervisorWatchdog.Start(cmdArgs.SupervisorPid, cts);

        using var bus = new SharedSnapshotBus(create: true, readOnly: true);
        var (listener, listenUrl, listening) = StartHttpListener(webCfg);

        var httpTask = listening && listener is not null
            ? Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested && listener.IsListening)
                {
                    try
                    {
                        var ctx = await listener.GetContextAsync().WaitAsync(cts.Token).ConfigureAwait(false);
                        _ = HandleHttpAsync(ctx, bus, configCache, rateLimiter, cts.Token);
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
            try
            {
                await Task.Delay(3000, cts.Token).ConfigureAwait(false);
                MemoryTrimHelper.TrimCurrentProcessWorkingSet();
                while (!cts.IsCancellationRequested)
                {
                    await Task.Delay(30000, cts.Token).ConfigureAwait(false);
                    MemoryTrimHelper.TrimCurrentProcessWorkingSet();
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);

        var pipeTask = PipeServerRunner.RunAsync(cmdArgs.PipeName, (req, _) =>
        {
            switch (req.Command)
            {
                case IpcCommands.Ping:
                    return Task.FromResult(IpcResponse.Ok(listening ? "WebMirror" : "DEGRADED:HTTP 监听绑定失败"));

                case IpcCommands.ReloadConfig:
                    configCache.ForceReload();
                    return Task.FromResult(IpcResponse.Ok());

                case IpcCommands.GetWebMirrorStatus:
                {
                    var currentCfg = configCache.GetCurrent().WebMirror;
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

        if (listener is not null)
        {
            try { listener.Stop(); } catch { }
            try { listener.Close(); } catch { }
        }

        return 0;
    }

    private static (HttpListener? Listener, string ListenUrl, bool Listening) StartHttpListener(WebMirrorConfig webCfg)
    {
        var safePort = webCfg.Port is > 0 and <= 65535 ? webCfg.Port : WebMirrorSecurity.DefaultPort;
        var primaryUrl = WebMirrorSecurity.BuildListenPrefix(webCfg.BindAddress, safePort);
        var fallbackUrl = $"http://{WebMirrorSecurity.DefaultBindAddress}:{safePort}/";

        var primary = TryStartListener(primaryUrl);
        if (primary is not null)
        {
            return (primary, primaryUrl, true);
        }

        if (!string.Equals(primaryUrl, fallbackUrl, StringComparison.OrdinalIgnoreCase))
        {
            var fallback = TryStartListener(fallbackUrl);
            if (fallback is not null)
            {
                return (fallback, fallbackUrl, true);
            }
        }

        return (null, fallbackUrl, false);
    }

    private static HttpListener? TryStartListener(string prefix)
    {
        var listener = new HttpListener();
        try
        {
            listener.Prefixes.Add(prefix);
            listener.Start();
            return listener;
        }
        catch (HttpListenerException)
        {
            try { listener.Close(); } catch { }
            return null;
        }
        catch
        {
            try { listener.Close(); } catch { }
            return null;
        }
    }

    private static async Task HandleHttpAsync(
        HttpListenerContext ctx,
        SharedSnapshotBus bus,
        ConfigCache configCache,
        AuthRateLimiter rateLimiter,
        CancellationToken ct)
    {
        try
        {
            var req = ctx.Request;
            var resp = ctx.Response;
            var path = req.Url?.AbsolutePath ?? "/";
            var method = string.IsNullOrEmpty(req.HttpMethod) ? "GET" : req.HttpMethod;
            var clientIp = WebMirrorSecurity.NormalizeClientIp(req.RemoteEndPoint?.Address);
            var isApi = path.StartsWith("/api/", StringComparison.Ordinal);

            WebMirrorSecurity.ApplySecurityHeaders(resp, isApiResponse: isApi);

            if (path == "/")
            {
                if (!IsGetOrHead(method))
                {
                    await WriteMethodNotAllowedAsync(resp, "GET, HEAD", ct).ConfigureAwait(false);
                    return;
                }

                resp.StatusCode = 200;
                resp.ContentType = "text/html; charset=utf-8";
                resp.ContentLength64 = DashboardHtml.Utf8Bytes.Length;
                if (!string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase))
                {
                    await resp.OutputStream.WriteAsync(DashboardHtml.Utf8Bytes, ct).ConfigureAwait(false);
                }
                resp.Close();
                return;
            }

            if (path == "/api/auth")
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteMethodNotAllowedAsync(resp, "POST", ct).ConfigureAwait(false);
                    return;
                }

                await HandleAuthAsync(req, resp, clientIp, configCache, rateLimiter, ct).ConfigureAwait(false);
                return;
            }

            if (path == "/api/logout")
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteMethodNotAllowedAsync(resp, "POST", ct).ConfigureAwait(false);
                    return;
                }

                resp.AppendHeader("Set-Cookie", WebMirrorSecurity.BuildClearSessionSetCookieHeader());
                await WriteJsonAsync(
                    resp,
                    200,
                    JsonSerializer.SerializeToUtf8Bytes(new AuthResultDto(false), WebMirrorJsonContext.Default.AuthResultDto),
                    sendBody: true,
                    ct).ConfigureAwait(false);
                return;
            }

            if (path == "/api/snapshot")
            {
                if (!IsGetOrHead(method))
                {
                    await WriteMethodNotAllowedAsync(resp, "GET, HEAD", ct).ConfigureAwait(false);
                    return;
                }

                if (rateLimiter.IsBlocked(clientIp, out var retryAfter))
                {
                    await WriteRateLimitedAsync(resp, retryAfter, "Too many failed authentication attempts", ct).ConfigureAwait(false);
                    return;
                }

                var credential = WebMirrorSecurity.ExtractCredential(req);
                var cfg = configCache.GetCurrent();
                if (!WebMirrorSecurity.IsCredentialValid(credential, cfg.WebMirror.AccessToken))
                {
                    if (credential.HasAnyCredential)
                    {
                        rateLimiter.RecordFailure(clientIp, out _);
                    }

                    await WriteErrorAsync(resp, 401, "Unauthorized", ct).ConfigureAwait(false);
                    return;
                }

                rateLimiter.RecordSuccess(clientIp);
                var payloadBytes = BuildSnapshotUtf8Bytes(bus, cfg.Skin, Volatile.Read(ref _activeClients));
                await WriteJsonAsync(
                    resp,
                    200,
                    payloadBytes,
                    sendBody: !string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase),
                    ct).ConfigureAwait(false);
                return;
            }

            if (path == "/api/stream")
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteMethodNotAllowedAsync(resp, "GET", ct).ConfigureAwait(false);
                    return;
                }

                if (rateLimiter.IsBlocked(clientIp, out var retryAfter))
                {
                    await WriteRateLimitedAsync(resp, retryAfter, "Too many failed authentication attempts", ct).ConfigureAwait(false);
                    return;
                }

                var credential = WebMirrorSecurity.ExtractCredential(req);
                var cfg = configCache.GetCurrent();
                if (!WebMirrorSecurity.IsCredentialValid(credential, cfg.WebMirror.AccessToken))
                {
                    if (credential.HasAnyCredential)
                    {
                        rateLimiter.RecordFailure(clientIp, out _);
                    }

                    await WriteErrorAsync(resp, 401, "Unauthorized", ct).ConfigureAwait(false);
                    return;
                }

                rateLimiter.RecordSuccess(clientIp);
                await HandleSseStreamAsync(resp, credential, bus, configCache, ct).ConfigureAwait(false);
                return;
            }

            if (!IsGetOrHead(method) && !string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
            {
                await WriteMethodNotAllowedAsync(resp, "GET, HEAD, POST", ct).ConfigureAwait(false);
                return;
            }

            await WriteErrorAsync(resp, 404, "Not Found", ct).ConfigureAwait(false);
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { }
        }
    }

    private static async Task HandleAuthAsync(
        HttpListenerRequest req,
        HttpListenerResponse resp,
        string clientIp,
        ConfigCache configCache,
        AuthRateLimiter rateLimiter,
        CancellationToken ct)
    {
        if (rateLimiter.IsBlocked(clientIp, out var retryAfter))
        {
            await WriteRateLimitedAsync(resp, retryAfter, "Too many failed authentication attempts", ct).ConfigureAwait(false);
            return;
        }

        // Accept Authorization: Bearer <token> or JSON body {"token":"..."} — NEVER URL query params.
        var providedToken = WebMirrorSecurity.ExtractBearerToken(req.Headers["Authorization"]);
        if (string.IsNullOrEmpty(providedToken))
        {
            var bodyResult = await ReadAuthTokenFromBodyAsync(req, ct).ConfigureAwait(false);
            if (bodyResult.PayloadTooLarge)
            {
                await WriteErrorAsync(resp, 413, "Payload too large", ct).ConfigureAwait(false);
                return;
            }

            if (bodyResult.InvalidJson)
            {
                rateLimiter.RecordFailure(clientIp, out _);
                await WriteErrorAsync(resp, 400, "Invalid JSON payload", ct).ConfigureAwait(false);
                return;
            }

            providedToken = bodyResult.Token?.Trim();
        }

        var activeToken = configCache.GetCurrent().WebMirror.AccessToken;
        if (!WebMirrorSecurity.ValidateAccessToken(providedToken, activeToken))
        {
            rateLimiter.RecordFailure(clientIp, out _);
            await WriteErrorAsync(resp, 401, "Invalid access token", ct).ConfigureAwait(false);
            return;
        }

        rateLimiter.RecordSuccess(clientIp);
        var sessionCookie = WebMirrorSecurity.CreateSessionCookieValue(activeToken);
        resp.AppendHeader("Set-Cookie", WebMirrorSecurity.BuildSessionSetCookieHeader(sessionCookie));
        await WriteJsonAsync(
            resp,
            200,
            JsonSerializer.SerializeToUtf8Bytes(new AuthResultDto(true), WebMirrorJsonContext.Default.AuthResultDto),
            sendBody: true,
            ct).ConfigureAwait(false);
    }

    private static async Task HandleSseStreamAsync(
        HttpListenerResponse resp,
        AuthCredential credential,
        SharedSnapshotBus bus,
        ConfigCache configCache,
        CancellationToken ct)
    {
        if (!WebMirrorSecurity.TryAcquireSseSlot(ref _activeClients))
        {
            await WriteRateLimitedAsync(resp, 5, "Too many concurrent SSE clients", ct).ConfigureAwait(false);
            return;
        }

        try
        {
            resp.StatusCode = 200;
            resp.ContentType = "text/event-stream; charset=utf-8";
            resp.SendChunked = true;
            resp.Headers["Cache-Control"] = "no-store";
            resp.Headers["X-Accel-Buffering"] = "no";

            while (!ct.IsCancellationRequested)
            {
                var liveCfg = configCache.GetCurrent();

                // Re-validate credential against the CURRENT active AccessToken on every tick.
                if (!WebMirrorSecurity.IsCredentialValid(credential, liveCfg.WebMirror.AccessToken))
                {
                    await resp.OutputStream.WriteAsync(AuthRevokedSseBytes, ct).ConfigureAwait(false);
                    await resp.OutputStream.FlushAsync(ct).ConfigureAwait(false);
                    break;
                }

                var json = BuildSnapshotJson(bus, liveCfg.Skin, Volatile.Read(ref _activeClients));
                var frameBytes = Encoding.UTF8.GetBytes($"data: {json}\n\n");
                await resp.OutputStream.WriteAsync(frameBytes, ct).ConfigureAwait(false);
                await resp.OutputStream.FlushAsync(ct).ConfigureAwait(false);

                await Task.Delay(1000, ct).ConfigureAwait(false);
            }
        }
        catch
        {
            // Client disconnected or server shutting down
        }
        finally
        {
            Interlocked.Decrement(ref _activeClients);
            try { resp.Close(); } catch { }
        }
    }

    private static async Task<(string? Token, bool InvalidJson, bool PayloadTooLarge)> ReadAuthTokenFromBodyAsync(
        HttpListenerRequest req,
        CancellationToken ct)
    {
        if (req.ContentLength64 > WebMirrorSecurity.MaxAuthBodyBytes)
        {
            return (null, false, true);
        }

        if (!req.HasEntityBody)
        {
            return (null, false, false);
        }

        var buffer = new byte[WebMirrorSecurity.MaxAuthBodyBytes + 1];
        var totalRead = 0;

        while (totalRead < buffer.Length)
        {
            var read = await req.InputStream
                .ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > WebMirrorSecurity.MaxAuthBodyBytes)
            {
                return (null, false, true);
            }
        }

        if (totalRead == 0)
        {
            return (null, false, false);
        }

        try
        {
            var parsed = JsonSerializer.Deserialize((ReadOnlySpan<byte>)buffer.AsSpan(0, totalRead), WebMirrorJsonContext.Default.AuthRequest);
            return (parsed?.Token, false, false);
        }
        catch (JsonException)
        {
            return (null, true, false);
        }
    }

    internal static unsafe WebMirrorSnapshotDto BuildSnapshotDto(
        CorePerfSnapshot core,
        HardwareSnapshot hw,
        SkinId skin,
        int activeClients)
    {
        const double bytesPerGiB = 1073741824.0;

        var coreCount = Math.Clamp(core.CoreCount, 0, IpcConstants.CorePerfMaxCores);
        var cores = new double[coreCount];
        for (var i = 0; i < coreCount; i++)
        {
            cores[i] = SafePercent(core.CoreLoads[i]);
        }

        var memPct = core.MemTotalBytes > 0
            ? SafePercent(core.MemUsedBytes * 100.0 / core.MemTotalBytes)
            : 0.0;
        var vramPct = core.GpuVramTotalBytes > 0
            ? SafePercent(core.GpuVramUsedBytes * 100.0 / core.GpuVramTotalBytes)
            : 0.0;

        var skinName = skin switch
        {
            SkinId.CyberCockpit => "CyberCockpit",
            SkinId.PrecisionLight => "PrecisionLight",
            _ => "PrecisionDark"
        };

        return new WebMirrorSnapshotDto(
            Skin: skinName,
            Host: Environment.MachineName,
            Ts: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            UptimeSec: Math.Max(0, Environment.TickCount64 / 1000),
            Cpu: SafePercent(core.CpuTotalPercent),
            CpuUser: SafePercent(core.CpuUserPercent),
            CpuKernel: SafePercent(core.CpuKernelPercent),
            Freq: SafeNumber(core.CpuFrequencyMhz, 0),
            CoreCount: coreCount,
            Cores: cores,
            MemPct: memPct,
            MemUsedGb: SafeNumber(core.MemUsedBytes / bytesPerGiB, 1),
            MemTotalGb: SafeNumber(core.MemTotalBytes / bytesPerGiB, 1),
            MemAvailGb: SafeNumber(core.MemAvailableBytes / bytesPerGiB, 1),
            MemCommitGb: SafeNumber(core.MemCommitBytes / bytesPerGiB, 1),
            Gpu: SafePercent(core.Gpu3DPercent),
            VramUsedGb: SafeNumber(core.GpuVramUsedBytes / bytesPerGiB, 2),
            VramTotalGb: SafeNumber(core.GpuVramTotalBytes / bytesPerGiB, 2),
            VramPct: vramPct,
            DiskReadBps: core.DiskReadBytesPerSec,
            DiskWriteBps: core.DiskWriteBytesPerSec,
            DiskActive: SafePercent(core.DiskActivePercent),
            RxBps: core.NetRxBytesPerSec,
            TxBps: core.NetTxBytesPerSec,
            RxTotalGb: SafeNumber(core.NetTotalRxBytes / bytesPerGiB, 2),
            TxTotalGb: SafeNumber(core.NetTotalTxBytes / bytesPerGiB, 2),
            CpuTemp: SafeNumber(hw.CpuPackageTempC, 1),
            GpuTemp: SafeNumber(hw.GpuCoreTempC, 1),
            GpuHotspot: SafeNumber(hw.GpuHotspotTempC, 1),
            MoboTemp: SafeNumber(hw.MotherboardTempC, 1),
            StorageTemp: SafeNumber(hw.StorageMaxTempC, 1),
            CpuPowerW: SafeNumber(hw.CpuPackagePowerW, 1),
            GpuPowerW: SafeNumber(hw.GpuPowerW, 1),
            CpuVoltV: SafeNumber(hw.CpuVoltageV, 3),
            FanRpm: SafeNumber(hw.PrimaryFanRpm, 0),
            GpuFanRpm: SafeNumber(hw.GpuFanRpm, 0),
            HwDegraded: hw.IsDegraded != 0,
            FanControl: hw.FanControlActive != 0,
            Overheat: hw.OverheatOverrideActive != 0,
            Clients: Math.Max(0, activeClients));
    }

    private static string BuildSnapshotJson(SharedSnapshotBus bus, SkinId skin, int activeClients)
    {
        bus.TryReadCorePerf(out var core);
        bus.TryReadHardware(out var hw);
        var dto = BuildSnapshotDto(core, hw, skin, activeClients);
        return JsonSerializer.Serialize(dto, WebMirrorJsonContext.Default.WebMirrorSnapshotDto);
    }

    private static byte[] BuildSnapshotUtf8Bytes(SharedSnapshotBus bus, SkinId skin, int activeClients)
    {
        bus.TryReadCorePerf(out var core);
        bus.TryReadHardware(out var hw);
        var dto = BuildSnapshotDto(core, hw, skin, activeClients);
        return JsonSerializer.SerializeToUtf8Bytes(dto, WebMirrorJsonContext.Default.WebMirrorSnapshotDto);
    }

    private static bool IsGetOrHead(string method)
        => string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase);

    private static double SafePercent(double value)
        => double.IsFinite(value) ? Math.Round(Math.Clamp(value, 0.0, 100.0), 1) : 0.0;

    private static double SafeNumber(double value, int decimals)
        => double.IsFinite(value) ? Math.Round(Math.Max(0.0, value), decimals) : 0.0;

    private static async Task WriteMethodNotAllowedAsync(HttpListenerResponse resp, string allow, CancellationToken ct)
    {
        resp.Headers["Allow"] = allow;
        await WriteErrorAsync(resp, 405, "Method Not Allowed", ct).ConfigureAwait(false);
    }

    private static async Task WriteRateLimitedAsync(HttpListenerResponse resp, int retryAfterSeconds, string message, CancellationToken ct)
    {
        var safeRetry = Math.Max(1, retryAfterSeconds);
        resp.Headers["Retry-After"] = safeRetry.ToString();
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new ErrorResponseDto(message, safeRetry),
            WebMirrorJsonContext.Default.ErrorResponseDto);
        await WriteJsonAsync(resp, 429, body, sendBody: true, ct).ConfigureAwait(false);
    }

    private static async Task WriteErrorAsync(HttpListenerResponse resp, int statusCode, string message, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new ErrorResponseDto(message),
            WebMirrorJsonContext.Default.ErrorResponseDto);
        await WriteJsonAsync(resp, statusCode, body, sendBody: true, ct).ConfigureAwait(false);
    }

    private static async Task WriteJsonAsync(
        HttpListenerResponse resp,
        int statusCode,
        byte[] body,
        bool sendBody,
        CancellationToken ct)
    {
        resp.StatusCode = statusCode;
        resp.ContentType = "application/json; charset=utf-8";
        resp.ContentLength64 = body.Length;
        if (sendBody)
        {
            await resp.OutputStream.WriteAsync(body, ct).ConfigureAwait(false);
        }
        resp.Close();
    }
}
