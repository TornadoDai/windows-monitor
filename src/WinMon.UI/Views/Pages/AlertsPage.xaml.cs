using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WinMon.Contracts.Automation;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class AlertsPage : UserControl
{
    public sealed record RuleVm(
        string Id,
        string Name,
        string SeverityKey,
        string SeverityLabel,
        string ConditionSummary,
        bool Enabled,
        double ToastOpacity,
        double SoundOpacity,
        double WebhookOpacity,
        string ActionSummary,
        Visibility ActionBadgeVisibility);

    public sealed record AlertVm(
        string TimeText,
        string SeverityKey,
        string SeverityLabel,
        string RuleName,
        string MetricSummary,
        string ActionsTaken);

    public sealed record AuditVm(
        string TimeText,
        string Actor,
        string ActionType,
        string TargetDetail,
        string Result,
        string ResultKind);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly Func<AppConfig, Task> _onSaveConfig;
    private readonly SupervisorClient _client;
    private AppConfig _config = new();
    private string? _editingRuleId;

    public AlertsPage(
        Func<ModuleId, bool, Task> onToggleModule,
        Func<AppConfig, Task> onSaveConfig,
        SupervisorClient client)
    {
        InitializeComponent();
        _onToggleModule = onToggleModule;
        _onSaveConfig = onSaveConfig;
        _client = client;
    }

    public void SetModuleEnabled(bool enabled)
    {
        DisabledPanel.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ActivePanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    public void BindConfig(AppConfig cfg)
    {
        _config = cfg.Clone();

        ChkWebhookEnabled.IsChecked = _config.Automation.Webhook.Enabled;
        if (!TxtWebhookUrl.IsFocused)
        {
            TxtWebhookUrl.Text = _config.Automation.Webhook.Url;
        }
        if (!TxtWebhookSecret.IsFocused)
        {
            TxtWebhookSecret.Text = _config.Automation.Webhook.Secret;
        }
        if (!CmbWebhookProvider.IsDropDownOpen)
        {
            foreach (ComboBoxItem item in CmbWebhookProvider.Items)
            {
                if (string.Equals(item.Content?.ToString(), _config.Automation.Webhook.Provider, StringComparison.OrdinalIgnoreCase))
                {
                    CmbWebhookProvider.SelectedItem = item;
                    break;
                }
            }
        }

        // Sync FanProfile dropdown choices with configured profiles when editor is closed
        if (RuleEditorPanel.Visibility != Visibility.Visible && _config.FanControl.Profiles.Count > 0)
        {
            var prevProfile = (CmbFanProfile.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "全速";
            CmbFanProfile.Items.Clear();
            foreach (var profileName in _config.FanControl.Profiles.Keys)
            {
                CmbFanProfile.Items.Add(new ComboBoxItem { Content = profileName });
            }
            SelectComboByContent(CmbFanProfile, prevProfile);
        }

        RenderRules();
        UpdateKpiCards();
    }

    private void RenderRules()
    {
        var rules = _config.Automation.Rules;
        TxtRuleListCount.Text = $"{rules.Count} 条规则";
        TxtEmptyRules.Visibility = rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        RulesList.ItemsSource = rules
            .Select(r =>
            {
                var sevKey = NormalizeSeverity(r.Severity);
                var actionSummary = FormatActionSummary(r.Actions);
                return new RuleVm(
                    r.Id,
                    string.IsNullOrWhiteSpace(r.Name) ? r.Id : r.Name,
                    sevKey,
                    FormatSeverityLabel(sevKey),
                    FormatRuleCondition(r),
                    r.Enabled,
                    r.NotifyToast ? 1.0 : 0.25,
                    r.NotifySound ? 1.0 : 0.25,
                    r.NotifyWebhook ? 1.0 : 0.25,
                    actionSummary,
                    string.IsNullOrEmpty(actionSummary) ? Visibility.Collapsed : Visibility.Visible);
            })
            .ToList();
    }

    private void UpdateKpiCards()
    {
        var total = _config.Automation.Rules.Count;
        var enabledCount = _config.Automation.Rules.Count(r => r.Enabled);
        var pct = total > 0 ? enabledCount * 100.0 / total : 0.0;

        TxtKpiTotalRules.Text = total.ToString(CultureInfo.InvariantCulture);
        TxtKpiRuleSub.Text = $"启用 {enabledCount} 条";
        RingRuleActive.Value = pct;
        RingRuleActive.CenterText = $"{pct:F0}%";

        var wh = _config.Automation.Webhook;
        TxtKpiWebhookState.Text = wh.Enabled ? "已启用" : "未开启";
        TxtKpiWebhookProvider.Text = string.IsNullOrWhiteSpace(wh.Provider) ? "CustomJson" : wh.Provider;
    }

    public async Task RefreshLogsAsync()
    {
        if (ActivePanel.Visibility != Visibility.Visible) return;

        var alerts = await _client.GetAlertEventsAsync();
        if (alerts is not null)
        {
            TxtKpiAlertEvents.Text = alerts.Events.Count.ToString(CultureInfo.InvariantCulture);
            var critCount = alerts.Events.Count(e => string.Equals(e.Severity, "critical", StringComparison.OrdinalIgnoreCase));
            TxtKpiCriticalSub.Text = $"严重告警 {critCount} 次";
            TxtEmptyEvents.Visibility = alerts.Events.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            EventsList.ItemsSource = alerts.Events
                .Take(40)
                .Select(e =>
                {
                    var sevKey = NormalizeSeverity(e.Severity);
                    return new AlertVm(
                        DateTimeOffset.FromUnixTimeMilliseconds(e.TimestampUtcMs).ToLocalTime().ToString("MM-dd HH:mm:ss"),
                        sevKey,
                        FormatSeverityLabel(sevKey),
                        e.RuleName,
                        $"{FormatMetricLabel(e.MetricKey)} {e.ObservedValue:F1}{GetMetricUnit(e.MetricKey)} (阈值 {e.ThresholdValue:F1})",
                        string.IsNullOrWhiteSpace(e.ActionsTaken) ? "仅记录" : e.ActionsTaken);
                })
                .ToList();
        }

        var audits = await _client.GetAuditLogsAsync();
        if (audits is not null)
        {
            TxtKpiAuditCount.Text = audits.Entries.Count.ToString(CultureInfo.InvariantCulture);
            TxtEmptyAudits.Visibility = audits.Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            AuditsList.ItemsSource = audits.Entries
                .Take(50)
                .Select(a =>
                {
                    var kind = string.Equals(a.Result, "success", StringComparison.OrdinalIgnoreCase)
                        ? "success"
                        : (string.Equals(a.Result, "failed", StringComparison.OrdinalIgnoreCase) || string.Equals(a.Result, "denied", StringComparison.OrdinalIgnoreCase))
                            ? "failed"
                            : "other";
                    return new AuditVm(
                        DateTimeOffset.FromUnixTimeMilliseconds(a.TimestampUtcMs).ToLocalTime().ToString("MM-dd HH:mm:ss"),
                        a.Actor,
                        a.ActionType,
                        $"{a.Target} {a.Detail}".Trim(),
                        a.Result,
                        kind);
                })
                .ToList();
        }
    }

    private void ShowStatus(string message)
    {
        TxtAlertMsg.Text = message;
        StatusBanner.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Seg_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ViewRules.Visibility = ReferenceEquals(sender, SegRules) ? Visibility.Visible : Visibility.Collapsed;
        ViewAlertEvents.Visibility = ReferenceEquals(sender, SegAlertEvents) ? Visibility.Visible : Visibility.Collapsed;
        ViewAudit.Visibility = ReferenceEquals(sender, SegAudit) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void BtnEnableModule_Click(object sender, RoutedEventArgs e)
    {
        BtnEnableModule.IsEnabled = false;
        try { await _onToggleModule(ModuleId.Automation, true); }
        finally { BtnEnableModule.IsEnabled = true; }
    }

    private void BtnNewRule_Click(object sender, RoutedEventArgs e)
    {
        SegRules.IsChecked = true;
        OpenRuleEditor(null);
    }

    private void BtnEditRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        var rule = _config.Automation.Rules.FirstOrDefault(r => r.Id == id);
        if (rule is null) return;
        OpenRuleEditor(rule);
    }

    private void OpenRuleEditor(AlertRuleConfig? existing)
    {
        TxtEditorError.Text = string.Empty;
        _editingRuleId = existing?.Id;
        TxtEditorTitle.Text = existing is null ? "新建告警规则" : $"编辑规则: {existing.Name}";

        if (existing is null)
        {
            TxtRuleName.Text = string.Empty;
            SelectComboByTag(CmbSeverity, "warning");
            SelectMetricCombo("cpu.temp_c");
            SelectComboByTag(CmbOperator, ">=");
            TxtThreshold.Text = "85";
            TxtDurationSec.Text = "10";
            TxtCooldownSec.Text = "120";
            ChkNotifyToast.IsChecked = true;
            ChkNotifySound.IsChecked = false;
            ChkNotifyWebhook.IsChecked = true;
            SelectComboByTag(CmbActionType, "None");
            SelectComboByContent(CmbFanProfile, "全速");
            TxtScriptTarget.Text = string.Empty;
            TxtScriptArgs.Text = string.Empty;
            TxtScriptTimeout.Text = "15";
        }
        else
        {
            TxtRuleName.Text = existing.Name;
            SelectComboByTag(CmbSeverity, NormalizeSeverity(existing.Severity));
            var cond = existing.Conditions.FirstOrDefault() ?? new AlertCondition("cpu.temp_c", ">=", 85);
            SelectMetricCombo(cond.MetricKey);
            SelectComboByTag(CmbOperator, string.IsNullOrWhiteSpace(cond.Operator) ? ">=" : cond.Operator);
            TxtThreshold.Text = cond.Threshold.ToString("0.##", CultureInfo.InvariantCulture);
            TxtDurationSec.Text = Math.Max(0, existing.DurationSeconds).ToString(CultureInfo.InvariantCulture);
            TxtCooldownSec.Text = Math.Max(0, existing.CooldownSeconds).ToString(CultureInfo.InvariantCulture);
            ChkNotifyToast.IsChecked = existing.NotifyToast;
            ChkNotifySound.IsChecked = existing.NotifySound;
            ChkNotifyWebhook.IsChecked = existing.NotifyWebhook;

            var act = existing.Actions.FirstOrDefault();
            if (act is null || string.IsNullOrWhiteSpace(act.ActionType))
            {
                SelectComboByTag(CmbActionType, "None");
            }
            else if (string.Equals(act.ActionType, "FanProfile", StringComparison.OrdinalIgnoreCase))
            {
                SelectComboByTag(CmbActionType, "FanProfile");
                SelectComboByContent(CmbFanProfile, string.IsNullOrWhiteSpace(act.Target) ? "全速" : act.Target);
            }
            else if (string.Equals(act.ActionType, "RunScript", StringComparison.OrdinalIgnoreCase))
            {
                SelectComboByTag(CmbActionType, "RunScript");
                TxtScriptTarget.Text = act.Target;
                TxtScriptArgs.Text = act.Parameter;
                TxtScriptTimeout.Text = Math.Clamp(act.TimeoutSeconds, 1, 60).ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                SelectComboByTag(CmbActionType, "None");
            }
        }

        UpdateActionSubPanels();
        RuleEditorPanel.Visibility = Visibility.Visible;
        TxtRuleName.Focus();
    }

    private void BtnCancelRule_Click(object sender, RoutedEventArgs e)
    {
        RuleEditorPanel.Visibility = Visibility.Collapsed;
        _editingRuleId = null;
        TxtEditorError.Text = string.Empty;
    }

    private async void BtnSaveRule_Click(object sender, RoutedEventArgs e)
    {
        TxtEditorError.Text = string.Empty;

        var name = TxtRuleName.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            TxtEditorError.Text = "请填写规则名称";
            return;
        }

        if (!double.TryParse(TxtThreshold.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var threshold))
        {
            TxtEditorError.Text = "阈值必须是有效数字";
            return;
        }

        if (!int.TryParse(TxtDurationSec.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var durationSec) || durationSec < 0 || durationSec > 3600)
        {
            TxtEditorError.Text = "持续时间需在 0 到 3600 秒之间";
            return;
        }

        if (!int.TryParse(TxtCooldownSec.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cooldownSec) || cooldownSec < 0 || cooldownSec > 86400)
        {
            TxtEditorError.Text = "冷却时间需在 0 到 86400 秒之间";
            return;
        }

        var severity = (CmbSeverity.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "warning";
        var metricKey = (CmbMetricKey.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "cpu.temp_c";
        var op = (CmbOperator.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? ">=";
        var actionType = (CmbActionType.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "None";

        var actions = new List<AlertActionConfig>();
        if (string.Equals(actionType, "FanProfile", StringComparison.OrdinalIgnoreCase))
        {
            var profile = (CmbFanProfile.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "全速";
            actions.Add(new AlertActionConfig("FanProfile", profile, string.Empty, 15));
        }
        else if (string.Equals(actionType, "RunScript", StringComparison.OrdinalIgnoreCase))
        {
            var scriptPath = TxtScriptTarget.Text.Trim();
            if (string.IsNullOrWhiteSpace(scriptPath))
            {
                TxtEditorError.Text = "请填写要执行的脚本或可执行文件路径";
                return;
            }
            if (!int.TryParse(TxtScriptTimeout.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var timeoutSec))
            {
                timeoutSec = 15;
            }
            actions.Add(new AlertActionConfig("RunScript", scriptPath, TxtScriptArgs.Text.Trim(), Math.Clamp(timeoutSec, 1, 60)));
        }

        var existing = _editingRuleId is not null
            ? _config.Automation.Rules.FirstOrDefault(r => r.Id == _editingRuleId)
            : null;

        if (existing is null)
        {
            var created = new AlertRuleConfig
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Name = name,
                Enabled = true,
                Severity = severity,
                LogicalMode = "ALL",
                Conditions = [new AlertCondition(metricKey, op, threshold)],
                DurationSeconds = durationSec,
                CooldownSeconds = cooldownSec,
                NotifyToast = ChkNotifyToast.IsChecked == true,
                NotifySound = ChkNotifySound.IsChecked == true,
                NotifyWebhook = ChkNotifyWebhook.IsChecked == true,
                Actions = actions
            };
            _config.Automation.Rules.Add(created);
        }
        else
        {
            existing.Name = name;
            existing.Severity = severity;
            existing.Conditions = [new AlertCondition(metricKey, op, threshold)];
            existing.DurationSeconds = durationSec;
            existing.CooldownSeconds = cooldownSec;
            existing.NotifyToast = ChkNotifyToast.IsChecked == true;
            existing.NotifySound = ChkNotifySound.IsChecked == true;
            existing.NotifyWebhook = ChkNotifyWebhook.IsChecked == true;
            existing.Actions = actions;
        }

        BtnSaveRule.IsEnabled = false;
        try
        {
            await _onSaveConfig(_config.Clone());
            RuleEditorPanel.Visibility = Visibility.Collapsed;
            var wasEdit = existing is not null;
            _editingRuleId = null;
            RenderRules();
            UpdateKpiCards();
            ShowStatus(wasEdit ? $"规则「{name}」已更新" : $"规则「{name}」已创建");
        }
        finally
        {
            BtnSaveRule.IsEnabled = true;
        }
    }

    private async void BtnDeleteRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        var rule = _config.Automation.Rules.FirstOrDefault(r => r.Id == id);
        if (rule is null) return;

        var confirm = MessageBox.Show($"确认删除告警规则「{rule.Name}」吗", "删除确认", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        _config.Automation.Rules.RemoveAll(r => r.Id == id);
        if (_editingRuleId == id)
        {
            RuleEditorPanel.Visibility = Visibility.Collapsed;
            _editingRuleId = null;
        }

        await _onSaveConfig(_config.Clone());
        RenderRules();
        UpdateKpiCards();
        ShowStatus($"已删除规则「{rule.Name}」");
    }

    private void CmbActionType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateActionSubPanels();
    }

    private void UpdateActionSubPanels()
    {
        var tag = (CmbActionType.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "None";
        PanelFanAction.Visibility = string.Equals(tag, "FanProfile", StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
        PanelScriptAction.Visibility = string.Equals(tag, "RunScript", StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RuleToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.Tag is not string id) return;
        var rule = _config.Automation.Rules.FirstOrDefault(r => r.Id == id);
        if (rule is null) return;
        rule.Enabled = cb.IsChecked == true;
        await _onSaveConfig(_config.Clone());
        UpdateKpiCards();
        ShowStatus(rule.Enabled ? $"已启用「{rule.Name}」" : $"已暂停「{rule.Name}」");
    }

    private async void WebhookOption_Click(object sender, RoutedEventArgs e) => await SaveWebhookAsync();

    private async void BtnSaveWebhook_Click(object sender, RoutedEventArgs e) => await SaveWebhookAsync();

    private async Task SaveWebhookAsync()
    {
        _config.Automation.Webhook.Enabled = ChkWebhookEnabled.IsChecked == true;
        _config.Automation.Webhook.Provider = (CmbWebhookProvider.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "CustomJson";
        _config.Automation.Webhook.Url = TxtWebhookUrl.Text.Trim();
        _config.Automation.Webhook.Secret = TxtWebhookSecret.Text.Trim();
        await _onSaveConfig(_config.Clone());
        UpdateKpiCards();
        ShowStatus("Webhook 配置已保存");
    }

    private async void BtnTestWebhook_Click(object sender, RoutedEventArgs e)
    {
        await SaveWebhookAsync();
        var resp = await _client.TestWebhookAsync();
        ShowStatus(resp.Success ? "Webhook 测试推送成功" : resp.Error ?? "推送失败");
    }

    private async void BtnSimulateRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        var rule = _config.Automation.Rules.FirstOrDefault(r => r.Id == id);
        await SimulateRuleAsync(rule);
    }

    private async void BtnSimulateAlert_Click(object sender, RoutedEventArgs e)
    {
        var targetRule = _config.Automation.Rules.FirstOrDefault(r => r.Enabled) ?? _config.Automation.Rules.FirstOrDefault();
        await SimulateRuleAsync(targetRule);
    }

    private async Task SimulateRuleAsync(AlertRuleConfig? rule)
    {
        var cond = rule?.Conditions.FirstOrDefault();
        var metricKey = cond?.MetricKey ?? "cpu.temp_c";
        var simVal = cond is null
            ? 95.0
            : cond.Operator is "<" or "<="
                ? Math.Max(0, cond.Threshold - 5.0)
                : cond.Threshold + 5.0;

        try
        {
            var payload = JsonSerializer.Serialize(
                new SimulateAlertMetricRequest(metricKey, simVal, 5000),
                WinMonJsonContext.Default.SimulateAlertMetricRequest);
            var resp = await PipeFraming.SendRequestAsync(
                IpcConstants.SupervisorPipeName,
                new IpcRequest(IpcCommands.SimulateAlertMetric, payload),
                3000);
            ShowStatus(resp.Success
                ? $"已模拟 {FormatMetricLabel(metricKey)}={simVal:F1}{GetMetricUnit(metricKey)}"
                : resp.Error ?? "模拟告警失败");
            await RefreshLogsAsync();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message);
        }
    }

    private async void BtnRefreshLogs_Click(object sender, RoutedEventArgs e)
    {
        await RefreshLogsAsync();
        ShowStatus("日志已刷新");
    }

    private void SelectMetricCombo(string metricKey)
    {
        if (SelectComboByTag(CmbMetricKey, metricKey)) return;
        // Preserve custom or legacy metric keys cleanly when editing
        var fallback = new ComboBoxItem { Content = $"{FormatMetricLabel(metricKey)} ({metricKey})", Tag = metricKey };
        CmbMetricKey.Items.Add(fallback);
        CmbMetricKey.SelectedItem = fallback;
    }

    private static bool SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return true;
            }
        }
        return false;
    }

    private static void SelectComboByContent(ComboBox combo, string content)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Content?.ToString(), content, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static string NormalizeSeverity(string? severity) => (severity ?? "warning").ToLowerInvariant() switch
    {
        "critical" => "critical",
        "info" => "info",
        _ => "warning"
    };

    private static string FormatSeverityLabel(string sevKey) => sevKey switch
    {
        "critical" => "严重",
        "info" => "提示",
        _ => "警告"
    };

    private static string FormatMetricLabel(string metricKey) => metricKey.ToLowerInvariant() switch
    {
        "cpu.total_percent" or "cpu.total" => "CPU 占用",
        "cpu.temp_c" => "CPU 温度",
        "gpu.load_percent" or "gpu.3d_percent" => "GPU 负载",
        "gpu.temp_c" => "GPU 温度",
        "mem.used_percent" => "内存占用",
        "disk.max_temp_c" => "硬盘峰值温度",
        "net.rx_mbps" => "网络下行",
        "net.tx_mbps" => "网络上行",
        _ => metricKey
    };

    private static string GetMetricUnit(string metricKey) => metricKey.ToLowerInvariant() switch
    {
        "cpu.temp_c" or "gpu.temp_c" or "disk.max_temp_c" => "°C",
        "net.rx_mbps" or "net.tx_mbps" => " Mbps",
        "cpu.total_percent" or "cpu.total" or "gpu.load_percent" or "gpu.3d_percent" or "mem.used_percent" => "%",
        _ => string.Empty
    };

    private static string FormatRuleCondition(AlertRuleConfig rule)
    {
        var condText = rule.Conditions.Count > 0
            ? string.Join(" 且 ", rule.Conditions.Select(c => $"{FormatMetricLabel(c.MetricKey)} {c.Operator} {c.Threshold:0.##}{GetMetricUnit(c.MetricKey)}"))
            : "无条件";
        return $"{condText}  持续 {rule.DurationSeconds}s  冷却 {rule.CooldownSeconds}s";
    }

    private static string FormatActionSummary(List<AlertActionConfig> actions)
    {
        var act = actions.FirstOrDefault();
        if (act is null || string.IsNullOrWhiteSpace(act.ActionType)) return string.Empty;
        return act.ActionType switch
        {
            "FanProfile" => $"风扇: {act.Target}",
            "RunScript" => "执行脚本",
            "KillProcess" => $"结束 PID {act.Target}",
            "FirewallBlock" => "防火墙阻断",
            _ => act.ActionType
        };
    }
}
