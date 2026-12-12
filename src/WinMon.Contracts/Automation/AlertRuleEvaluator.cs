namespace WinMon.Contracts.Automation;

public sealed record AlertEvaluationResult(
    bool Triggered,
    bool Resolved,
    double ObservedValue,
    string MatchedMetricKey);

public sealed class AlertRuleEvaluator
{
    private sealed class RuleState
    {
        public long? MatchStartUtcMs { get; set; }
        public long LastTriggeredUtcMs { get; set; }
        public bool IsFiring { get; set; }
    }

    private readonly Dictionary<string, RuleState> _states = new(StringComparer.OrdinalIgnoreCase);

    public AlertEvaluationResult Evaluate(
        AlertRuleConfig rule,
        IReadOnlyDictionary<string, double> metrics,
        long nowUtcMs)
    {
        if (!rule.Enabled || rule.Conditions.Count == 0)
        {
            return new AlertEvaluationResult(false, false, 0, string.Empty);
        }

        if (!_states.TryGetValue(rule.Id, out var st))
        {
            st = new RuleState();
            _states[rule.Id] = st;
        }

        var isAll = !string.Equals(rule.LogicalMode, "ANY", StringComparison.OrdinalIgnoreCase);
        var matched = isAll;
        double observedVal = 0;
        var matchedKey = rule.Conditions[0].MetricKey;

        foreach (var cond in rule.Conditions)
        {
            if (!metrics.TryGetValue(cond.MetricKey, out var val))
            {
                if (isAll)
                {
                    matched = false;
                    break;
                }
                continue;
            }

            var condOk = EvaluateCondition(val, cond.Operator, cond.Threshold);
            if (isAll)
            {
                if (!condOk)
                {
                    matched = false;
                    break;
                }
                observedVal = val;
                matchedKey = cond.MetricKey;
            }
            else if (condOk)
            {
                matched = true;
                observedVal = val;
                matchedKey = cond.MetricKey;
                break;
            }
        }

        if (!matched)
        {
            var wasFiring = st.IsFiring;
            st.MatchStartUtcMs = null;
            st.IsFiring = false;
            return new AlertEvaluationResult(false, wasFiring, observedVal, matchedKey);
        }

        st.MatchStartUtcMs ??= nowUtcMs;
        var heldMs = nowUtcMs - st.MatchStartUtcMs.Value;
        var requiredMs = Math.Max(0, rule.DurationSeconds) * 1000L;
        if (heldMs < requiredMs)
        {
            return new AlertEvaluationResult(false, false, observedVal, matchedKey);
        }

        var cooldownMs = Math.Max(0, rule.CooldownSeconds) * 1000L;
        if (st.LastTriggeredUtcMs > 0 && (nowUtcMs - st.LastTriggeredUtcMs) < cooldownMs)
        {
            return new AlertEvaluationResult(false, false, observedVal, matchedKey);
        }

        st.LastTriggeredUtcMs = nowUtcMs;
        st.IsFiring = true;
        return new AlertEvaluationResult(true, false, observedVal, matchedKey);
    }

    private static bool EvaluateCondition(double value, string op, double threshold) => op switch
    {
        ">" => value > threshold,
        ">=" => value >= threshold,
        "<" => value < threshold,
        "<=" => value <= threshold,
        "==" => Math.Abs(value - threshold) < 0.0001,
        _ => value >= threshold
    };
}
