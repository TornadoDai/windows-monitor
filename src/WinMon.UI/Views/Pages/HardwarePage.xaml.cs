using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinMon.Contracts.Config;
using WinMon.Contracts.Hardware;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.UI.Controls;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class HardwarePage : UserControl
{
    public sealed record SmartVm(string Name, string TempText, string HealthText, double HealthVal, string HoursText);
    public sealed record SensorVm(string HardwareName, string SensorName, string SensorType, string ValueText);
    public sealed record CurvePointVm(string TempLabel, string PercentLabel);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly Func<AppConfig, Task> _onSaveConfig;
    private readonly Func<Task> _onRestoreBios;
    private AppConfig _config = new();
    private HardwareDetailsDto? _lastDetails;
    private double _lastCpuTemp;

    public HardwarePage(
        Func<ModuleId, bool, Task> onToggleModule,
        Func<AppConfig, Task> onSaveConfig,
        Func<Task> onRestoreBios)
    {
        InitializeComponent();
        _onToggleModule = onToggleModule;
        _onSaveConfig = onSaveConfig;
        _onRestoreBios = onRestoreBios;
        Loaded += (_, _) =>
        {
            ThemeManager.SkinChanged += OnSkinChanged;
            RenderFanCurve();
        };
        Unloaded += (_, _) => ThemeManager.SkinChanged -= OnSkinChanged;
    }

    private void OnSkinChanged(SkinId _)
    {
        if (Dispatcher.CheckAccess()) RenderFanCurve();
        else Dispatcher.InvokeAsync(RenderFanCurve);
    }

    public void SetModuleEnabled(bool enabled)
    {
        DisabledPanel.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ActivePanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    public void BindConfig(AppConfig config)
    {
        _config = config.Clone();
        ChkFanControl.IsChecked = _config.FanControl.Enabled;
        TxtFanControlState.Text = _config.FanControl.Enabled ? $"曲线方案 {_config.FanControl.ActiveProfile}" : "BIOS 自动";

        RadQuiet.IsChecked = _config.FanControl.ActiveProfile == "静音";
        RadBalanced.IsChecked = _config.FanControl.ActiveProfile == "均衡";
        RadPerf.IsChecked = _config.FanControl.ActiveProfile == "性能";
        RadFull.IsChecked = _config.FanControl.ActiveProfile == "全速";

        RenderFanCurve();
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
        OverheatBanner.Visibility = snap.OverheatOverrideActive == 1 ? Visibility.Visible : Visibility.Collapsed;
        _lastCpuTemp = snap.CpuPackageTempC;
        if (ViewFanCurve.Visibility == Visibility.Visible)
        {
            RenderFanCurve();
        }
    }

    public void UpdateDetails(HardwareDetailsDto details)
    {
        _lastDetails = details;
        DegradedBanner.Visibility = details.IsDegraded ? Visibility.Visible : Visibility.Collapsed;
        TxtDegradedNote.Text = details.StatusNote;
        OverheatBanner.Visibility = details.OverheatOverrideActive ? Visibility.Visible : Visibility.Collapsed;

        var drives = new List<SmartVm>(details.Drives.Count);
        foreach (var d in details.Drives)
        {
            drives.Add(new SmartVm(
                d.Name,
                d.TemperatureC is not null ? $"{d.TemperatureC:F0} °C" : "-- °C",
                d.HealthPercent is not null ? $"健康度 {d.HealthPercent:F0}%" : "健康度 --",
                d.HealthPercent ?? 0,
                d.PowerOnHours is not null ? $"通电 {d.PowerOnHours} 小时" : ""));
        }
        SmartList.ItemsSource = drives;

        RenderFilteredSensors();
    }

    private void RenderFilteredSensors()
    {
        if (_lastDetails is null) return;
        var filter = TxtSensorFilter.Text?.Trim() ?? string.Empty;

        var sensors = new List<SensorVm>(_lastDetails.Sensors.Count);
        foreach (var s in _lastDetails.Sensors)
        {
            if (!string.IsNullOrEmpty(filter) &&
                !s.HardwareName.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !s.SensorName.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !s.SensorType.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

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

    private void RenderFanCurve()
    {
        if (!_config.FanControl.Profiles.TryGetValue(_config.FanControl.ActiveProfile, out var rules) || rules.Count == 0)
            return;

        var pts = rules[0].Points.OrderBy(p => p.TempC).ToList();
        CurvePointsList.ItemsSource = pts.Select(p => new CurvePointVm($"{p.TempC:F0} °C", $"{p.Percent:F0}%")).ToList();
        if (pts.Count == 0) return;

        var values = new List<double>(16);
        for (float t = 20; t <= 95; t += 5)
        {
            values.Add(FanCurveEvaluator.InterpolateCurve(pts, t));
        }

        FanChart.EnableNeonGlow = TryFindResource("ChartEnableNeonGlow") is true;
        FanChart.MinY = 0;
        FanChart.MaxY = 100;
        FanChart.YAxisUnit = "%";
        FanChart.XAxisLabels = ["20°C", "39°C", "58°C", "76°C", "95°C"];
        if (_lastCpuTemp > 10)
        {
            FanChart.VerticalMarkerRatio = Math.Clamp((_lastCpuTemp - 20.0) / 75.0, 0, 1);
            FanChart.VerticalMarkerText = $"当前 {_lastCpuTemp:F0}°C";
        }
        else
        {
            FanChart.VerticalMarkerRatio = null;
            FanChart.VerticalMarkerText = null;
        }

        var stroke = TryFindResource("BrushAccent9") as Brush ?? Brushes.DeepSkyBlue;
        var fill = TryFindResource("BrushChartCpuArea") as Brush ?? Brushes.Transparent;
        FanChart.Series =
        [
            new ChartSeries
            {
                Name = "目标转速",
                Unit = "%",
                Values = values,
                Stroke = stroke,
                Fill = fill,
                ShowPointDots = true
            }
        ];
    }

    private void Seg_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ViewSensors.Visibility = ReferenceEquals(sender, SegSensors) ? Visibility.Visible : Visibility.Collapsed;
        ViewFanCurve.Visibility = ReferenceEquals(sender, SegFanCurve) ? Visibility.Visible : Visibility.Collapsed;
        ViewSmart.Visibility = ReferenceEquals(sender, SegSmart) ? Visibility.Visible : Visibility.Collapsed;
        TxtSensorFilter.Visibility = ReferenceEquals(sender, SegSensors) ? Visibility.Visible : Visibility.Collapsed;
        if (ReferenceEquals(sender, SegFanCurve))
        {
            Dispatcher.InvokeAsync(RenderFanCurve);
        }
    }

    private void TxtSensorFilter_TextChanged(object sender, TextChangedEventArgs e) => RenderFilteredSensors();

    private async void BtnEnableHardware_Click(object sender, RoutedEventArgs e)
    {
        BtnEnableHardware.IsEnabled = false;
        try { await _onToggleModule(ModuleId.Hardware, true); }
        finally { BtnEnableHardware.IsEnabled = true; }
    }

    private async void ChkFanControl_Click(object sender, RoutedEventArgs e)
    {
        _config.FanControl.Enabled = ChkFanControl.IsChecked == true;
        await _onSaveConfig(_config.Clone());
    }

    private async void BtnProfile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string profile)
        {
            _config.FanControl.ActiveProfile = profile;
            _config.FanControl.Enabled = true;
            ChkFanControl.IsChecked = true;
            RenderFanCurve();
            await _onSaveConfig(_config.Clone());
        }
    }

    private async void BtnRestoreBios_Click(object sender, RoutedEventArgs e)
    {
        _config.FanControl.Enabled = false;
        ChkFanControl.IsChecked = false;
        await _onRestoreBios();
        await _onSaveConfig(_config.Clone());
    }
}
