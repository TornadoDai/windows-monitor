using System.Windows;
using System.Windows.Controls;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class NetProbePage : UserControl
{
    public sealed record TargetVm(
        string Id,
        string Name,
        string HostLabel,
        bool Reachable,
        string ReachableLabel,
        string CurrentText,
        double LatencyBarPercent,
        string StatsText);

    public sealed record InterfaceVm(string Name, string IpSummary);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly Func<AppConfig, Task> _onSaveConfig;
    private readonly SupervisorClient _client;
    private AppConfig _config = new();

    public NetProbePage(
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

    public void BindConfig(AppConfig cfg) => _config = cfg.Clone();

    private void ShowStatus(string message)
    {
        TxtProbeMsg.Text = message;
        StatusBanner.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    public void UpdateDetails(NetProbeDetailsDto details)
    {
        var reachableTargets = details.Targets.Where(t => t.Reachable && t.CurrentMs is not null).ToList();
        TxtKpiTargets.Text = details.Targets.Count.ToString();
        TxtKpiReachable.Text = $"可达 {reachableTargets.Count} / {details.Targets.Count}";

        if (reachableTargets.Count > 0)
        {
            var avgMs = reachableTargets.Average(t => t.CurrentMs!.Value);
            var avgLoss = details.Targets.Average(t => t.LossPercent);
            TxtKpiAvgMs.Text = $"{avgMs:F1} ms";
            TxtKpiAvgLoss.Text = $"平均丢包 {avgLoss:F0}%";
        }
        else
        {
            TxtKpiAvgMs.Text = "-- ms";
            TxtKpiAvgLoss.Text = "等待探测样本";
        }

        TxtKpiInterfaces.Text = details.Interfaces.Count.ToString();

        TargetsList.ItemsSource = details.Targets
            .Select(t =>
            {
                var barPct = !t.Reachable || t.CurrentMs is null
                    ? 100.0
                    : Math.Clamp(t.CurrentMs.Value / 1.5, 6.0, 100.0);
                return new TargetVm(
                    t.Id,
                    t.Name,
                    $"{t.Host} ({t.Mode})",
                    t.Reachable,
                    t.Reachable ? "可达" : "超时",
                    t.Reachable && t.CurrentMs is not null ? $"{t.CurrentMs:F1} ms" : "超时",
                    barPct,
                    $"均值 {t.AvgMs:F1} ms | 抖动 {t.JitterMs:F1} ms | 丢包 {t.LossPercent:F0}%");
            })
            .ToList();

        if (details.Wifi.Connected)
        {
            TxtKpiWifi.Text = $"{details.Wifi.SignalPercent}%";
            TxtKpiWifiRssi.Text = $"{details.Wifi.RssiDbm} dBm";
            RingWifiSignal.Value = Math.Clamp(details.Wifi.SignalPercent, 0, 100);
            RingWifiSignal.CenterText = $"{details.Wifi.SignalPercent}%";

            TxtWifiSsid.Text = $"{details.Wifi.Ssid} ({details.Wifi.PhyType})";
            TxtWifiSignal.Text = $"信号 {details.Wifi.SignalPercent}% | {details.Wifi.RssiDbm} dBm";
            TxtWifiRate.Text = $"接收 {details.Wifi.RxMbps} Mbps | 发送 {details.Wifi.TxMbps} Mbps";
        }
        else
        {
            TxtKpiWifi.Text = "有线";
            TxtKpiWifiRssi.Text = "未连接 Wi-Fi";
            RingWifiSignal.Value = 0;
            RingWifiSignal.CenterText = "--";

            TxtWifiSsid.Text = "未连接无线网络";
            TxtWifiSignal.Text = "信号 --";
            TxtWifiRate.Text = "速率 --";
        }

        InterfacesList.ItemsSource = details.Interfaces
            .Select(i => new InterfaceVm(
                i.Name,
                $"IP {string.Join(", ", i.IpAddresses)} | 网关 {string.Join(", ", i.Gateways)}"))
            .ToList();
    }

    private async void BtnEnableModule_Click(object sender, RoutedEventArgs e)
    {
        BtnEnableModule.IsEnabled = false;
        try { await _onToggleModule(ModuleId.NetProbe, true); }
        finally { BtnEnableModule.IsEnabled = true; }
    }

    private async void BtnAddTarget_Click(object sender, RoutedEventArgs e)
    {
        var name = TxtTargetName.Text.Trim();
        var host = TxtTargetHost.Text.Trim();
        if (string.IsNullOrEmpty(host)) return;

        _config.NetProbeTargets.Add(new NetProbeTargetConfig
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = string.IsNullOrEmpty(name) ? host : name,
            Host = host,
            Mode = "ICMP",
            Port = 0
        });
        TxtTargetName.Text = string.Empty;
        TxtTargetHost.Text = string.Empty;
        await _onSaveConfig(_config.Clone());
        await _client.UpdateNetProbeTargetsAsync(_config.NetProbeTargets);
        ShowStatus($"已添加目标 {host}");
    }

    private async void BtnRemoveTarget_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        _config.NetProbeTargets.RemoveAll(t => t.Id == id);
        await _onSaveConfig(_config.Clone());
        await _client.UpdateNetProbeTargetsAsync(_config.NetProbeTargets);
        ShowStatus("已移除探测目标");
    }
}
