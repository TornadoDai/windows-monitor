using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WinMon.Contracts.Config;
using WinMon.Contracts.Runtime;

namespace WinMon.UI.Views.Pages;

public partial class SettingsPage : UserControl
{
    private readonly Action<SkinId> _onSkinChanged;
    private readonly Action<AppConfig> _onConfigUpdated;
    private AppConfig _config = new();

    public SettingsPage(Action<SkinId> onSkinChanged, Action<AppConfig> onConfigUpdated)
    {
        InitializeComponent();
        _onSkinChanged = onSkinChanged;
        _onConfigUpdated = onConfigUpdated;
    }

    public void BindConfig(AppConfig config)
    {
        _config = config.Clone();
        ChkAdaptiveThrottle.IsChecked = _config.AdaptiveBackgroundThrottle;
        ChkWidgetLock.IsChecked = _config.Surfaces.WidgetLocked;
        ChkWidgetClickThrough.IsChecked = _config.Surfaces.WidgetClickThrough;
        TxtTaskbarOffset.Text = _config.Surfaces.TaskbarOffsetX.ToString();
        BtnElevate.IsEnabled = !ElevationHelper.IsAdministrator();
        BtnElevate.Content = ElevationHelper.IsAdministrator() ? "已是管理员" : "提权重启";
        HighlightSkinButton(_config.Skin);
    }

    private void HighlightSkinButton(SkinId skin)
    {
        var primary = (Style)FindResource("PrimaryButtonStyle");
        var normal = (Style)FindResource("ActionButtonStyle");

        BtnSkinPrecisionDark.Style = skin == SkinId.PrecisionDark ? primary : normal;
        BtnSkinCyberCockpit.Style = skin == SkinId.CyberCockpit ? primary : normal;
        BtnSkinPrecisionLight.Style = skin == SkinId.PrecisionLight ? primary : normal;
    }

    private void BtnSkinPrecisionDark_Click(object sender, RoutedEventArgs e) => SelectSkin(SkinId.PrecisionDark);
    private void BtnSkinCyberCockpit_Click(object sender, RoutedEventArgs e) => SelectSkin(SkinId.CyberCockpit);
    private void BtnSkinPrecisionLight_Click(object sender, RoutedEventArgs e) => SelectSkin(SkinId.PrecisionLight);

    private void SelectSkin(SkinId skin)
    {
        _config.Skin = skin;
        HighlightSkinButton(skin);
        _onSkinChanged(skin);
    }

    private void OptionChanged_Click(object sender, RoutedEventArgs e)
    {
        _config.AdaptiveBackgroundThrottle = ChkAdaptiveThrottle.IsChecked == true;
        _config.Surfaces.WidgetLocked = ChkWidgetLock.IsChecked == true;
        _config.Surfaces.WidgetClickThrough = ChkWidgetClickThrough.IsChecked == true;
        _onConfigUpdated(_config.Clone());
    }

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
        catch
        {
            // User declined UAC prompt
        }
    }
}
