using System.Windows;
using System.Windows.Controls;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;

namespace WinMon.UI.Views.Pages;

public partial class HardwarePage : UserControl
{
    public sealed record SmartVm(string Name, string TempText, string HealthText, string HoursText);
    public sealed record SensorVm(string HardwareName, string SensorName, string SensorType, string ValueText);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;

    public HardwarePage(Func<ModuleId, bool, Task> onToggleModule)
    {
        InitializeComponent();
        _onToggleModule = onToggleModule;
    }

    public void SetModuleEnabled(bool enabled)
    {
        DisabledPanel.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ActivePanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    public void UpdateSnapshot(HardwareSnapshot snap)
    {
        TxtCpuTemp.Text = snap.CpuPackageTempC > 0 ? $"{snap.CpuPackageTempC:F1} °C" : "-- °C";
        TxtCpuPower.Text = snap.CpuPackagePowerW > 0 ? $"{snap.CpuPackagePowerW:F1} W" : "-- W";
        TxtGpuTemp.Text = snap.GpuCoreTempC > 0 ? $"{snap.GpuCoreTempC:F1} °C" : "-- °C";
        TxtGpuPower.Text = snap.GpuPowerW > 0 ? $"{snap.GpuPowerW:F1} W" : "-- W";
        TxtMbTemp.Text = snap.MotherboardTempC > 0 ? $"{snap.MotherboardTempC:F1} °C" : "-- °C";
        TxtStorageTemp.Text = snap.StorageMaxTempC > 0 ? $"硬盘峰值 {snap.StorageMaxTempC:F1} °C" : "硬盘峰值 -- °C";
        TxtPrimaryFan.Text = snap.PrimaryFanRpm > 0 ? $"{snap.PrimaryFanRpm:F0} RPM" : "-- RPM";
        TxtGpuFan.Text = snap.GpuFanRpm > 0 ? $"GPU {snap.GpuFanRpm:F0} RPM" : "GPU -- RPM";
    }

    public void UpdateDetails(HardwareDetailsDto details)
    {
        if (details.IsDegraded)
        {
            DegradedBanner.Visibility = Visibility.Visible;
            TxtDegradedNote.Text = details.StatusNote;
        }
        else
        {
            DegradedBanner.Visibility = Visibility.Collapsed;
        }

        var drives = new List<SmartVm>(details.Drives.Count);
        foreach (var d in details.Drives)
        {
            drives.Add(new SmartVm(
                d.Name,
                d.TemperatureC is not null ? $"温度 {d.TemperatureC:F0} °C" : "温度 --",
                d.HealthPercent is not null ? $"健康度 {d.HealthPercent:F0}%" : "健康度 --",
                d.PowerOnHours is not null ? $"通电 {d.PowerOnHours} 小时" : ""));
        }
        SmartList.ItemsSource = drives;

        var sensors = new List<SensorVm>(details.Sensors.Count);
        foreach (var s in details.Sensors)
        {
            var unit = s.SensorType switch
            {
                "Temperature" => "°C",
                "Fan" => "RPM",
                "Power" => "W",
                "Voltage" => "V",
                "Clock" => "MHz",
                "Load" => "%",
                "Control" => "%",
                "Level" => "%",
                _ => string.Empty
            };
            sensors.Add(new SensorVm(
                s.HardwareName,
                s.SensorName,
                s.SensorType,
                string.IsNullOrEmpty(unit) ? $"{s.Value:F1}" : $"{s.Value:F1} {unit}"));
        }
        SensorList.ItemsSource = sensors;
        TxtSensorCount.Text = $"{sensors.Count} 项";
    }

    private async void BtnEnableHardware_Click(object sender, RoutedEventArgs e)
    {
        BtnEnableHardware.IsEnabled = false;
        try
        {
            await _onToggleModule(ModuleId.Hardware, true);
        }
        finally
        {
            BtnEnableHardware.IsEnabled = true;
        }
    }
}
