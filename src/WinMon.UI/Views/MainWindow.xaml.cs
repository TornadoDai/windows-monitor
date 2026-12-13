using System.Windows;
using System.Windows.Media;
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

    private readonly SupervisorClient _client;
    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly Action<SurfaceConfig> _onSurfaceChanged;
    private readonly Action<SkinId> _onSkinChanged;
    private readonly Func<AppConfig, Task> _onConfigUpdated;
    private readonly Func<Task> _onRestoreBios;
    private readonly Action _onRunWizard;
    private readonly Action<TabKind> _onTabChanged;
    private readonly Func<MonitoringPreset, Task> _onApplyPreset;
    private readonly Action _onOpenMonitorWall;

    private readonly OverviewPage _overviewPage;
    private HardwarePage? _hardwarePage;
    private ProcessNetPage? _processNetPage;
    private ActivityPage? _activityPage;
    private SystemPage? _systemPage;
    private NetProbePage? _netProbePage;
    private HistoryPage? _historyPage;
    private AlertsPage? _alertsPage;
    private ModulesPage? _modulesPage;
    private SettingsPage? _settingsPage;

    private SystemStateDto? _lastState;
    private CorePerfSnapshot _lastCore;
    private HardwareSnapshot _lastHw;
    private bool _hasFastSnapshot;
    private HardwareDetailsDto? _lastHardwareDetails;
    private ProcessNetDetailsDto? _lastProcessNetDetails;
    private ActivityDetailsDto? _lastActivityDetails;
    private SystemInfoDetailsDto? _lastSystemInfoDetails;
    private NetProbeDetailsDto? _lastNetProbeDetails;
    private bool _suppressNavChecked;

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
        _client = client;
        _onToggleModule = onToggleModule;
        _onSurfaceChanged = onSurfaceChanged;
        _onSkinChanged = onSkinChanged;
        _onConfigUpdated = onConfigUpdated;
        _onRestoreBios = onRestoreBios;
        _onRunWizard = onRunWizard;
        _onTabChanged = onTabChanged;
        _onApplyPreset = onApplyPreset;
        _onOpenMonitorWall = onOpenMonitorWall;

        // Keep OverviewPage warm on startup; all secondary pages instantiate lazily on first visit
        _overviewPage = new OverviewPage();
        PageHost.Content = _overviewPage;
        TxtPageTitle.Text = "概览";
        SetHeaderIcon("IconOverview");

        UpdateSidebarMeta(ThemeManager.CurrentSkin);
        SourceInitialized += (_, _) => Win32OverlayHelper.ApplyWindowCornerPreference(this, ThemeManager.CurrentSkin == SkinId.CyberCockpit);
        ThemeManager.SkinChanged += UpdateSidebarMeta;
        Closed += (_, _) => ThemeManager.SkinChanged -= UpdateSidebarMeta;
    }

    private bool IsModuleEnabled(ModuleId id)
        => _lastState?.Modules.Any(m => m.ModuleId == id && m.Enabled) == true;

    private HardwarePage GetOrCreateHardwarePage()
    {
        if (_hardwarePage is null)
        {
            _hardwarePage = new HardwarePage(_onToggleModule, _onConfigUpdated, _onRestoreBios);
            if (_lastState is not null)
            {
                _hardwarePage.SetModuleEnabled(IsModuleEnabled(ModuleId.Hardware));
                _hardwarePage.BindConfig(_lastState.Config);
            }
            if (_hasFastSnapshot)
            {
                _hardwarePage.UpdateSnapshot(_lastHw);
            }
            if (_lastHardwareDetails is not null)
            {
                _hardwarePage.UpdateDetails(_lastHardwareDetails);
            }
        }
        return _hardwarePage;
    }

    private ProcessNetPage GetOrCreateProcessNetPage()
    {
        if (_processNetPage is null)
        {
            _processNetPage = new ProcessNetPage(_onToggleModule, _client);
            if (_lastState is not null)
            {
                _processNetPage.SetModuleEnabled(IsModuleEnabled(ModuleId.ProcessNet));
            }
            if (_lastProcessNetDetails is not null)
            {
                _processNetPage.UpdateDetails(_lastProcessNetDetails);
            }
        }
        return _processNetPage;
    }

    private ActivityPage GetOrCreateActivityPage()
    {
        if (_activityPage is null)
        {
            _activityPage = new ActivityPage(_onToggleModule);
            if (_lastState is not null)
            {
                _activityPage.SetModuleEnabled(IsModuleEnabled(ModuleId.Activity));
            }
            if (_lastActivityDetails is not null)
            {
                _activityPage.UpdateDetails(_lastActivityDetails);
            }
        }
        return _activityPage;
    }

    private SystemPage GetOrCreateSystemPage()
    {
        if (_systemPage is null)
        {
            _systemPage = new SystemPage(_onToggleModule, _client);
            if (_lastState is not null)
            {
                _systemPage.SetModuleEnabled(IsModuleEnabled(ModuleId.SystemInfo));
            }
            if (_lastSystemInfoDetails is not null)
            {
                _systemPage.UpdateDetails(_lastSystemInfoDetails);
            }
        }
        return _systemPage;
    }

    private NetProbePage GetOrCreateNetProbePage()
    {
        if (_netProbePage is null)
        {
            _netProbePage = new NetProbePage(_onToggleModule, _onConfigUpdated, _client);
            if (_lastState is not null)
            {
                _netProbePage.SetModuleEnabled(IsModuleEnabled(ModuleId.NetProbe));
                _netProbePage.BindConfig(_lastState.Config);
            }
            if (_lastNetProbeDetails is not null)
            {
                _netProbePage.UpdateDetails(_lastNetProbeDetails);
            }
        }
        return _netProbePage;
    }

    private HistoryPage GetOrCreateHistoryPage()
    {
        if (_historyPage is null)
        {
            _historyPage = new HistoryPage(_onToggleModule, _client);
            if (_lastState is not null)
            {
                _historyPage.SetModuleEnabled(IsModuleEnabled(ModuleId.Telemetry));
            }
        }
        return _historyPage;
    }

    private AlertsPage GetOrCreateAlertsPage()
    {
        if (_alertsPage is null)
        {
            _alertsPage = new AlertsPage(_onToggleModule, _onConfigUpdated, _client);
            if (_lastState is not null)
            {
                _alertsPage.SetModuleEnabled(IsModuleEnabled(ModuleId.Automation));
                _alertsPage.BindConfig(_lastState.Config);
            }
        }
        return _alertsPage;
    }

    private ModulesPage GetOrCreateModulesPage()
    {
        if (_modulesPage is null)
        {
            _modulesPage = new ModulesPage(_onToggleModule, _onSurfaceChanged, _onApplyPreset, _onOpenMonitorWall);
            if (_lastState is not null)
            {
                _modulesPage.UpdateState(_lastState);
            }
        }
        return _modulesPage;
    }

    private SettingsPage GetOrCreateSettingsPage()
    {
        if (_settingsPage is null)
        {
            _settingsPage = new SettingsPage(_client, _onSkinChanged, cfg => _ = _onConfigUpdated(cfg), _onRunWizard);
            if (_lastState is not null)
            {
                _settingsPage.BindConfig(_lastState.Config);
            }
        }
        return _settingsPage;
    }

    private void SetHeaderIcon(string iconResourceKey)
    {
        if (TryFindResource(iconResourceKey) is Geometry geom)
        {
            PageIconPath.Data = geom;
        }
    }

    private void SwitchToTab(TabKind tab, bool notify)
    {
        ActiveTab = tab;
        switch (tab)
        {
            case TabKind.Overview:
                TxtPageTitle.Text = "概览";
                SetHeaderIcon("IconOverview");
                PageHost.Content = _overviewPage;
                if (_hasFastSnapshot) _overviewPage.UpdateSnapshot(_lastCore, _lastHw);
                break;

            case TabKind.Hardware:
                TxtPageTitle.Text = "硬件与风扇";
                SetHeaderIcon("IconCpu");
                var hwPage = GetOrCreateHardwarePage();
                PageHost.Content = hwPage;
                if (_hasFastSnapshot) hwPage.UpdateSnapshot(_lastHw);
                break;

            case TabKind.ProcessNet:
                TxtPageTitle.Text = "进程与网络";
                SetHeaderIcon("IconList");
                PageHost.Content = GetOrCreateProcessNetPage();
                break;

            case TabKind.Activity:
                TxtPageTitle.Text = "应用时长";
                SetHeaderIcon("IconClock");
                PageHost.Content = GetOrCreateActivityPage();
                break;

            case TabKind.SystemInfo:
                TxtPageTitle.Text = "系统与外设";
                SetHeaderIcon("IconMonitor");
                PageHost.Content = GetOrCreateSystemPage();
                break;

            case TabKind.NetProbe:
                TxtPageTitle.Text = "网络探测";
                SetHeaderIcon("IconWifi");
                PageHost.Content = GetOrCreateNetProbePage();
                break;

            case TabKind.History:
                TxtPageTitle.Text = "历史与导出";
                SetHeaderIcon("IconChart");
                PageHost.Content = GetOrCreateHistoryPage();
                break;

            case TabKind.Alerts:
                TxtPageTitle.Text = "告警与联动";
                SetHeaderIcon("IconBell");
                PageHost.Content = GetOrCreateAlertsPage();
                break;

            case TabKind.Modules:
                TxtPageTitle.Text = "模块控制中心";
                SetHeaderIcon("IconModulesGrid");
                var modPage = GetOrCreateModulesPage();
                PageHost.Content = modPage;
                if (_lastState is not null) modPage.UpdateState(_lastState);
                break;

            case TabKind.Settings:
                TxtPageTitle.Text = "设置";
                SetHeaderIcon("IconSliders");
                var cfgPage = GetOrCreateSettingsPage();
                PageHost.Content = cfgPage;
                if (_lastState is not null) cfgPage.BindConfig(_lastState.Config);
                break;
        }

        if (notify)
        {
            _onTabChanged(ActiveTab);
        }
    }

    public void SelectTabForCapture(TabKind tab)
    {
        _suppressNavChecked = true;
        try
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
        finally
        {
            _suppressNavChecked = false;
        }

        SwitchToTab(tab, notify: true);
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
        _lastCore = core;
        _lastHw = hw;
        _hasFastSnapshot = true;

        TxtHeaderCpu.Text = $"{core.CpuTotalPercent:F0}%";
        var memPct = core.MemTotalBytes > 0 ? (core.MemUsedBytes * 100.0 / core.MemTotalBytes) : 0;
        TxtHeaderMem.Text = $"{memPct:F0}%";
        var topTemp = Math.Max(hw.CpuPackageTempC, hw.GpuCoreTempC);
        TxtHeaderTemp.Text = topTemp > 0 ? $"{topTemp:F0} °C" : "-- °C";

        if (ActiveTab == TabKind.Overview)
        {
            _overviewPage.UpdateSnapshot(core, hw);
        }
        else if (ActiveTab == TabKind.Hardware)
        {
            _hardwarePage?.UpdateSnapshot(hw);
        }
    }

    public void UpdateSystemState(SystemStateDto state)
    {
        _lastState = state;
        bool IsOn(ModuleId id) => state.Modules.Any(m => m.ModuleId == id && m.Enabled);

        if (_hardwarePage is not null)
        {
            _hardwarePage.SetModuleEnabled(IsOn(ModuleId.Hardware));
            _hardwarePage.BindConfig(state.Config);
        }
        _processNetPage?.SetModuleEnabled(IsOn(ModuleId.ProcessNet));
        _activityPage?.SetModuleEnabled(IsOn(ModuleId.Activity));
        _systemPage?.SetModuleEnabled(IsOn(ModuleId.SystemInfo));
        if (_netProbePage is not null)
        {
            _netProbePage.SetModuleEnabled(IsOn(ModuleId.NetProbe));
            _netProbePage.BindConfig(state.Config);
        }
        _historyPage?.SetModuleEnabled(IsOn(ModuleId.Telemetry));
        if (_alertsPage is not null)
        {
            _alertsPage.SetModuleEnabled(IsOn(ModuleId.Automation));
            _alertsPage.BindConfig(state.Config);
        }

        if (ActiveTab == TabKind.Modules && _modulesPage is not null)
        {
            _modulesPage.UpdateState(state);
        }
        else if (ActiveTab == TabKind.Settings && _settingsPage is not null)
        {
            _settingsPage.BindConfig(state.Config);
        }
    }

    public void UpdateCoreDetails(CoreDetailsDto details) => _overviewPage.UpdateDetails(details);

    public void UpdateHardwareDetails(HardwareDetailsDto details)
    {
        _lastHardwareDetails = details;
        _hardwarePage?.UpdateDetails(details);
    }

    public void UpdateProcessNetDetails(ProcessNetDetailsDto details)
    {
        _lastProcessNetDetails = details;
        _processNetPage?.UpdateDetails(details);
    }

    public void UpdateActivityDetails(ActivityDetailsDto details)
    {
        _lastActivityDetails = details;
        _activityPage?.UpdateDetails(details);
    }

    public void UpdateSystemInfoDetails(SystemInfoDetailsDto details)
    {
        _lastSystemInfoDetails = details;
        _systemPage?.UpdateDetails(details);
    }

    public void UpdateNetProbeDetails(NetProbeDetailsDto details)
    {
        _lastNetProbeDetails = details;
        _netProbePage?.UpdateDetails(details);
    }

    public Task RefreshHistoryAsync()
        => ActiveTab == TabKind.History ? GetOrCreateHistoryPage().RefreshAsync() : (_historyPage?.RefreshAsync() ?? Task.CompletedTask);

    public Task RefreshAlertsAsync()
        => ActiveTab == TabKind.Alerts ? GetOrCreateAlertsPage().RefreshLogsAsync() : (_alertsPage?.RefreshLogsAsync() ?? Task.CompletedTask);

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressNavChecked) return;

        if (ReferenceEquals(sender, NavOverview)) SwitchToTab(TabKind.Overview, notify: true);
        else if (ReferenceEquals(sender, NavHardware)) SwitchToTab(TabKind.Hardware, notify: true);
        else if (ReferenceEquals(sender, NavProcessNet)) SwitchToTab(TabKind.ProcessNet, notify: true);
        else if (ReferenceEquals(sender, NavActivity)) SwitchToTab(TabKind.Activity, notify: true);
        else if (ReferenceEquals(sender, NavSystem)) SwitchToTab(TabKind.SystemInfo, notify: true);
        else if (ReferenceEquals(sender, NavNetProbe)) SwitchToTab(TabKind.NetProbe, notify: true);
        else if (ReferenceEquals(sender, NavHistory)) SwitchToTab(TabKind.History, notify: true);
        else if (ReferenceEquals(sender, NavAlerts)) SwitchToTab(TabKind.Alerts, notify: true);
        else if (ReferenceEquals(sender, NavModules)) SwitchToTab(TabKind.Modules, notify: true);
        else if (ReferenceEquals(sender, NavSettings)) SwitchToTab(TabKind.Settings, notify: true);
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnMaximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void BtnMonitorWall_Click(object sender, RoutedEventArgs e) => _onOpenMonitorWall();

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
