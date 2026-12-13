using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using WinMon.Contracts.Audit;
using WinMon.Contracts.Automation;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;
using WinMon.Contracts.Security;

namespace WinMon.Workers.Automation;

public static class Program
{
    private const long ConfigStatIntervalMs = 2_000;

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint uType);

    private sealed record MetricOverride(double Value, long ExpiresUtcMs);

    public static async Task<int> Main(string[] args)
    {
        var desc = ModuleCatalog.Get(ModuleId.Automation);
        var cmdArgs = WorkerCommandArgs.Parse(args, desc.PipeName, desc.DefaultSampleMs);

        using var cts = new CancellationTokenSource();
        SupervisorWatchdog.Start(cmdArgs.SupervisorPid, cts);

        using var bus = new SharedSnapshotBus(create: false, readOnly: true);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        var configPath = ConfigStore.GetConfigPath();
        var configLock = new object();
        AutomationConfig? cachedAutomationConfig = null;
        DateTime lastKnownConfigWriteUtc = DateTime.MinValue;
        long lastConfigStatTickMs = 0;

        AutomationConfig GetAutomationConfig(bool forceReload = false, bool bypassStatThrottle = false)
        {
            var nowTick = Environment.TickCount64;
            lock (configLock)
            {
                if (!forceReload &&
                    !bypassStatThrottle &&
                    cachedAutomationConfig is not null &&
                    (nowTick - lastConfigStatTickMs) < ConfigStatIntervalMs)
                {
                    return cachedAutomationConfig;
                }

                lastConfigStatTickMs = nowTick;

                var fileExists = false;
                var currentWriteUtc = DateTime.MinValue;
                try
                {
                    fileExists = File.Exists(configPath);
                    if (fileExists)
                    {
                        currentWriteUtc = File.GetLastWriteTimeUtc(configPath);
                    }
                }
                catch
                {
                    if (!forceReload && cachedAutomationConfig is not null)
                    {
                        return cachedAutomationConfig;
                    }
                }

                if (!forceReload &&
                    cachedAutomationConfig is not null &&
                    fileExists &&
                    currentWriteUtc == lastKnownConfigWriteUtc)
                {
                    return cachedAutomationConfig;
                }

                try
                {
                    var loaded = ConfigStore.LoadOrCreate(configPath).Automation;
                    cachedAutomationConfig = loaded;
                    try
                    {
                        lastKnownConfigWriteUtc = File.Exists(configPath)
                            ? File.GetLastWriteTimeUtc(configPath)
                            : DateTime.MinValue;
                    }
                    catch
                    {
                        lastKnownConfigWriteUtc = currentWriteUtc;
                    }
                    return loaded;
                }
                catch
                {
                    if (cachedAutomationConfig is not null)
                    {
                        return cachedAutomationConfig;
                    }
                    throw;
                }
            }
        }

        // Prime initial in-memory config cache once at startup.
        _ = GetAutomationConfig(forceReload: true);

        var evaluator = new AlertRuleEvaluator();
        var overrides = new Dictionary<string, MetricOverride>(StringComparer.OrdinalIgnoreCase);
        var stateLock = new object();
        var events = LoadExistingEvents();

        async Task EvaluateOnceAsync(CancellationToken ct)
        {
            var cfg = GetAutomationConfig();
            bus.TryReadCorePerf(out var core);
            bus.TryReadHardware(out var hw);

            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var metrics = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
            {
                ["cpu.total"] = core.CpuTotalPercent,
                ["mem.used_percent"] = core.MemTotalBytes > 0 ? (core.MemUsedBytes * 100.0 / core.MemTotalBytes) : 0,
                ["gpu.3d_percent"] = core.Gpu3DPercent,
                ["net.rx_mbps"] = core.NetRxBytesPerSec * 8.0 / 1_000_000.0,
                ["net.tx_mbps"] = core.NetTxBytesPerSec * 8.0 / 1_000_000.0,
                ["cpu.temp_c"] = hw.CpuPackageTempC,
                ["gpu.temp_c"] = hw.GpuCoreTempC
            };

            lock (stateLock)
            {
                foreach (var kv in overrides.ToList())
                {
                    if (kv.Value.ExpiresUtcMs >= nowMs)
                        metrics[kv.Key] = kv.Value.Value;
                    else
                        overrides.Remove(kv.Key);
                }
            }

            foreach (var rule in cfg.Rules)
            {
                AlertEvaluationResult eval;
                lock (stateLock)
                {
                    eval = evaluator.Evaluate(rule, metrics, nowMs);
                }
                if (!eval.Triggered) continue;

                var actionsTaken = await DispatchRuleTriggeredAsync(rule, eval, cfg, http, ct).ConfigureAwait(false);
                var threshold = rule.Conditions.FirstOrDefault(c => string.Equals(c.MetricKey, eval.MatchedMetricKey, StringComparison.OrdinalIgnoreCase))?.Threshold ?? 0;

                var evt = new AlertEventDto(
                    nowMs,
                    rule.Id,
                    rule.Name,
                    rule.Severity,
                    eval.MatchedMetricKey,
                    eval.ObservedValue,
                    threshold,
                    string.Join(" | ", actionsTaken));

                AppendAlertEvent(evt, events, stateLock);
            }
        }

        var loopTask = Task.Run(async () =>
        {
            var tick = 0;
            while (!cts.IsCancellationRequested)
            {
                await EvaluateOnceAsync(cts.Token).ConfigureAwait(false);
                tick++;
                if (tick == 3 || tick % 30 == 0)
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
                    return IpcResponse.Ok("Automation");

                case IpcCommands.ReloadConfig:
                    _ = GetAutomationConfig(forceReload: true);
                    return IpcResponse.Ok();

                case IpcCommands.GetAlertEvents:
                {
                    List<AlertEventDto> copy;
                    lock (stateLock) { copy = events.Take(100).ToList(); }
                    return IpcResponse.Ok(JsonSerializer.Serialize(new AlertEventListDto(copy), WinMonJsonContext.Default.AlertEventListDto));
                }

                case IpcCommands.SimulateAlertMetric:
                {
                    var body = string.IsNullOrEmpty(req.PayloadJson)
                        ? null
                        : JsonSerializer.Deserialize(req.PayloadJson, WinMonJsonContext.Default.SimulateAlertMetricRequest);
                    if (body is null) return IpcResponse.Fail("无效请求");

                    var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    lock (stateLock)
                    {
                        overrides[body.MetricKey] = new MetricOverride(body.Value, now + Math.Max(1000, body.DurationMs));
                    }

                    // Run immediate checks if duration is long enough to cross rule duration
                    var cfg = GetAutomationConfig(bypassStatThrottle: true);
                    var targetRule = cfg.Rules.FirstOrDefault(r => r.Conditions.Any(c => string.Equals(c.MetricKey, body.MetricKey, StringComparison.OrdinalIgnoreCase)));
                    if (targetRule is not null)
                    {
                        // Simulate elapsed continuous hold cleanly
                        var simMetrics = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                        {
                            [body.MetricKey] = body.Value
                        };
                        AlertEvaluationResult eval2;
                        lock (stateLock)
                        {
                            evaluator.Evaluate(targetRule, simMetrics, now);
                            eval2 = evaluator.Evaluate(targetRule, simMetrics, now + Math.Max(1000, targetRule.DurationSeconds * 1000L + 100));
                        }
                        if (eval2.Triggered)
                        {
                            var actions = await DispatchRuleTriggeredAsync(targetRule, eval2, cfg, http, ct).ConfigureAwait(false);
                            var threshold = targetRule.Conditions.FirstOrDefault(c => string.Equals(c.MetricKey, eval2.MatchedMetricKey, StringComparison.OrdinalIgnoreCase))?.Threshold
                                ?? (targetRule.Conditions.Count > 0 ? targetRule.Conditions[0].Threshold : 0);
                            var evt = new AlertEventDto(now, targetRule.Id, targetRule.Name, targetRule.Severity, eval2.MatchedMetricKey, eval2.ObservedValue, threshold, string.Join(" | ", actions));
                            AppendAlertEvent(evt, events, stateLock);
                        }
                    }
                    return IpcResponse.Ok("simulated");
                }

                case IpcCommands.TestWebhook:
                {
                    var cfg = GetAutomationConfig(bypassStatThrottle: true).Webhook;
                    if (string.IsNullOrWhiteSpace(cfg.Url))
                        return IpcResponse.Fail("Webhook URL 未配置");

                    var ok = await SendWebhookAsync(cfg, "Windows 监视器测试通知", "Webhook 连通性验证成功", http, ct).ConfigureAwait(false);
                    return ok ? IpcResponse.Ok("sent") : IpcResponse.Fail("Webhook 发送失败");
                }

                case IpcCommands.Shutdown:
                    cts.Cancel();
                    return IpcResponse.Ok();

                default:
                    return IpcResponse.Fail($"Unsupported command: {req.Command}");
            }
        }, cts.Token);

        await Task.WhenAll(loopTask, pipeTask).ConfigureAwait(false);
        return 0;
    }

    private static async Task<List<string>> DispatchRuleTriggeredAsync(
        AlertRuleConfig rule,
        AlertEvaluationResult eval,
        AutomationConfig automationCfg,
        HttpClient http,
        CancellationToken ct)
    {
        var actionsTaken = new List<string>();
        var actor = $"automation:{rule.Id}";
        var webhook = automationCfg.Webhook;

        if (rule.NotifySound)
        {
            MessageBeep(0x00000040);
            actionsTaken.Add("Sound");
        }

        if (rule.NotifyToast)
        {
            var matchedCond = rule.Conditions.FirstOrDefault(c =>
                string.Equals(c.MetricKey, eval.MatchedMetricKey, StringComparison.OrdinalIgnoreCase));
            var title = string.IsNullOrWhiteSpace(rule.Name) ? "Windows 监视器告警" : rule.Name;
            var message = matchedCond is not null
                ? $"{eval.MatchedMetricKey} = {eval.ObservedValue:F1} (阈值 {matchedCond.Threshold:F1})"
                : $"{eval.MatchedMetricKey} = {eval.ObservedValue:F1}";
            var severity = string.IsNullOrWhiteSpace(rule.Severity) ? "warning" : rule.Severity;

            var payload = JsonSerializer.Serialize(
                new ShowNotificationRequest(title, message, severity),
                WinMonJsonContext.Default.ShowNotificationRequest);
            var toastResp = await TrySendSupervisorAsync(IpcCommands.ShowNotification, payload, ct).ConfigureAwait(false);

            actionsTaken.Add(toastResp.Success ? "Toast(ok)" : "Toast(fail)");
            AuditTrail.Record(
                actor,
                "alert_toast",
                title,
                toastResp.Success ? message : $"{message} | {toastResp.Error ?? "Supervisor offline"}",
                toastResp.Success ? "success" : "failed");
        }

        if (rule.NotifyWebhook && webhook.Enabled && !string.IsNullOrWhiteSpace(webhook.Url))
        {
            var sent = await SendWebhookAsync(webhook, rule.Name, $"{eval.MatchedMetricKey}={eval.ObservedValue:F1}", http, ct).ConfigureAwait(false);
            actionsTaken.Add(sent ? "Webhook(ok)" : "Webhook(fail)");
            AuditTrail.Record(actor, "alert_webhook", webhook.Provider, rule.Name, sent ? "success" : "failed");
        }

        foreach (var act in rule.Actions)
        {
            switch (act.ActionType)
            {
                case "FanProfile":
                {
                    var payload = JsonSerializer.Serialize(new SetFanProfileRequest(act.Target), WinMonJsonContext.Default.SetFanProfileRequest);
                    var resp = await TrySendSupervisorAsync(IpcCommands.SetFanProfile, payload, ct).ConfigureAwait(false);
                    AuditTrail.Record(actor, "fan_profile", act.Target, resp.Success ? "Triggered by alert" : (resp.Error ?? "Worker offline"), resp.Success ? "success" : "failed");
                    actionsTaken.Add($"FanProfile({act.Target})");
                    break;
                }

                case "KillProcess":
                {
                    if (int.TryParse(act.Target, out var pid))
                    {
                        if (SafetyPolicy.IsProtectedProcess(pid, null))
                        {
                            AuditTrail.Record(actor, "kill_process", $"PID:{pid}", "Protected PID", "denied");
                            actionsTaken.Add($"KillProcess({pid}:denied)");
                        }
                        else
                        {
                            var payload = JsonSerializer.Serialize(new KillProcessRequest(pid, false), WinMonJsonContext.Default.KillProcessRequest);
                            var resp = await TrySendSupervisorAsync(IpcCommands.KillProcess, payload, ct).ConfigureAwait(false);
                            actionsTaken.Add($"KillProcess({pid}:{(resp.Success ? "ok" : "fail")})");
                        }
                    }
                    break;
                }

                case "FirewallBlock":
                {
                    var payload = JsonSerializer.Serialize(new SetAppFirewallBlockRequest(act.Target, true), WinMonJsonContext.Default.SetAppFirewallBlockRequest);
                    var resp = await TrySendSupervisorAsync(IpcCommands.SetAppFirewallBlock, payload, ct).ConfigureAwait(false);
                    actionsTaken.Add($"FirewallBlock({(resp.Success ? "ok" : "fail")})");
                    break;
                }

                case "RunScript":
                {
                    var status = await RunBoundedScriptAsync(automationCfg, act.Target, act.Parameter, act.TimeoutSeconds, actor, ct).ConfigureAwait(false);
                    actionsTaken.Add($"RunScript({status})");
                    break;
                }
            }
        }

        return actionsTaken;
    }

    private static async Task<IpcResponse> TrySendSupervisorAsync(string cmd, string? payload, CancellationToken ct)
    {
        try
        {
            return await PipeFraming.SendRequestAsync(IpcConstants.SupervisorPipeName, new IpcRequest(cmd, payload), 1500, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return IpcResponse.Fail(ex.Message);
        }
    }

    private static async Task<string> RunBoundedScriptAsync(
        AutomationConfig automationCfg,
        string fileName,
        string arguments,
        int timeoutSeconds,
        string actor,
        CancellationToken ct)
    {
        var auditTarget = string.IsNullOrWhiteSpace(fileName) ? "(empty)" : fileName;

        if (!automationCfg.AllowRunScript)
        {
            AuditTrail.Record(
                actor,
                "run_script",
                auditTarget,
                "Blocked: script execution is disabled by default (enable Automation.AllowRunScript to opt in)",
                "blocked");
            return "blocked";
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            AuditTrail.Record(actor, "run_script", auditTarget, "Empty script target", "failed");
            return "fail";
        }

        var executablePath = fileName;
        if (automationCfg.AllowedScriptDirectories is { Count: > 0 })
        {
            if (!TryValidateAllowedScriptPath(fileName, automationCfg.AllowedScriptDirectories, out var canonicalTarget, out var rejectReason))
            {
                AuditTrail.Record(actor, "run_script", auditTarget, rejectReason, "blocked");
                return "blocked";
            }

            executablePath = canonicalTarget;
        }

        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (p is null)
            {
                AuditTrail.Record(actor, "run_script", executablePath, "Process.Start returned null", "failed");
                return "fail";
            }

            p.OutputDataReceived += (_, _) => { };
            p.ErrorDataReceived += (_, _) => { };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            waitCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 60)));
            try
            {
                await p.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
                var ok = p.ExitCode == 0;
                AuditTrail.Record(actor, "run_script", executablePath, $"ExitCode={p.ExitCode}", ok ? "success" : "failed");
                return ok ? "ok" : "fail";
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                AuditTrail.Record(actor, "run_script", executablePath, "Execution timed out", "failed");
                return "fail";
            }
        }
        catch (Exception ex)
        {
            AuditTrail.Record(actor, "run_script", executablePath, ex.Message, "failed");
            return "fail";
        }
    }

    private static bool TryValidateAllowedScriptPath(
        string target,
        IReadOnlyList<string> allowedDirectories,
        out string canonicalTarget,
        out string rejectReason)
    {
        canonicalTarget = string.Empty;
        rejectReason = string.Empty;

        if (!Path.IsPathFullyQualified(target))
        {
            rejectReason = "Blocked: script path must be fully qualified when Automation.AllowedScriptDirectories is configured";
            return false;
        }

        try
        {
            canonicalTarget = Path.GetFullPath(target);
        }
        catch (Exception ex)
        {
            rejectReason = $"Blocked: invalid script path ({ex.Message})";
            return false;
        }

        foreach (var rawDir in allowedDirectories)
        {
            if (string.IsNullOrWhiteSpace(rawDir))
            {
                continue;
            }

            string normalizedDir;
            try
            {
                normalizedDir = Path.GetFullPath(rawDir);
            }
            catch
            {
                continue;
            }

            if (!Path.EndsInDirectorySeparator(normalizedDir))
            {
                normalizedDir += Path.DirectorySeparatorChar;
            }

            if (canonicalTarget.StartsWith(normalizedDir, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        rejectReason = $"Blocked: '{canonicalTarget}' is outside Automation.AllowedScriptDirectories";
        return false;
    }

    private static async Task<bool> SendWebhookAsync(WebhookConfig cfg, string title, string detail, HttpClient http, CancellationToken ct)
    {
        try
        {
            var bodyJson = cfg.Provider switch
            {
                "WeCom" => $"{{\"msgtype\":\"text\",\"text\":{{\"content\":{JsonSerializer.Serialize($"{title}: {detail}")}}}}}",
                "DingTalk" => $"{{\"msgtype\":\"text\",\"text\":{{\"content\":{JsonSerializer.Serialize($"{title}: {detail}")}}}}}",
                "Telegram" => $"{{\"text\":{JsonSerializer.Serialize($"{title}: {detail}")}}}",
                "Bark" => $"{{\"title\":{JsonSerializer.Serialize(title)},\"body\":{JsonSerializer.Serialize(detail)}}}",
                _ => $"{{\"title\":{JsonSerializer.Serialize(title)},\"detail\":{JsonSerializer.Serialize(detail)}}}"
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, cfg.Url)
            {
                Content = new StringContent(bodyJson, Encoding.UTF8, "application/json")
            };
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static List<AlertEventDto> LoadExistingEvents()
    {
        var path = Path.Combine(ConfigStore.GetConfigDirectory(), "alert_events.jsonl");
        var list = new List<AlertEventDto>();
        if (!File.Exists(path)) return list;

        try
        {
            foreach (var line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var item = JsonSerializer.Deserialize(line, WinMonJsonContext.Default.AlertEventDto);
                if (item is not null) list.Add(item);
            }
            list.Reverse();
        }
        catch { }
        return list;
    }

    private static void AppendAlertEvent(AlertEventDto evt, List<AlertEventDto> events, object stateLock)
    {
        lock (stateLock)
        {
            events.Insert(0, evt);
            if (events.Count > 200)
                events.RemoveRange(200, events.Count - 200);
        }

        try
        {
            var path = Path.Combine(ConfigStore.GetConfigDirectory(), "alert_events.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, JsonSerializer.Serialize(evt, WinMonJsonContext.Default.AlertEventDto) + Environment.NewLine);
        }
        catch { }
    }
}
