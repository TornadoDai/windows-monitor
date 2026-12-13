using System.Windows;
using System.Windows.Controls;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class SystemPage : UserControl
{
    public sealed record PlanVm(string Guid, string Name, bool CanSwitch);
    public sealed record ServiceVm(string ServiceName, string DisplayName, string Status, bool CanStop);
    public sealed record EventVm(string Header, string TimeText, string Message);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly SupervisorClient _client;
    private SystemInfoDetailsDto? _lastDetails;

    public SystemPage(Func<ModuleId, bool, Task> onToggleModule, SupervisorClient client)
    {
        InitializeComponent();
        _onToggleModule = onToggleModule;
        _client = client;
    }

    public void SetModuleEnabled(bool enabled)
    {
        DisabledPanel.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ActivePanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowStatus(string message)
    {
        TxtSysMsg.Text = message;
        StatusBanner.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    public void UpdateDetails(SystemInfoDetailsDto details)
    {
        _lastDetails = details;
        var b = details.Battery;

        TxtKpiPower.Text = b.HasBattery ? $"{b.ChargePercent}%" : b.PowerLineStatus;
        TxtKpiPlan.Text = string.IsNullOrWhiteSpace(b.ActivePlanName) ? "默认计划" : b.ActivePlanName;
        RingBattery.Value = b.HasBattery ? Math.Clamp(b.ChargePercent, 0, 100) : 100;
        RingBattery.CenterText = b.HasBattery ? $"{b.ChargePercent}%" : "AC";

        TxtKpiPeripherals.Text = details.Peripherals.Count.ToString();
        var runningSvcs = details.Services.Count(s => string.Equals(s.Status, "Running", StringComparison.OrdinalIgnoreCase));
        TxtKpiServices.Text = details.Services.Count.ToString();
        TxtKpiServicesSub.Text = $"运行中 {runningSvcs} 项";
        TxtKpiErrors.Text = details.RecentErrors.Count.ToString();
        TxtKpiStartupSub.Text = $"启动项 {details.StartupItems.Count} 项";

        TxtBatterySummary.Text = b.HasBattery
            ? $"{b.PowerLineStatus} | 电量 {b.ChargePercent}% | 当前方案 {b.ActivePlanName}"
            : $"{b.PowerLineStatus} | 当前方案 {b.ActivePlanName}";

        PowerPlansList.ItemsSource = details.PowerPlans
            .Select(p => new PlanVm(p.Guid, p.IsActive ? $"{p.Name} (当前)" : p.Name, !p.IsActive))
            .ToList();

        StartupList.ItemsSource = details.StartupItems;
        PeripheralsList.ItemsSource = details.Peripherals.Take(40).ToList();

        TxtEmptyErrors.Visibility = details.RecentErrors.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EventsList.ItemsSource = details.RecentErrors
            .Take(30)
            .Select(e => new EventVm(
                $"{e.LogName} | {e.Source} ({e.EventId})",
                DateTimeOffset.FromUnixTimeMilliseconds(e.TimestampUtcMs).ToLocalTime().ToString("MM-dd HH:mm"),
                e.Message))
            .ToList();

        RenderServices();
    }

    private void Seg_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ViewPower.Visibility = ReferenceEquals(sender, SegPower) ? Visibility.Visible : Visibility.Collapsed;
        ViewServices.Visibility = ReferenceEquals(sender, SegServices) ? Visibility.Visible : Visibility.Collapsed;
        ViewStartup.Visibility = ReferenceEquals(sender, SegStartup) ? Visibility.Visible : Visibility.Collapsed;
        ViewEvents.Visibility = ReferenceEquals(sender, SegEvents) ? Visibility.Visible : Visibility.Collapsed;
        TxtSvcFilter.Visibility = ReferenceEquals(sender, SegServices) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderServices()
    {
        if (_lastDetails is null) return;
        var filter = TxtSvcFilter.Text?.Trim() ?? string.Empty;

        ServicesList.ItemsSource = _lastDetails.Services
            .Where(s => string.IsNullOrEmpty(filter) ||
                        s.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        s.ServiceName.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Take(80)
            .Select(s => new ServiceVm(s.ServiceName, s.DisplayName, s.Status, !s.IsProtected))
            .ToList();
    }

    private void TxtSvcFilter_TextChanged(object sender, TextChangedEventArgs e) => RenderServices();

    private async void BtnEnableModule_Click(object sender, RoutedEventArgs e)
    {
        BtnEnableModule.IsEnabled = false;
        try { await _onToggleModule(ModuleId.SystemInfo, true); }
        finally { BtnEnableModule.IsEnabled = true; }
    }

    private async void BtnSwitchPlan_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string guid }) return;
        var resp = await _client.SetPowerPlanAsync(guid);
        ShowStatus(resp.Success ? "电源计划已切换" : resp.Error ?? "切换失败");
    }

    private async void StartupToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.Tag is not StartupItemDto item) return;
        var resp = await _client.SetStartupItemEnabledAsync(item.Id, cb.IsChecked == true);
        ShowStatus(resp.Success ? $"启动项 {item.Name} 已更新" : resp.Error ?? "更新失败");
    }

    private async void BtnServiceStart_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string svc }) return;
        var resp = await _client.ControlServiceAsync(svc, "Start");
        ShowStatus(resp.Success ? $"服务 {svc} 已启动" : resp.Error ?? "启动失败");
    }

    private async void BtnServiceStop_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string svc }) return;
        var confirm = MessageBox.Show($"确认停止服务 {svc} 吗", "服务控制确认", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var resp = await _client.ControlServiceAsync(svc, "Stop");
        ShowStatus(resp.Success ? $"服务 {svc} 已停止" : resp.Error ?? "停止失败");
    }
}
