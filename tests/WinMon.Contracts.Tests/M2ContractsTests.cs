using WinMon.Contracts.Hardware;
using WinMon.Contracts.Security;
using Xunit;

namespace WinMon.Contracts.Tests;

public sealed class M2ContractsTests
{
    [Theory]
    [InlineData(0, "Idle")]
    [InlineData(4, "System")]
    [InlineData(400, "csrss.exe")]
    [InlineData(720, "lsass")]
    [InlineData(880, "dwm.exe")]
    [InlineData(920, "winlogon")]
    [InlineData(1200, "WinMon.Supervisor")]
    public void SafetyPolicy_BlocksCriticalSystemProcesses(int pid, string name)
    {
        Assert.True(SafetyPolicy.IsProtectedProcess(pid, name));
    }

    [Fact]
    public void SafetyPolicy_AllowsNormalUserProcess()
    {
        Assert.False(SafetyPolicy.IsProtectedProcess(4520, "notepad.exe"));
    }

    [Theory]
    [InlineData("RpcSs")]
    [InlineData("WinDefend")]
    [InlineData("BFE")]
    [InlineData("MpsSvc")]
    public void SafetyPolicy_BlocksCriticalServices(string serviceName)
    {
        Assert.True(SafetyPolicy.IsProtectedService(serviceName));
    }

    [Fact]
    public void FanCurveEvaluator_InterpolatesAndEnforcesHysteresisAndOverheat()
    {
        var rule = new FanCurveRule
        {
            ControlId = "*",
            TempSource = "Max(CPU,GPU)",
            Enabled = true,
            HysteresisC = 3f,
            MaxStepPerSec = 100f,
            Points = [new(40, 20), new(80, 80)]
        };

        Assert.Equal(50f, FanCurveEvaluator.InterpolateCurve(rule.Points, 60f), 1);

        var state = new FanCurveChannelState();
        var p1 = FanCurveEvaluator.EvaluateNextPercent(state, rule, 60f, 95f, 82f, 1.0);
        Assert.Equal(50f, p1, 1);

        // Temperature drops by 2C (< 3C hysteresis) -> fan should hold at 50%
        var p2 = FanCurveEvaluator.EvaluateNextPercent(state, rule, 58f, 95f, 82f, 1.0);
        Assert.Equal(50f, p2, 1);

        // Temperature drops by 4C (>= 3C hysteresis) -> fan drops to 56C point (44%)
        var p3 = FanCurveEvaluator.EvaluateNextPercent(state, rule, 56f, 95f, 82f, 1.0);
        Assert.Equal(44f, p3, 1);

        // Overheat >= 95C for 3 seconds triggers 100% override
        FanCurveEvaluator.EvaluateNextPercent(state, rule, 96f, 95f, 82f, 1.0);
        FanCurveEvaluator.EvaluateNextPercent(state, rule, 96f, 95f, 82f, 1.0);
        var pOver = FanCurveEvaluator.EvaluateNextPercent(state, rule, 96f, 95f, 82f, 1.0);
        Assert.True(state.OverheatOverrideActive);
        Assert.Equal(100f, pOver, 1);

        // Still locked at 100% at 85C (above 82C release)
        var pHold = FanCurveEvaluator.EvaluateNextPercent(state, rule, 85f, 95f, 82f, 1.0);
        Assert.True(state.OverheatOverrideActive);
        Assert.Equal(100f, pHold, 1);

        // Releases below 82C
        var pRel = FanCurveEvaluator.EvaluateNextPercent(state, rule, 80f, 95f, 82f, 1.0);
        Assert.False(state.OverheatOverrideActive);
        Assert.Equal(80f, pRel, 1);
    }
}
