using System.Windows;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;
using WinMon.UI.Services;
using WinMon.UI.Views.Pages;

namespace WinMon.UI.Views;

public partial class MainWindow : Window
{
    public enum TabKind
    {
        Overview,
        Hardware,
        ProcessNet,
        Activity,
        SystemInfo,
        NetProbe,
        History,
        Alerts,
        Modules,
        Settings
    }

    private readonly OverviewPage _overviewPage;
    private readonly HardwarePage _hardwarePage;
    private readonly ProcessNetPage _processNetPage;
    private readonly ActivityPage _activityPage;
    private readonly SystemPage _systemPage;
    private readonly NetProbePage _netProbePage;
    private readonly HistoryPage _historyPage;
    private readonly AlertsPage _alertsPage;
    private readonly ModulesPage _modulesPage;
    private readonly SettingsPage _settingsPage;
    private readonly Action<TabKind> _onTabChanged;
    private readonly Action<SkinId> _onSkinChanged;
    private readonly Action _onOpenMonitorWall;

    public TabKind ActiveTab { get; private set; } = TabKind.Overview;

    public MainWindow(
        SupervisorClient client,
        Func<ModuleId, bool, Task> onToggleModule,
        Action<SurfaceConfig> onSurfaceChanged,
        Action<SkinId> onSkinChanged,
        Func<AppConfig, Task> onConfigUpdated,
        Func<Task> onRestoreBios,
        Action onRunWizard,
        Action<TabKind> onTabChanged,
        Func<MonitoringPreset, Task> onApplyPreset,
        Action onOpenMonitorWall)
    {
        InitializeComponent();
        _onTabChanged = onTabChanged;
        _onSkinChanged = onSkinChanged;
        _onOpenMonitorWall = onOpenMonitorWall;

        _overviewPage = new OverviewPage();
        _hardwarePage = new HardwarePage(onToggleModule, onConfigUpdated, onRestoreBios);
        _processNetPage = new ProcessNetPage(onToggleModule, client);
        _activityPage = new ActivityPage(onToggleModule);
        _systemPage = new SystemPage(onToggleModule, client);
        _netProbePage = new NetProbePage(onToggleModule, onConfigUpdated, client);
        _historyPage = new HistoryPage(onToggleModule, client);
        _alertsPage = new AlertsPage(onToggleModule, onConfigUpdated, client);
        _modulesPage = new ModulesPage(onToggleModule, onSurfaceChanged, onApplyPreset, onOpenMonitorWall);
        _settingsPage = new SettingsPage(client, onSkinChanged, cfg => _ = onConfigUpdated(cfg), onRunWizard);

        PageHost.Content = _overviewPage;
        TxtPageTitle.Text = "概览";
        UpdateSidebarMeta(ThemeManager.CurrentSkin);
        SourceInitialized += (_, _) => Win32OverlayHelper.ApplyWindowCornerPreference(this, ThemeManager.CurrentSkin == SkinId.CyberCockpit);
        ThemeManager.SkinChanged += UpdateSidebarMeta;
        Closed += (_, _) => ThemeManager.SkinChanged -= UpdateSidebarMeta;
    }

    public void SelectTabForCapture(TabKind tab)
    {
        switch (tab)
        {
            case TabKind.Overview: NavOverview.IsChecked = true; break;
            case TabKind.Hardware: NavHardware.IsChecked = true; break;
            case TabKind.ProcessNet: NavProcessNet.IsChecked = true; break;
            case TabKind.Activity: NavActivity.IsChecked = true; break;
            case TabKind.SystemInfo: NavSystem.IsChecked = true; break;
            case TabKind.NetProbe: NavNetProbe.IsChecked = true; break;
            case TabKind.History: NavHistory.IsChecked = true; break;
            case TabKind.Alerts: NavAlerts.IsChecked = true; break;
            case TabKind.Modules: NavModules.IsChecked = true; break;
            case TabKind.Settings: NavSettings.IsChecked = true; break;
        }
    }

    public void UpdateSidebarMeta(SkinId skin)
    {
        TxtSidebarSkin.Text = skin switch
        {
            SkinId.CyberCockpit => "赛博监控舱",
            SkinId.PrecisionLight => "精密浅色",
            _ => "精密深色"
        };
        TxtSidebarRole.Text = ElevationHelper.IsAdministrator() ? "管理员权限" : "标准权限";
        QuickSkinDark.IsChecked = skin == SkinId.PrecisionDark;
        QuickSkinCyber.IsChecked = skin == SkinId.CyberCockpit;
        QuickSkinLight.IsChecked = skin == SkinId.PrecisionLight;
        Win32OverlayHelper.ApplyWindowCornerPreference(this, skin == SkinId.CyberCockpit);
    }

