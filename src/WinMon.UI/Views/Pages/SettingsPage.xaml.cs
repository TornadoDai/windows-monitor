using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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

        Loaded += (_, _) =>
        {
            ThemeManager.SkinChanged += OnThemeSkinChanged;
            HighlightSkinCard(ThemeManager.CurrentSkin);
            UpdateWebBindHintVisual();
        };
        Unloaded += (_, _) => ThemeManager.SkinChanged -= OnThemeSkinChanged;
    }

    private void OnThemeSkinChanged(SkinId skin)
    {
        if (Dispatcher.CheckAccess())
        {
            HighlightSkinCard(skin);
            UpdateWebBindHintVisual();
        }
        else
        {
            Dispatcher.InvokeAsync(() =>
            {
                HighlightSkinCard(skin);
                UpdateWebBindHintVisual();
            });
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

        var isEn = string.Equals(_config.Language, "en-US", StringComparison.OrdinalIgnoreCase);
        RadLangEn.IsChecked = isEn;
        RadLangZh.IsChecked = !isEn;

        var isLan = string.Equals(_config.WebMirror.BindAddress?.Trim(), "0.0.0.0", StringComparison.OrdinalIgnoreCase);
        RadWebBindLan.IsChecked = isLan;
        RadWebBindLocal.IsChecked = !isLan;
        UpdateWebBindHintVisual();

        if (!CmbHudMode.IsDropDownOpen)
        {
            foreach (ComboBoxItem item in CmbHudMode.Items)
            {
                if (string.Equals(item.Content?.ToString(), _config.Surfaces.HudMode, StringComparison.OrdinalIgnoreCase))
                {
                    CmbHudMode.SelectedItem = item;
                    break;
                }
            }
        }

        var isAdmin = ElevationHelper.IsAdministrator();
        BtnElevate.IsEnabled = !isAdmin;
        BtnElevate.Content = isAdmin ? "已是管理员" : "提权重启";
        BtnElevate.Style = (Style)FindResource(isAdmin ? "ActionButtonStyle" : "PrimaryButtonStyle");
        HighlightSkinCard(ThemeManager.CurrentSkin);
    }

    private void UpdateWebBindHintVisual()
    {
        var isLan = string.Equals(_config.WebMirror.BindAddress?.Trim(), "0.0.0.0", StringComparison.OrdinalIgnoreCase);
        var port = _config.WebMirror.Port > 0 ? _config.WebMirror.Port : 9200;

        if (isLan)
        {
            WebBindHintBanner.SetResourceReference(Border.BackgroundProperty, "BrushWarning3");
            WebBindHintBanner.SetResourceReference(Border.BorderBrushProperty, "BrushWarning6");
            TxtWebBindHint.SetResourceReference(TextBlock.ForegroundProperty, "BrushWarning11");
            WebBindHintIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "BrushWarning11");
            if (TryFindResource("IconGlobe") is Geometry globeGeom) WebBindHintIcon.Data = globeGeom;
            TxtWebBindHint.Text = $"监听 0.0.0.0:{port} | 允许局域网设备凭访问令牌只读查看，请妥善保管令牌";
        }
        else
        {
            WebBindHintBanner.SetResourceReference(Border.BackgroundProperty, "BrushSuccess3");
            WebBindHintBanner.SetResourceReference(Border.BorderBrushProperty, "BrushSuccess6");
            TxtWebBindHint.SetResourceReference(TextBlock.ForegroundProperty, "BrushSuccess11");
            WebBindHintIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "BrushSuccess11");
            if (TryFindResource("IconLock") is Geometry lockGeom) WebBindHintIcon.Data = lockGeom;
            TxtWebBindHint.Text = $"仅监听 127.0.0.1:{port} | 局域网设备不可访问，默认安全隔离";
        }
    }

    private void WebBindScope_Click(object sender, RoutedEventArgs e)
    {
        var wantLan = ReferenceEquals(sender, RadWebBindLan);
        _config.WebMirror.BindAddress = wantLan ? "0.0.0.0" : "127.0.0.1";
        UpdateWebBindHintVisual();
        _onConfigUpdated(_config.Clone());
        TxtSettingsMsg.Text = wantLan ? "WebMirror 已切换为局域网监听 (0.0.0.0)" : "WebMirror 已切换为仅限本机 (127.0.0.1)";
    }

    private void Lang_Click(object sender, RoutedEventArgs e)
    {
        var lang = ReferenceEquals(sender, RadLangEn) ? "en-US" : "zh-CN";
        _config.Language = lang;
        ThemeManager.ApplyLanguage(lang);
        _onConfigUpdated(_config.Clone());
        TxtSettingsMsg.Text = lang == "en-US" ? "Language switched to English" : "界面语言已切换为简体中文";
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

    private void BtnCopyToken_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_config.WebMirror.AccessToken)) return;
        try
        {
            Clipboard.SetText(_config.WebMirror.AccessToken);
            TxtSettingsMsg.Text = "访问令牌已复制到剪贴板";
        }
        catch { }
    }

    private async void BtnRegenToken_Click(object sender, RoutedEventArgs e)
    {
        var resp = await _client.RegenerateWebMirrorTokenAsync();
        if (resp.Success && !string.IsNullOrEmpty(resp.PayloadJson))
        {
            _config.WebMirror.AccessToken = resp.PayloadJson;
            TxtWebToken.Text = resp.PayloadJson;
            TxtSettingsMsg.Text = "WebMirror 访问令牌已重置，旧会话将自动失效";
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
