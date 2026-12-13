using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class ModulesPage : UserControl
{
    public sealed record ModuleRowVm(
        ModuleId ModuleId,
        Geometry? IconGeometry,
        string DisplayName,
        string Subtitle,
        string StateText,
        string StateKind,
        string PidText,
        string MemoryText,
        string CpuText,
        bool Enabled,
        bool CanToggle);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly Action<SurfaceConfig> _onSurfaceChanged;
    private readonly Func<MonitoringPreset, Task> _onApplyPreset;
    private readonly Action _onOpenMonitorWall;
    private SurfaceConfig _surfaceConfig = new();

    public ModulesPage(
        Func<ModuleId, bool, Task> onToggleModule,
        Action<SurfaceConfig> onSurfaceChanged,
        Func<MonitoringPreset, Task> onApplyPreset,
        Action onOpenMonitorWall)
    {
        InitializeComponent();
        _onToggleModule = onToggleModule;
        _onSurfaceChanged = onSurfaceChanged;
        _onApplyPreset = onApplyPreset;
        _onOpenMonitorWall = onOpenMonitorWall;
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

            var (title, scope, iconKey) = GetModuleMeta(m.ModuleId);
            var adminTag = desc.RequiresAdmin ? "需管理员权限" : "标准权限";
            var (stateText, stateKind) = m.State switch
            {
                ModuleState.Running => ("运行中", "running"),
                ModuleState.Degraded => (string.IsNullOrWhiteSpace(m.StatusMessage) ? "降级运行" : m.StatusMessage, "degraded"),
                ModuleState.Starting => ("启动中", "degraded"),
                ModuleState.Stopping => ("停止中", "stopped"),
                ModuleState.Faulted => (string.IsNullOrWhiteSpace(m.StatusMessage) ? "异常" : m.StatusMessage, "faulted"),
                _ => ("已停止", "stopped")
            };

            rows.Add(new ModuleRowVm(
                m.ModuleId,
                TryFindResource(iconKey) as Geometry,
                title,
                $"{scope} | {adminTag}",
                stateText,
                stateKind,
                m.Pid > 0 ? $"PID {m.Pid}" : "--",
                m.WorkingSetBytes > 0 ? FormatHelper.FormatMegabytes(m.WorkingSetBytes) : "0 MB",
                m.Pid > 0 ? $"{m.CpuPercent:F1}%" : "--",
                m.Enabled,
                desc.ImplementedMilestone <= 3));
        }

        var totalModules = Math.Max(1, state.Modules.Count);
        TxtTotalMem.Text = FormatHelper.FormatMegabytes(totalBytes);
        TxtActiveWorkers.Text = $"活跃服务 {activeCount} / {state.Modules.Count} 项";
        RingActiveModules.Value = activeCount * 100.0 / totalModules;
        RingActiveModules.CenterText = $"{activeCount}/{state.Modules.Count}";

        ModulesList.ItemsSource = rows;
        SyncMatchingPreset(state);
    }

    private void SyncMatchingPreset(SystemStateDto state)
    {
        bool On(ModuleId id) => state.Modules.Any(m => m.ModuleId == id && m.Enabled);
        var onlyCore = state.Modules.Count(m => m.Enabled) <= 1 && On(ModuleId.CorePerf);
        var isGame = On(ModuleId.Hardware) && state.Config.Surfaces.ShowGameHud && !On(ModuleId.Telemetry);
        var isPro = On(ModuleId.Telemetry) && On(ModuleId.Activity) && On(ModuleId.WebMirror);
        var isWall = On(ModuleId.Hardware) && On(ModuleId.ProcessNet) && !state.Config.Surfaces.ShowGameHud && !isPro;

        RadPresetLite.IsChecked = onlyCore;
        RadPresetGame.IsChecked = isGame;
        RadPresetWall.IsChecked = isWall;
        RadPresetPro.IsChecked = isPro;
    }

    private async Task ApplyPresetAsync(MonitoringPreset preset, string label)
    {
        TxtPresetStatus.Visibility = Visibility.Visible;
        TxtPresetStatus.Text = $"正在应用 {label}...";
        await _onApplyPreset(preset);
        TxtPresetStatus.Text = $"已应用 {label}";
    }

    private async void PresetLite_Click(object sender, RoutedEventArgs e) => await ApplyPresetAsync(MonitoringPreset.DailyLite, "日常极简");
    private async void PresetGame_Click(object sender, RoutedEventArgs e) => await ApplyPresetAsync(MonitoringPreset.GamingHud, "游戏温控");
    private async void PresetWall_Click(object sender, RoutedEventArgs e) => await ApplyPresetAsync(MonitoringPreset.DualScreenWall, "副屏图表墙");
    private async void PresetPro_Click(object sender, RoutedEventArgs e) => await ApplyPresetAsync(MonitoringPreset.FullPro, "全能留档");
    private void BtnOpenMonitorWall_Click(object sender, RoutedEventArgs e) => _onOpenMonitorWall();

    private static (string Title, string Scope, string IconKey) GetModuleMeta(ModuleId id) => id switch
    {
        ModuleId.CorePerf => ("核心性能监控", "CPU / 内存 / 磁盘 / 网卡 / 基础 GPU", "IconOverview"),
        ModuleId.Hardware => ("硬件深度传感器", "温度 / 风扇转速 / 功耗 / 电压 / SMART", "IconCpu"),
        ModuleId.ProcessNet => ("进程与网络控制", "进程树 / 端口连接 / 防火墙断网 / 内存清理", "IconList"),
        ModuleId.Activity => ("应用使用行为", "前台软件时长 / 空闲与锁屏分割", "IconClock"),
        ModuleId.SystemInfo => ("系统与外设状态", "电源计划 / USB 与蓝牙 / 服务 / 启动项 / 事件", "IconMonitor"),
        ModuleId.NetProbe => ("网络质量探测", "ICMP 与 TCP 延迟 / 丢包 / Wi-Fi 信号", "IconWifi"),
        ModuleId.Telemetry => ("分级归档与时序库", "SQLite WAL / CSV 与 JSON / Prometheus / InfluxDB", "IconDatabase"),
        ModuleId.Automation => ("智能告警与联动", "复合阈值 / 多渠道 Webhook / 自动脚本", "IconBell"),
        ModuleId.WebMirror => ("局域网 Web 镜像", "只读实时面板 / Cookie 令牌鉴权", "IconGlobe"),
        _ => (id.ToString(), string.Empty, "IconModulesGrid")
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
