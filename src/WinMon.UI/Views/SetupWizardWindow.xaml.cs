using System.Windows;
using WinMon.Contracts.Config;
using WinMon.Contracts.Modules;

namespace WinMon.UI.Views;

public partial class SetupWizardWindow : Window
{
    public bool EnableAutoStart { get; private set; }
    public AppConfig ResultConfig { get; private set; }

    public SetupWizardWindow(AppConfig current)
    {
        InitializeComponent();
        ResultConfig = current.Clone();

        ChkHardware.IsChecked = ResultConfig.Modules[ModuleId.Hardware].Enabled;
        ChkTelemetry.IsChecked = ResultConfig.Modules[ModuleId.Telemetry].Enabled;
        RadCyberCockpit.IsChecked = ResultConfig.Skin == SkinId.CyberCockpit;
        RadPrecisionLight.IsChecked = ResultConfig.Skin == SkinId.PrecisionLight;
        RadPrecisionDark.IsChecked = ResultConfig.Skin == SkinId.PrecisionDark;
    }

    private void BtnSkip_Click(object sender, RoutedEventArgs e)
    {
        ResultConfig.FirstRunCompleted = true;
        DialogResult = false;
        Close();
    }

    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        ResultConfig.FirstRunCompleted = true;
        ResultConfig.Modules[ModuleId.Hardware].Enabled = ChkHardware.IsChecked == true;
        ResultConfig.Modules[ModuleId.Telemetry].Enabled = ChkTelemetry.IsChecked == true;
        ResultConfig.Skin = RadCyberCockpit.IsChecked == true
            ? SkinId.CyberCockpit
            : (RadPrecisionLight.IsChecked == true ? SkinId.PrecisionLight : SkinId.PrecisionDark);
        EnableAutoStart = ChkAutoStart.IsChecked == true;

        DialogResult = true;
        Close();
    }
}
