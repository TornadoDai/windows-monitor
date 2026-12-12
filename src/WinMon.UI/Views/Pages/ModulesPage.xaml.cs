using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class ModulesPage : UserControl
{
    public sealed record ModuleRowVm(
        ModuleId ModuleId,
        string DisplayName,
        string Subtitle,
        string StateText,
        string PidText,
        string MemoryText,
        string CpuText,
        bool Enabled,
        bool CanToggle);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly Action<SurfaceConfig> _onSurfaceChanged;
    private SurfaceConfig _surfaceConfig = new();

    public ModulesPage(Func<ModuleId, bool, Task> onToggleModule, Action<SurfaceConfig> onSurfaceChanged)
    {
        InitializeComponent();
        _onToggleModule = onToggleModule;
        _onSurfaceChanged = onSurfaceChanged;
    }

    public void UpdateState(SystemStateDto state)
    {
        _surfaceConfig = state.Config.Surfaces;
        ChkTray.IsChecked = _surfaceConfig.ShowTray;
        ChkWidget.IsChecked = _surfaceConfig.ShowFloatingWidget;
        ChkTaskbar.IsChecked = _surfaceConfig.ShowTaskbarStrip;
        ChkHud.IsChecked = _surfaceConfig.ShowGameHud;

        using var self = Process.GetCurrentProcess();
        self.Refresh();

        long totalBytes = state.Supervisor.WorkingSetBytes + self.WorkingSet64;
        var activeCount = 0;

        TxtSupMem.Text = FormatHelper.FormatMegabytes(state.Supervisor.WorkingSetBytes);
        TxtSupSub.Text = $"PID {state.Supervisor.Pid} | CPU {state.Supervisor.CpuPercent:F1}%";
        TxtUiMem.Text = FormatHelper.FormatMegabytes(self.WorkingSet64);

        var rows = new List<ModuleRowVm>(state.Modules.Count);
        foreach (var m in state.Modules)
        {
            var desc = ModuleCatalog.Get(m.ModuleId);
            if (m.State is ModuleState.Running or ModuleState.Degraded)
            {
                activeCount++;
                totalBytes += m.WorkingSetBytes;
            }

            var (title, scope) = GetModuleLabel(m.ModuleId);
            var adminTag = desc.RequiresAdmin ? "需管理员权限" : "标准权限";
            var milestoneTag = adminTag;
            var stateText = m.State switch
            {
                ModuleState.Running => "运行中",
                ModuleState.Degraded => m.StatusMessage,
                ModuleState.Starting => "启动中",
                ModuleState.Stopping => "停止中",
                ModuleState.Faulted => m.StatusMessage,
                _ => "已停止"
            };

            rows.Add(new ModuleRowVm(
                m.ModuleId,
                title,
                $"{scope} | {milestoneTag}",
                stateText,
                m.Pid > 0 ? $"PID {m.Pid}" : "--",
                m.WorkingSetBytes > 0 ? FormatHelper.FormatMegabytes(m.WorkingSetBytes) : "0 MB",
                m.Pid > 0 ? $"{m.CpuPercent:F1}%" : "--",
                m.Enabled,
                desc.ImplementedMilestone <= 3));
        }

        TxtTotalMem.Text = FormatHelper.FormatMegabytes(totalBytes);
        TxtActiveWorkers.Text = $"活跃服务 {activeCount} 项";
        ModulesList.ItemsSource = rows;
    }

    private static (string Title, string Scope) GetModuleLabel(ModuleId id) => id switch
    {
        ModuleId.CorePerf => ("核心性能监控", "CPU / 内存 / 磁盘 / 网卡 / 基础 GPU"),
        ModuleId.Hardware => ("硬件深度传感器", "温度 / 风扇转速 / 功耗 / 电压 / SMART"),
        ModuleId.ProcessNet => ("进程与网络控制", "进程树 / 端口连接 / 防火墙断网 / 内存清理"),
        ModuleId.Activity => ("应用使用行为", "前台软件时长 / 空闲与锁屏分割"),
        ModuleId.SystemInfo => ("系统与外设状态", "电源计划 / USB 与蓝牙 / 服务 / 启动项 / 事件"),
        ModuleId.NetProbe => ("网络质量探测", "ICMP 与 TCP 延迟 / 丢包 / Wi-Fi 信号"),
        ModuleId.Telemetry => ("分级归档与时序库", "SQLite WAL / CSV 与 JSON / Prometheus / InfluxDB"),
        ModuleId.Automation => ("智能告警与联动", "复合阈值 / 多渠道 Webhook / 自动脚本"),
        ModuleId.WebMirror => ("局域网 Web 镜像", "只读实时面板 / Token 鉴权"),
        _ => (id.ToString(), string.Empty)
    };

    private async void ModuleToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox cb && cb.Tag is ModuleId id)
        {
            cb.IsEnabled = false;
            try
            {
                await _onToggleModule(id, cb.IsChecked == true);
            }
            finally
            {
                cb.IsEnabled = true;
            }
        }
    }

    private void SurfaceToggle_Click(object sender, RoutedEventArgs e)
    {
        _surfaceConfig.ShowTray = ChkTray.IsChecked == true;
        _surfaceConfig.ShowFloatingWidget = ChkWidget.IsChecked == true;
        _surfaceConfig.ShowTaskbarStrip = ChkTaskbar.IsChecked == true;
        _surfaceConfig.ShowGameHud = ChkHud.IsChecked == true;
        _onSurfaceChanged(_surfaceConfig);
    }
}
