using System.Windows;
using System.Windows.Controls;
using WinMon.Contracts.Config;
using WinMon.Contracts.Modules;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class AlertsPage : UserControl
{
    public sealed record RuleVm(string Id, string Name, string ConditionSummary, bool Enabled);
    public sealed record AlertVm(string TimeText, string RuleName, string MetricSummary, string ActionsTaken);
    public sealed record AuditVm(string TimeText, string Actor, string ActionType, string TargetDetail, string Result);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly Func<AppConfig, Task> _onSaveConfig;
    private readonly SupervisorClient _client;
    private AppConfig _config = new();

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
        foreach (ComboBoxItem item in CmbWebhookProvider.Items)
        {
            if (string.Equals(item.Content?.ToString(), _config.Automation.Webhook.Provider, StringComparison.OrdinalIgnoreCase))
            {
                CmbWebhookProvider.SelectedItem = item;
                break;
            }
        }

        RulesList.ItemsSource = _config.Automation.Rules
            .Select(r => new RuleVm(
                r.Id,
                r.Name,
                $"{string.Join(" 且 ", r.Conditions.Select(c => $"{c.MetricKey} {c.Operator} {c.Threshold}"))} | 持续 {r.DurationSeconds}s",
                r.Enabled))
            .ToList();
    }

    public async Task RefreshLogsAsync()
    {
        if (ActivePanel.Visibility != Visibility.Visible) return;

        var alerts = await _client.GetAlertEventsAsync();
        if (alerts is not null)
        {
            EventsList.ItemsSource = alerts.Events
                .Take(30)
                .Select(e => new AlertVm(
                    DateTimeOffset.FromUnixTimeMilliseconds(e.TimestampUtcMs).ToLocalTime().ToString("MM-dd HH:mm:ss"),
                    e.RuleName,
                    $"{e.MetricKey}: {e.ObservedValue:F1} (阈值 {e.ThresholdValue:F1})",
                    e.ActionsTaken))
                .ToList();
        }

        var audits = await _client.GetAuditLogsAsync();
        if (audits is not null)
        {
            AuditsList.ItemsSource = audits.Entries
                .Take(40)
                .Select(a => new AuditVm(
                    DateTimeOffset.FromUnixTimeMilliseconds(a.TimestampUtcMs).ToLocalTime().ToString("MM-dd HH:mm:ss"),
                    a.Actor,
                    a.ActionType,
                    $"{a.Target} {a.Detail}".Trim(),
                    a.Result))
                .ToList();
        }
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

    private async void RuleToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.Tag is not string id) return;
        var rule = _config.Automation.Rules.FirstOrDefault(r => r.Id == id);
        if (rule is null) return;
        rule.Enabled = cb.IsChecked == true;
        await _onSaveConfig(_config.Clone());
    }

    private async void WebhookOption_Click(object sender, RoutedEventArgs e) => await SaveWebhookAsync();

    private async void BtnSaveWebhook_Click(object sender, RoutedEventArgs e) => await SaveWebhookAsync();

    private async Task SaveWebhookAsync()
    {
        _config.Automation.Webhook.Enabled = ChkWebhookEnabled.IsChecked == true;
        _config.Automation.Webhook.Provider = (CmbWebhookProvider.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "CustomJson";
        _config.Automation.Webhook.Url = TxtWebhookUrl.Text.Trim();
        await _onSaveConfig(_config.Clone());
        TxtAlertMsg.Text = "Webhook 配置已保存";
    }

    private async void BtnTestWebhook_Click(object sender, RoutedEventArgs e)
    {
        await SaveWebhookAsync();
        var resp = await _client.TestWebhookAsync();
        TxtAlertMsg.Text = resp.Success ? "测试推送成功" : resp.Error ?? "推送失败";
    }
}
