using WinMon.Contracts.Automation;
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
}
