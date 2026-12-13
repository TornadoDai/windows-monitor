using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WinMon.Contracts.Config;
using WinMon.Contracts.Runtime;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class SettingsPage : UserControl
{
    private readonly Action<SkinId> _onSkinChanged;
    private readonly Action<AppConfig> _onConfigUpdated;
    private readonly Action _onRunWizard;
    private readonly SupervisorClient _client;
    private AppConfig _config = new();

    public SettingsPage(
        SupervisorClient client,
        Action<SkinId> onSkinChanged,
        Action<AppConfig> onConfigUpdated,
        Action onRunWizard)
    {
        InitializeComponent();
        _client = client;
        _onSkinChanged = onSkinChanged;
        _onConfigUpdated = onConfigUpdated;
        _onRunWizard = onRunWizard;
        ThemeManager.SkinChanged += OnThemeSkinChanged;
        Loaded += (_, _) => HighlightSkinCard(ThemeManager.CurrentSkin);
    }

    private void OnThemeSkinChanged(SkinId skin)
    {
        if (Dispatcher.CheckAccess())
        {
            HighlightSkinCard(skin);
        }
        else
        {
            Dispatcher.InvokeAsync(() => HighlightSkinCard(skin));
        }
    }

    public void BindConfig(AppConfig config)
    {
        _config = config.Clone();
        ChkAdaptiveThrottle.IsChecked = _config.AdaptiveBackgroundThrottle;
        ChkWidgetLock.IsChecked = _config.Surfaces.WidgetLocked;
        ChkWidgetClickThrough.IsChecked = _config.Surfaces.WidgetClickThrough;
        ChkPrometheus.IsChecked = _config.Telemetry.PrometheusEnabled;
        ChkInflux.IsChecked = _config.Telemetry.InfluxEnabled;
        if (!TxtInfluxUrl.IsFocused) TxtInfluxUrl.Text = _config.Telemetry.InfluxUrl;
        if (!TxtInfluxBucket.IsFocused) TxtInfluxBucket.Text = _config.Telemetry.InfluxBucket;
        TxtTaskbarOffset.Text = _config.Surfaces.TaskbarOffsetX.ToString();
        TxtWebToken.Text = _config.WebMirror.AccessToken;
        foreach (ComboBoxItem item in CmbHudMode.Items)
        {
            if (string.Equals(item.Content?.ToString(), _config.Surfaces.HudMode, StringComparison.OrdinalIgnoreCase))
            {
                CmbHudMode.SelectedItem = item;
                break;
            }
        }
        var isAdmin = ElevationHelper.IsAdministrator();
        BtnElevate.IsEnabled = !isAdmin;
        BtnElevate.Content = isAdmin ? "已是管理员" : "提权重启";
        BtnElevate.Style = (Style)FindResource(isAdmin ? "ActionButtonStyle" : "PrimaryButtonStyle");
        HighlightSkinCard(ThemeManager.CurrentSkin);
    }

    private void HighlightSkinCard(SkinId skin)
    {
        RadSkinPrecisionDark.IsChecked = skin == SkinId.PrecisionDark;
        RadSkinCyberCockpit.IsChecked = skin == SkinId.CyberCockpit;
        RadSkinPrecisionLight.IsChecked = skin == SkinId.PrecisionLight;
    }

    private void BtnSkinPrecisionDark_Click(object sender, RoutedEventArgs e) => SelectSkin(SkinId.PrecisionDark);
    private void BtnSkinCyberCockpit_Click(object sender, RoutedEventArgs e) => SelectSkin(SkinId.CyberCockpit);
    private void BtnSkinPrecisionLight_Click(object sender, RoutedEventArgs e) => SelectSkin(SkinId.PrecisionLight);

    private void SelectSkin(SkinId skin)
    {
        _config.Skin = skin;
        HighlightSkinCard(skin);
        _onSkinChanged(skin);
    }

    private void OptionChanged_Click(object sender, RoutedEventArgs e)
    {
        _config.AdaptiveBackgroundThrottle = ChkAdaptiveThrottle.IsChecked == true;
        _config.Surfaces.WidgetLocked = ChkWidgetLock.IsChecked == true;
        _config.Surfaces.WidgetClickThrough = ChkWidgetClickThrough.IsChecked == true;
        _config.Telemetry.PrometheusEnabled = ChkPrometheus.IsChecked == true;
        _config.Telemetry.InfluxEnabled = ChkInflux.IsChecked == true;
        _onConfigUpdated(_config.Clone());
    }

    private void HudOption_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _config.Surfaces.HudMode = (CmbHudMode.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "AutoSwitch";
        _onConfigUpdated(_config.Clone());
    }

    private void BtnSaveInflux_Click(object sender, RoutedEventArgs e)
    {
        _config.Telemetry.InfluxUrl = TxtInfluxUrl.Text.Trim();
        _config.Telemetry.InfluxBucket = TxtInfluxBucket.Text.Trim();
        _onConfigUpdated(_config.Clone());
        TxtSettingsMsg.Text = "InfluxDB 配置已保存";
    }

    private async void BtnRegenToken_Click(object sender, RoutedEventArgs e)
    {
        var resp = await _client.RegenerateWebMirrorTokenAsync();
        if (resp.Success && !string.IsNullOrEmpty(resp.PayloadJson))
        {
            _config.WebMirror.AccessToken = resp.PayloadJson;
            TxtWebToken.Text = resp.PayloadJson;
            TxtSettingsMsg.Text = "WebMirror 访问 Token 已重置";
        }
    }

    private async void BtnEnableAutoStart_Click(object sender, RoutedEventArgs e)
    {
        var resp = await _client.ConfigureAutoStartAsync(true);
        TxtSettingsMsg.Text = resp.Success ? "已配置静默提权开机自启" : resp.Error ?? "配置失败";
    }

    private async void BtnDisableAutoStart_Click(object sender, RoutedEventArgs e)
    {
        var resp = await _client.ConfigureAutoStartAsync(false);
        TxtSettingsMsg.Text = resp.Success ? "已移除开机自启计划任务" : resp.Error ?? "移除失败";
    }

    private void BtnRunWizard_Click(object sender, RoutedEventArgs e) => _onRunWizard();

    private void BtnTaskbarLeft_Click(object sender, RoutedEventArgs e) => AdjustTaskbarOffset(-20);
    private void BtnTaskbarRight_Click(object sender, RoutedEventArgs e) => AdjustTaskbarOffset(20);

    private void AdjustTaskbarOffset(int delta)
    {
        _config.Surfaces.TaskbarOffsetX = Math.Clamp(_config.Surfaces.TaskbarOffsetX + delta, -600, 600);
        TxtTaskbarOffset.Text = _config.Surfaces.TaskbarOffsetX.ToString();
        _onConfigUpdated(_config.Clone());
    }

    private void BtnElevate_Click(object sender, RoutedEventArgs e)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas"
            });
            Application.Current.Shutdown();
        }
        catch { }
    }
}