    private void QuickSkin_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, QuickSkinCyber)) _onSkinChanged(SkinId.CyberCockpit);
        else if (ReferenceEquals(sender, QuickSkinLight)) _onSkinChanged(SkinId.PrecisionLight);
        else _onSkinChanged(SkinId.PrecisionDark);
    }

    public void UpdateFastTelemetry(CorePerfSnapshot core, HardwareSnapshot hw)
    {
        if (ActiveTab == TabKind.Overview)
        {
            _overviewPage.UpdateSnapshot(core, hw);
        }
        else if (ActiveTab == TabKind.Hardware)
        {
            _hardwarePage.UpdateSnapshot(hw);
        }
    }

    public void UpdateSystemState(SystemStateDto state)
    {
        bool IsOn(ModuleId id) => state.Modules.Any(m => m.ModuleId == id && m.Enabled);

        _hardwarePage.SetModuleEnabled(IsOn(ModuleId.Hardware));
        _hardwarePage.BindConfig(state.Config);
        _processNetPage.SetModuleEnabled(IsOn(ModuleId.ProcessNet));
        _activityPage.SetModuleEnabled(IsOn(ModuleId.Activity));
        _systemPage.SetModuleEnabled(IsOn(ModuleId.SystemInfo));
        _netProbePage.SetModuleEnabled(IsOn(ModuleId.NetProbe));
        _netProbePage.BindConfig(state.Config);
        _historyPage.SetModuleEnabled(IsOn(ModuleId.Telemetry));
        _alertsPage.SetModuleEnabled(IsOn(ModuleId.Automation));
        _alertsPage.BindConfig(state.Config);

        if (ActiveTab == TabKind.Modules)
        {
            _modulesPage.UpdateState(state);
        }
        else if (ActiveTab == TabKind.Settings)
        {
            _settingsPage.BindConfig(state.Config);
        }
    }

    public void UpdateCoreDetails(CoreDetailsDto details) => _overviewPage.UpdateDetails(details);
    public void UpdateHardwareDetails(HardwareDetailsDto details) => _hardwarePage.UpdateDetails(details);
    public void UpdateProcessNetDetails(ProcessNetDetailsDto details) => _processNetPage.UpdateDetails(details);
    public void UpdateActivityDetails(ActivityDetailsDto details) => _activityPage.UpdateDetails(details);
    public void UpdateSystemInfoDetails(SystemInfoDetailsDto details) => _systemPage.UpdateDetails(details);
    public void UpdateNetProbeDetails(NetProbeDetailsDto details) => _netProbePage.UpdateDetails(details);
    public Task RefreshHistoryAsync() => _historyPage.RefreshAsync();
    public Task RefreshAlertsAsync() => _alertsPage.RefreshLogsAsync();

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        if (ReferenceEquals(sender, NavOverview)) { ActiveTab = TabKind.Overview; TxtPageTitle.Text = "概览"; PageHost.Content = _overviewPage; }
        else if (ReferenceEquals(sender, NavHardware)) { ActiveTab = TabKind.Hardware; TxtPageTitle.Text = "硬件与风扇"; PageHost.Content = _hardwarePage; }
        else if (ReferenceEquals(sender, NavProcessNet)) { ActiveTab = TabKind.ProcessNet; TxtPageTitle.Text = "进程与网络"; PageHost.Content = _processNetPage; }
        else if (ReferenceEquals(sender, NavActivity)) { ActiveTab = TabKind.Activity; TxtPageTitle.Text = "应用时长"; PageHost.Content = _activityPage; }
        else if (ReferenceEquals(sender, NavSystem)) { ActiveTab = TabKind.SystemInfo; TxtPageTitle.Text = "系统与外设"; PageHost.Content = _systemPage; }
        else if (ReferenceEquals(sender, NavNetProbe)) { ActiveTab = TabKind.NetProbe; TxtPageTitle.Text = "网络探测"; PageHost.Content = _netProbePage; }
        else if (ReferenceEquals(sender, NavHistory)) { ActiveTab = TabKind.History; TxtPageTitle.Text = "历史与导出"; PageHost.Content = _historyPage; }
        else if (ReferenceEquals(sender, NavAlerts)) { ActiveTab = TabKind.Alerts; TxtPageTitle.Text = "告警与联动"; PageHost.Content = _alertsPage; }
        else if (ReferenceEquals(sender, NavModules)) { ActiveTab = TabKind.Modules; TxtPageTitle.Text = "模块控制中心"; PageHost.Content = _modulesPage; }
        else if (ReferenceEquals(sender, NavSettings)) { ActiveTab = TabKind.Settings; TxtPageTitle.Text = "设置"; PageHost.Content = _settingsPage; }

        _onTabChanged(ActiveTab);
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnMaximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void BtnMonitorWall_Click(object sender, RoutedEventArgs e) => _onOpenMonitorWall();

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
