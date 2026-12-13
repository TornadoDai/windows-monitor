using System.Text.Json;
using WinMon.Contracts.Automation;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using Xunit;

namespace WinMon.Automation.Tests;

public sealed class AlertRuleEvaluatorTests
{
    [Fact]
    public void Evaluate_RespectsCompositeAllAndDurationAndCooldown()
    {
        var eval = new AlertRuleEvaluator();
        var rule = new AlertRuleConfig
        {
            Id = "combo",
            Name = "复合高温高负载",
            Enabled = true,
            LogicalMode = "ALL",
            DurationSeconds = 5,
            CooldownSeconds = 60,
            Conditions =
            [
                new AlertCondition("cpu.temp_c", ">=", 85),
                new AlertCondition("cpu.total", ">=", 70)
            ]
        };

        var t0 = 1_000_000L;
        // Only one condition met -> false
        var r1 = eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.temp_c"] = 90, ["cpu.total"] = 40 }, t0);
        Assert.False(r1.Triggered);

        // Both met at t0 + 1s (held 0s < 5s) -> false
        var r2 = eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.temp_c"] = 90, ["cpu.total"] = 80 }, t0 + 1000);
        Assert.False(r2.Triggered);

        // Held 4s (< 5s) -> false
        var r3 = eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.temp_c"] = 90, ["cpu.total"] = 80 }, t0 + 5000);
        Assert.False(r3.Triggered);

        // Held 5s -> triggers!
        var r4 = eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.temp_c"] = 90, ["cpu.total"] = 80 }, t0 + 6000);
        Assert.True(r4.Triggered);

        // Inside 60s cooldown -> suppressed
        var r5 = eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.temp_c"] = 90, ["cpu.total"] = 80 }, t0 + 20_000);
        Assert.False(r5.Triggered);

        // Drops below threshold -> resolved
        var r6 = eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.temp_c"] = 60, ["cpu.total"] = 30 }, t0 + 25_000);
        Assert.True(r6.Resolved);

        // After cooldown + 5s hold -> triggers again
        eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.temp_c"] = 90, ["cpu.total"] = 80 }, t0 + 70_000);
        var r7 = eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.temp_c"] = 90, ["cpu.total"] = 80 }, t0 + 76_000);
        Assert.True(r7.Triggered);
    }

    [Fact]
    public void Evaluate_LogicalModeAllVsAny_HandlesPartialAndMissingMetrics()
    {
        var eval = new AlertRuleEvaluator();
        var allRule = new AlertRuleConfig
        {
            Id = "multi_all",
            Enabled = true,
            LogicalMode = "ALL",
            DurationSeconds = 0,
            CooldownSeconds = 0,
            Conditions =
            [
                new AlertCondition("cpu.temp_c", ">=", 85),
                new AlertCondition("gpu.temp_c", ">=", 80)
            ]
        };

        var anyRule = new AlertRuleConfig
        {
            Id = "multi_any",
            Enabled = true,
            LogicalMode = "ANY",
            DurationSeconds = 0,
            CooldownSeconds = 0,
            Conditions =
            [
                new AlertCondition("cpu.temp_c", ">=", 85),
                new AlertCondition("gpu.temp_c", ">=", 80)
            ]
        };

        var t0 = 2_000_000L;

        // Missing second metric: ALL fails, ANY fails if first does not match
        Assert.False(eval.Evaluate(allRule, new Dictionary<string, double> { ["cpu.temp_c"] = 90 }, t0).Triggered);
        Assert.False(eval.Evaluate(anyRule, new Dictionary<string, double> { ["cpu.temp_c"] = 70 }, t0).Triggered);

        // First metric missing, second matches: ALL fails, ANY triggers with matched metric metadata
        var allMissingFirst = eval.Evaluate(allRule, new Dictionary<string, double> { ["gpu.temp_c"] = 84 }, t0 + 1000);
        Assert.False(allMissingFirst.Triggered);

        var anySecondOnly = eval.Evaluate(anyRule, new Dictionary<string, double> { ["gpu.temp_c"] = 84 }, t0 + 1000);
        Assert.True(anySecondOnly.Triggered);
        Assert.Equal("gpu.temp_c", anySecondOnly.MatchedMetricKey);
        Assert.Equal(84, anySecondOnly.ObservedValue);

        // Both present and matching: ALL triggers
        var allBothMet = eval.Evaluate(allRule, new Dictionary<string, double> { ["cpu.temp_c"] = 88, ["gpu.temp_c"] = 82 }, t0 + 2000);
        Assert.True(allBothMet.Triggered);
    }

