namespace WinMon.Contracts.Automation;

public sealed class AlertCondition
{
    public string MetricKey { get; set; } = string.Empty;
    public string Operator { get; set; } = ">=";
    public double Threshold { get; set; }

    public AlertCondition() { }

    public AlertCondition(string metricKey, string op, double threshold)
    {
        MetricKey = metricKey;
        Operator = op;
        Threshold = threshold;
    }
}

public sealed class AlertActionConfig
{
    public string ActionType { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public string Parameter { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 15;

    public AlertActionConfig() { }

    public AlertActionConfig(string actionType, string target, string parameter, int timeoutSeconds = 15)
    {
        ActionType = actionType;
        Target = target;
        Parameter = parameter;
        TimeoutSeconds = timeoutSeconds;
    }
}

public sealed class AlertRuleConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public string Severity { get; set; } = "warning";
    public string LogicalMode { get; set; } = "ALL";
    public List<AlertCondition> Conditions { get; set; } = [];
    public int DurationSeconds { get; set; } = 10;
    public int CooldownSeconds { get; set; } = 120;
    public bool NotifyToast { get; set; } = true;
    public bool NotifySound { get; set; } = false;
    public bool NotifyWebhook { get; set; } = true;
    public List<AlertActionConfig> Actions { get; set; } = [];
}

public sealed class WebhookConfig
{
    public bool Enabled { get; set; } = false;
    public string Provider { get; set; } = "CustomJson";
    public string Url { get; set; } = string.Empty;
    public string Secret { get; set; } = string.Empty;
}

public sealed class AutomationConfig
{
    public bool AllowRunScript { get; set; } = false;
    public List<string> AllowedScriptDirectories { get; set; } = [];
    public WebhookConfig Webhook { get; set; } = new();
    public List<AlertRuleConfig> Rules { get; set; } = CreateDefaultRules();

    public static List<AlertRuleConfig> CreateDefaultRules() =>
    [
        new AlertRuleConfig
        {
            Id = "cpu_high_temp",
            Name = "CPU 高温告警",
            Enabled = true,
            Severity = "critical",
            LogicalMode = "ALL",
            Conditions = [new AlertCondition("cpu.temp_c", ">=", 88)],
            DurationSeconds = 10,
            CooldownSeconds = 120,
            NotifyToast = true,
            NotifySound = true,
            NotifyWebhook = true,
            Actions = [new AlertActionConfig("FanProfile", "全速", string.Empty)]
        },
        new AlertRuleConfig
        {
            Id = "mem_high_usage",
            Name = "内存高占用告警",
            Enabled = true,
            Severity = "warning",
            LogicalMode = "ALL",
            Conditions = [new AlertCondition("mem.used_percent", ">=", 92)],
            DurationSeconds = 15,
            CooldownSeconds = 180,
            NotifyToast = true,
            NotifySound = false,
            NotifyWebhook = true,
            Actions = []
        }
    ];
}
