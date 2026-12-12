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
        Modules,
        Settings
    }

    private readonly OverviewPage _overviewPage;
    private readonly HardwarePage _hardwarePage;
    private readonly ModulesPage _modulesPage;
    private readonly SettingsPage _settingsPage;

    public TabKind ActiveTab { get; private set; } = TabKind.Overview;

    public MainWindow(
        Func<ModuleId, bool, Task> onToggleModule,
        Action<SurfaceConfig> onSurfaceChanged,
        Action<SkinId> onSkinChanged,
        Action<AppConfig> onConfigUpdated)
    {
        InitializeComponent();

        _overviewPage = new OverviewPage();
        _hardwarePage = new HardwarePage(onToggleModule);
        _modulesPage = new ModulesPage(onToggleModule, onSurfaceChanged);
        _settingsPage = new SettingsPage(onSkinChanged, onConfigUpdated);

        PageHost.Content = _overviewPage;
        UpdateSidebarMeta(ThemeManager.CurrentSkin);
        ThemeManager.SkinChanged += UpdateSidebarMeta;
        Closed += (_, _) => ThemeManager.SkinChanged -= UpdateSidebarMeta;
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
        var hwEnabled = state.Modules.Any(m => m.ModuleId == ModuleId.Hardware && m.Enabled);
        _hardwarePage.SetModuleEnabled(hwEnabled);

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

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        if (ReferenceEquals(sender, NavOverview))
        {
            ActiveTab = TabKind.Overview;
            PageHost.Content = _overviewPage;
        }
        else if (ReferenceEquals(sender, NavHardware))
        {
            ActiveTab = TabKind.Hardware;
            PageHost.Content = _hardwarePage;
        }
        else if (ReferenceEquals(sender, NavModules))
        {
            ActiveTab = TabKind.Modules;
            PageHost.Content = _modulesPage;
        }
        else if (ReferenceEquals(sender, NavSettings))
        {
            ActiveTab = TabKind.Settings;
            PageHost.Content = _settingsPage;
        }
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnMaximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
