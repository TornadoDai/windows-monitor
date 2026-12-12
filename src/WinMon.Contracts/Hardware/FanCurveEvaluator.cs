namespace WinMon.Contracts.Hardware;

public sealed class FanCurveChannelState
{
    public float EffectiveTempC { get; set; }
    public float CurrentPercent { get; set; }
    public double OverheatAccumulatedSec { get; set; }
    public bool OverheatOverrideActive { get; set; }
    public bool Initialized { get; set; }
}

public static class FanCurveEvaluator
{
    public static float InterpolateCurve(IReadOnlyList<FanCurvePoint> points, float tempC)
    {
        if (points.Count == 0)
            return 50f;

        var sorted = points.OrderBy(p => p.TempC).ToList();
        if (tempC <= sorted[0].TempC)
            return Math.Clamp(sorted[0].Percent, 0f, 100f);

        var last = sorted[^1];
        if (tempC >= last.TempC)
            return Math.Clamp(last.Percent, 0f, 100f);

        for (var i = 0; i < sorted.Count - 1; i++)
        {
            var a = sorted[i];
            var b = sorted[i + 1];
            if (tempC >= a.TempC && tempC <= b.TempC)
            {
                var span = b.TempC - a.TempC;
                if (span <= 0.0001f)
                    return Math.Clamp(b.Percent, 0f, 100f);

                var t = (tempC - a.TempC) / span;
                return Math.Clamp(a.Percent + t * (b.Percent - a.Percent), 0f, 100f);
            }
        }

        return Math.Clamp(last.Percent, 0f, 100f);
    }

    public static float EvaluateNextPercent(
        FanCurveChannelState state,
        FanCurveRule rule,
        float observedTempC,
        float overheatThresholdC,
        float overheatReleaseC,
        double deltaSeconds)
    {
        var dt = Math.Max(0.1, deltaSeconds);
        var threshold = Math.Clamp(overheatThresholdC, 85f, 105f);

        // Hard overheat failsafe: >= threshold for >= 3.0s forces 100% until < overheatReleaseC
        if (observedTempC >= threshold)
        {
            state.OverheatAccumulatedSec += dt;
            if (state.OverheatAccumulatedSec >= 3.0)
            {
                state.OverheatOverrideActive = true;
            }
        }
        else
        {
            state.OverheatAccumulatedSec = 0;
            if (state.OverheatOverrideActive && observedTempC < overheatReleaseC)
            {
                state.OverheatOverrideActive = false;
            }
        }

        if (state.OverheatOverrideActive)
        {
            state.EffectiveTempC = observedTempC;
            state.CurrentPercent = 100f;
            state.Initialized = true;
            return 100f;
        }

        if (!state.Initialized)
        {
            state.EffectiveTempC = observedTempC;
            state.CurrentPercent = InterpolateCurve(rule.Points, observedTempC);
            state.Initialized = true;
            return state.CurrentPercent;
        }

        // Hysteresis: rising temperature updates immediately; falling requires drop > HysteresisC
        if (observedTempC >= state.EffectiveTempC)
        {
            state.EffectiveTempC = observedTempC;
        }
        else if (state.EffectiveTempC - observedTempC >= Math.Max(0f, rule.HysteresisC))
        {
            state.EffectiveTempC = observedTempC;
        }

        var target = InterpolateCurve(rule.Points, state.EffectiveTempC);
        var maxDelta = (float)(Math.Max(1f, rule.MaxStepPerSec) * dt);
        var diff = target - state.CurrentPercent;
        if (Math.Abs(diff) <= maxDelta)
        {
            state.CurrentPercent = target;
        }
        else
        {
            state.CurrentPercent += Math.Sign(diff) * maxDelta;
        }

        state.CurrentPercent = Math.Clamp(state.CurrentPercent, 0f, 100f);
        return state.CurrentPercent;
    }
}