    [Fact]
    public void Evaluate_DurationSustain_ResetsTimerOnTransientDip()
    {
        var eval = new AlertRuleEvaluator();
        var rule = new AlertRuleConfig
        {
            Id = "sustain_reset",
            Enabled = true,
            LogicalMode = "ALL",
            DurationSeconds = 10,
            CooldownSeconds = 60,
            Conditions = [new AlertCondition("cpu.total", ">=", 90)]
        };

        var t0 = 3_000_000L;

        // Match begins at t0 and holds for 8s (< 10s)
        Assert.False(eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.total"] = 95 }, t0).Triggered);
        Assert.False(eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.total"] = 95 }, t0 + 8_000).Triggered);

        // Transient dip below threshold resets hold timer (and does not emit Resolved since not yet firing)
        var dip = eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.total"] = 80 }, t0 + 9_000);
        Assert.False(dip.Triggered);
        Assert.False(dip.Resolved);

        // Resumes at t0 + 10s: must sustain a full new 10s from t0 + 10s (until t0 + 20s)
        Assert.False(eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.total"] = 95 }, t0 + 10_000).Triggered);
        Assert.False(eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.total"] = 95 }, t0 + 19_000).Triggered);

        var triggered = eval.Evaluate(rule, new Dictionary<string, double> { ["cpu.total"] = 95 }, t0 + 20_000);
        Assert.True(triggered.Triggered);
    }

    [Fact]
    public void Evaluate_Cooldown_SuppressesRetriggerEvenAfterResolveUntilElapsed()
    {
        var eval = new AlertRuleEvaluator();
        var rule = new AlertRuleConfig
        {
            Id = "cooldown_guard",
            Enabled = true,
            LogicalMode = "ALL",
            DurationSeconds = 0,
            CooldownSeconds = 30,
            Conditions = [new AlertCondition("mem.used_percent", ">=", 90)]
        };

        var t0 = 4_000_000L;

        Assert.True(eval.Evaluate(rule, new Dictionary<string, double> { ["mem.used_percent"] = 93 }, t0).Triggered);

        var resolved = eval.Evaluate(rule, new Dictionary<string, double> { ["mem.used_percent"] = 70 }, t0 + 5_000);
        Assert.False(resolved.Triggered);
        Assert.True(resolved.Resolved);

        // Re-exceeds threshold inside 30s cooldown window -> suppressed
        Assert.False(eval.Evaluate(rule, new Dictionary<string, double> { ["mem.used_percent"] = 95 }, t0 + 20_000).Triggered);
        Assert.False(eval.Evaluate(rule, new Dictionary<string, double> { ["mem.used_percent"] = 95 }, t0 + 29_999).Triggered);

        // At exact 30s mark -> allowed to trigger again
        Assert.True(eval.Evaluate(rule, new Dictionary<string, double> { ["mem.used_percent"] = 95 }, t0 + 30_000).Triggered);
    }

    [Theory]
    [InlineData(">", 80.0, 80.0, false)]
    [InlineData(">", 80.1, 80.0, true)]
    [InlineData(">=", 79.9, 80.0, false)]
    [InlineData(">=", 80.0, 80.0, true)]
    [InlineData("<", 20.0, 20.0, false)]
    [InlineData("<", 19.9, 20.0, true)]
    [InlineData("<=", 20.1, 20.0, false)]
    [InlineData("<=", 20.0, 20.0, true)]
    [InlineData("==", 50.0, 50.0, true)]
    [InlineData("==", 50.5, 50.0, false)]
    public void Evaluate_Operators_MatchExactBoundarySemantics(
        string op,
        double observed,
        double threshold,
        bool expectedTriggered)
    {
        var eval = new AlertRuleEvaluator();
        var rule = new AlertRuleConfig
        {
            Id = $"op_{op}_{observed}",
            Enabled = true,
            LogicalMode = "ALL",
            DurationSeconds = 0,
            CooldownSeconds = 0,
            Conditions = [new AlertCondition("metric.test", op, threshold)]
        };

        var result = eval.Evaluate(rule, new Dictionary<string, double> { ["metric.test"] = observed }, 5_000_000L);
        Assert.Equal(expectedTriggered, result.Triggered);
    }

    [Fact]
    public void Evaluate_DisabledOrEmptyConditions_NeverTriggers()
    {
        var eval = new AlertRuleEvaluator();
        var metrics = new Dictionary<string, double> { ["cpu.temp_c"] = 100 };

        var disabledRule = new AlertRuleConfig
        {
            Id = "disabled",
            Enabled = false,
            DurationSeconds = 0,
            Conditions = [new AlertCondition("cpu.temp_c", ">=", 50)]
        };
        Assert.False(eval.Evaluate(disabledRule, metrics, 6_000_000L).Triggered);

        var emptyRule = new AlertRuleConfig
        {
            Id = "empty",
            Enabled = true,
            DurationSeconds = 0,
            Conditions = []
        };
        Assert.False(eval.Evaluate(emptyRule, metrics, 6_000_000L).Triggered);
    }

    [Fact]
    public void AutomationConfig_SecurityDefaultsAndCustomRuleCrud_RoundTripCleanly()
    {
        var fresh = new AutomationConfig();
        Assert.False(fresh.AllowRunScript);
        Assert.NotNull(fresh.AllowedScriptDirectories);
        Assert.Empty(fresh.AllowedScriptDirectories);
        Assert.Equal(2, fresh.Rules.Count);

        var appCfg = new AppConfig();
        appCfg.Automation.AllowRunScript = true;
        appCfg.Automation.AllowedScriptDirectories = [@"C:\WinMonScripts", @"D:\Ops\Alerts"];

        // CRUD: Delete one default rule, update another, add a custom rule
        appCfg.Automation.Rules.RemoveAll(r => r.Id == "mem_high_usage");
        var cpuRule = Assert.Single(appCfg.Automation.Rules);
        cpuRule.DurationSeconds = 20;
        cpuRule.CooldownSeconds = 300;
        cpuRule.Enabled = false;

        var customRule = new AlertRuleConfig
        {
            Id = "custom_disk_low_and_gpu_hot",
            Name = "GPU 高温或网络丢包",
            Enabled = true,
            Severity = "critical",
            LogicalMode = "ANY",
            DurationSeconds = 12,
            CooldownSeconds = 90,
            NotifyToast = true,
            NotifySound = false,
            NotifyWebhook = true,
            Conditions =
            [
                new AlertCondition("gpu.temp_c", ">", 86),
                new AlertCondition("disk.free_pct", "<=", 10)
            ],
            Actions =
            [
                new AlertActionConfig("FanProfile", "全速", string.Empty, 10),
                new AlertActionConfig("RunScript", @"C:\WinMonScripts\cleanup.ps1", "-Quiet", 30)
            ]
        };
        appCfg.Automation.Rules.Add(customRule);

        // Source-generated JSON round-trip
        var json = JsonSerializer.Serialize(appCfg, WinMonJsonContext.Default.AppConfig);
        var deserialized = JsonSerializer.Deserialize(json, WinMonJsonContext.Default.AppConfig);
        Assert.NotNull(deserialized);
        Assert.True(deserialized!.Automation.AllowRunScript);
        Assert.Equal(new[] { @"C:\WinMonScripts", @"D:\Ops\Alerts" }, deserialized.Automation.AllowedScriptDirectories);
        Assert.Equal(2, deserialized.Automation.Rules.Count);

        // Disk persistence round-trip through ConfigStore
        var tempDir = Path.Combine(Path.GetTempPath(), $"WinMonAutoCfg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var cfgPath = Path.Combine(tempDir, "config.json");
        try
        {
            ConfigStore.Save(appCfg, cfgPath);
            var loaded = ConfigStore.LoadOrCreate(cfgPath);

            Assert.True(loaded.Automation.AllowRunScript);
            Assert.Equal(new[] { @"C:\WinMonScripts", @"D:\Ops\Alerts" }, loaded.Automation.AllowedScriptDirectories);
            Assert.Equal(2, loaded.Automation.Rules.Count);
            Assert.DoesNotContain(loaded.Automation.Rules, r => r.Id == "mem_high_usage");

            var loadedCpu = Assert.Single(loaded.Automation.Rules, r => r.Id == "cpu_high_temp");
            Assert.False(loadedCpu.Enabled);
            Assert.Equal(20, loadedCpu.DurationSeconds);
            Assert.Equal(300, loadedCpu.CooldownSeconds);

            var loadedCustom = Assert.Single(loaded.Automation.Rules, r => r.Id == "custom_disk_low_and_gpu_hot");
            Assert.Equal("ANY", loadedCustom.LogicalMode);
            Assert.Equal(12, loadedCustom.DurationSeconds);
            Assert.Equal(90, loadedCustom.CooldownSeconds);
            Assert.Equal(2, loadedCustom.Conditions.Count);
            Assert.Equal(">", loadedCustom.Conditions[0].Operator);
            Assert.Equal("<=", loadedCustom.Conditions[1].Operator);
            Assert.Equal(2, loadedCustom.Actions.Count);
            Assert.Equal("RunScript", loadedCustom.Actions[1].ActionType);
            Assert.Equal(@"C:\WinMonScripts\cleanup.ps1", loadedCustom.Actions[1].Target);
            Assert.Equal(30, loadedCustom.Actions[1].TimeoutSeconds);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
