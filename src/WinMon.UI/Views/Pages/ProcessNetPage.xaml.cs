using System.Windows;
using System.Windows.Controls;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class ProcessNetPage : UserControl
{
    public sealed record ProcessRowVm(
        int Pid,
        string Name,
        string ExePath,
        string SubLabel,
        string CpuText,
        string MemText,
        string DiskText,
        string ProtectLabel,
        bool CanKill,
        bool HasExePath,
        bool IsBlocked,
        string FirewallLabel);

    public sealed record ConnectionRowVm(
        string Protocol,
        string LocalEndpoint,
        string RemoteEndpoint,
        string State,
        string ProcessName,
        bool CanClose,
        NetworkConnectionDto Raw);

    public sealed record NicRowVm(string Name, string Status, bool IsUp, string ToggleLabel);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly SupervisorClient _client;
    private ProcessNetDetailsDto? _lastDetails;

    public ProcessNetPage(Func<ModuleId, bool, Task> onToggleModule, SupervisorClient client)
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

    public void UpdateDetails(ProcessNetDetailsDto details)
    {
        _lastDetails = details;
        RenderFiltered();
    }

    private void Seg_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ViewProcs.Visibility = ReferenceEquals(sender, SegProcs) ? Visibility.Visible : Visibility.Collapsed;
        ViewConns.Visibility = ReferenceEquals(sender, SegConns) ? Visibility.Visible : Visibility.Collapsed;
        ViewFirewall.Visibility = ReferenceEquals(sender, SegFirewall) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderFiltered()
    {
        if (_lastDetails is null) return;
        var filter = TxtFilter.Text?.Trim() ?? string.Empty;

        var procRows = new List<ProcessRowVm>();
        foreach (var p in _lastDetails.Processes)
        {
            if (!string.IsNullOrEmpty(filter) &&
                !p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !p.Pid.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            procRows.Add(new ProcessRowVm(
                p.Pid,
                p.Name,
                p.ExePath,
                $"PID {p.Pid} | PPID {p.ParentPid}",
                $"{p.CpuPercent:F1}%",
                FormatHelper.FormatMegabytes(p.WorkingSetBytes),
                FormatHelper.FormatSpeed(p.DiskReadBps + p.DiskWriteBps),
                p.IsProtected ? "系统保护" : (p.IsBlockedByFirewall ? "已断网" : "普通"),
                !p.IsProtected,
                !string.IsNullOrEmpty(p.ExePath) && !p.IsProtected,
                p.IsBlockedByFirewall,
                p.IsBlockedByFirewall ? "放行" : "断网"));

            if (procRows.Count >= 80) break;
        }
        ProcessesList.ItemsSource = procRows;
        TxtProcCount.Text = $"{_lastDetails.Processes.Count} 项";

        BlockedList.ItemsSource = _lastDetails.BlockedApps;
        AdaptersList.ItemsSource = _lastDetails.Adapters
            .Select(a =>
            {
                var up = string.Equals(a.Status, "Up", StringComparison.OrdinalIgnoreCase);
                return new NicRowVm(a.Name, a.Description, up, up ? "禁用" : "启用");
            })
            .ToList();

        var connRows = new List<ConnectionRowVm>();
        foreach (var c in _lastDetails.Connections)
        {
            if (!string.IsNullOrEmpty(filter) &&
                !c.ProcessName.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !c.LocalPort.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            connRows.Add(new ConnectionRowVm(
                c.Protocol,
                $"{c.LocalAddress}:{c.LocalPort}",
                c.Protocol == "TCP" ? $"{c.RemoteAddress}:{c.RemotePort}" : "*",
                c.State,
                $"{c.ProcessName} ({c.Pid})",
                c.Protocol == "TCP" && c.State == "ESTABLISHED",
                c));

            if (connRows.Count >= 100) break;
        }
        ConnectionsList.ItemsSource = connRows;
        TxtConnCount.Text = $"{_lastDetails.Connections.Count} 项";
    }

    private void TxtFilter_TextChanged(object sender, TextChangedEventArgs e) => RenderFiltered();

    private async void BtnEnableModule_Click(object sender, RoutedEventArgs e)
    {
        BtnEnableModule.IsEnabled = false;
        try { await _onToggleModule(ModuleId.ProcessNet, true); }
        finally { BtnEnableModule.IsEnabled = true; }
    }

    private async void BtnCleanMemory_Click(object sender, RoutedEventArgs e)
    {
        BtnCleanMemory.IsEnabled = false;
        try
        {
            var res = await _client.CleanMemoryAsync();
            TxtStatusMsg.Text = res?.Message ?? "内存清理失败";
        }
        finally { BtnCleanMemory.IsEnabled = true; }
    }

    private async void BtnKillProcess_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProcessRowVm vm }) return;
        var confirm = MessageBox.Show($"确认结束进程 {vm.Name} (PID {vm.Pid}) 吗", "操作确认", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var resp = await _client.KillProcessAsync(vm.Pid, includeTree: false);
        TxtStatusMsg.Text = resp.Success ? $"已结束进程 {vm.Name}" : resp.Error ?? "操作失败";
    }

    private async void BtnToggleFirewall_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProcessRowVm vm }) return;
        var block = !vm.IsBlocked;
        var actionText = block ? "阻断联网" : "恢复放行";
        var confirm = MessageBox.Show($"确认对 {vm.Name} 执行{actionText}吗", "防火墙确认", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var resp = await _client.SetAppFirewallBlockAsync(vm.ExePath, block);
        TxtStatusMsg.Text = resp.Success ? $"{vm.Name} 已{actionText}" : resp.Error ?? "防火墙规则操作失败";
    }

    private async void BtnUnblockRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string exePath }) return;
        var resp = await _client.SetAppFirewallBlockAsync(exePath, false);
        TxtStatusMsg.Text = resp.Success ? "已移除防火墙阻断规则" : resp.Error ?? "移除失败";
    }

    private async void BtnToggleNic_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NicRowVm vm }) return;
        var next = !vm.IsUp;
        var confirm = MessageBox.Show($"确认{(next ? "启用" : "禁用")}网卡 {vm.Name} 吗", "网卡确认", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var resp = await _client.SetNicEnabledAsync(vm.Name, next);
        TxtStatusMsg.Text = resp.Success ? $"网卡 {vm.Name} 状态已切换" : resp.Error ?? "切换失败";
    }

    private async void BtnCloseTcp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NetworkConnectionDto conn }) return;
        var confirm = MessageBox.Show($"确认断开连接 {conn.RemoteAddress}:{conn.RemotePort} 吗", "连接确认", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var resp = await _client.CloseTcpConnectionAsync(conn.LocalAddress, conn.LocalPort, conn.RemoteAddress, conn.RemotePort);
        TxtStatusMsg.Text = resp.Success ? "连接已断开" : resp.Error ?? "断开失败";
    }
}
