using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    private const double MinCurveTemp = 20.0;
    private const double MaxCurveTemp = 95.0;
    private const double MinCurveDuty = 20.0;
    private const double MaxCurveDuty = 100.0;
    private const double MinTempGap = 2.0;
    private const int MinCurveNodes = 2;
    private const int MaxCurveNodes = 8;

    public sealed record SmartVm(string Name, string TempText, string HealthText, double HealthVal, string HoursText);
    public sealed record SensorVm(string HardwareName, string SensorName, string SensorType, string ValueText);
    public sealed record CurvePointVm(int Index, string TempText, string PercentText, bool CanDelete);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly Func<AppConfig, Task> _onSaveConfig;
    private readonly Func<Task> _onRestoreBios;
    private AppConfig _config = new();
    private HardwareDetailsDto? _lastDetails;
    private double _lastCpuTemp;

    private readonly List<Point> _editingPoints = [];
    private string _boundProfileName = string.Empty;
    private bool _hasUnsavedEdits;
    private bool _isThemeSubscribed;

    public HardwarePage(
        Func<ModuleId, bool, Task> onToggleModule,
        Func<AppConfig, Task> onSaveConfig,
        Func<Task> onRestoreBios)
    {
        InitializeComponent();
        _onToggleModule = onToggleModule;
        _onSaveConfig = onSaveConfig;
        _onRestoreBios = onRestoreBios;

        FanChart.PointsPreviewChanged += OnFanChartPreviewChanged;
        FanChart.PointsEdited += OnFanChartPointsEdited;

        Loaded += (_, _) =>
        {
            if (!_isThemeSubscribed)
            {
                ThemeManager.SkinChanged += OnSkinChanged;
                _isThemeSubscribed = true;
            }
            EnsureEditingPointsLoaded();
            SyncFanChartVisuals();
        };
        Unloaded += (_, _) =>
        {
            if (_isThemeSubscribed)
            {
                ThemeManager.SkinChanged -= OnSkinChanged;
                _isThemeSubscribed = false;
            }
        };
    }

    private void OnSkinChanged(SkinId _)
    {
        if (Dispatcher.CheckAccess()) SyncFanChartVisuals();
        else Dispatcher.InvokeAsync(SyncFanChartVisuals);
    }

    public void SetModuleEnabled(bool enabled)
    {
        DisabledPanel.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ActivePanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowFanCurveForAudit(double sampleCpuTempC = 64.0)
    {
        DisabledPanel.Visibility = Visibility.Collapsed;
        ActivePanel.Visibility = Visibility.Visible;
        SegFanCurve.IsChecked = true;
        ViewSensors.Visibility = Visibility.Collapsed;
        ViewFanCurve.Visibility = Visibility.Visible;
        ViewSmart.Visibility = Visibility.Collapsed;
        TxtSensorFilter.Visibility = Visibility.Collapsed;

        _lastCpuTemp = sampleCpuTempC;
        if (_config.FanControl.Profiles.Count == 0)
        {
            _config.FanControl.Profiles = FanControlConfig.CreateDefaultProfiles();
        }
        if (string.IsNullOrWhiteSpace(_config.FanControl.ActiveProfile) ||
            !_config.FanControl.Profiles.ContainsKey(_config.FanControl.ActiveProfile))
        {
            _config.FanControl.ActiveProfile = "均衡";
        }

        UpdateProfileRadios();
        LoadEditingPointsFromActiveProfile();
        SyncFanChartVisuals();
    }

    public void BindConfig(AppConfig config)
    {
        _config = config.Clone();
        ChkFanControl.IsChecked = _config.FanControl.Enabled;
        UpdateFanStatusText();
        UpdateProfileRadios();

        var activeProfile = _config.FanControl.ActiveProfile;
        if (!_hasUnsavedEdits || !string.Equals(_boundProfileName, activeProfile, StringComparison.Ordinal))
        {
            LoadEditingPointsFromActiveProfile();
            SyncFanChartVisuals();
        }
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
            UpdateCpuTempMarker();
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

    private void UpdateFanStatusText()
    {
        TxtFanControlState.Text = _config.FanControl.Enabled
            ? $"曲线方案 {_config.FanControl.ActiveProfile}"
            : "BIOS 自动";
    }

    private void UpdateProfileRadios()
    {
        RadQuiet.IsChecked = _config.FanControl.ActiveProfile == "静音";
        RadBalanced.IsChecked = _config.FanControl.ActiveProfile == "均衡";
        RadPerf.IsChecked = _config.FanControl.ActiveProfile == "性能";
        RadFull.IsChecked = _config.FanControl.ActiveProfile == "全速";
    }

    private FanCurveRule GetOrCreateActiveRule()
    {
        var profile = string.IsNullOrWhiteSpace(_config.FanControl.ActiveProfile) ? "均衡" : _config.FanControl.ActiveProfile;
        if (!_config.FanControl.Profiles.TryGetValue(profile, out var rules) || rules.Count == 0)
        {
            var defaults = FanControlConfig.CreateDefaultProfiles();
            rules = defaults.TryGetValue(profile, out var defRules) ? defRules : defaults["均衡"];
            _config.FanControl.Profiles[profile] = rules;
        }
        return rules[0];
    }

    private void EnsureEditingPointsLoaded()
    {
        if (_editingPoints.Count < MinCurveNodes)
        {
            LoadEditingPointsFromActiveProfile();
        }
    }

    private void LoadEditingPointsFromActiveProfile()
    {
        var rule = GetOrCreateActiveRule();
        _boundProfileName = _config.FanControl.ActiveProfile;
        _editingPoints.Clear();

        foreach (var pt in rule.Points.OrderBy(p => p.TempC))
        {
            _editingPoints.Add(new Point(
                Math.Clamp(Math.Round(pt.TempC), MinCurveTemp, MaxCurveTemp),
                Math.Clamp(Math.Round(pt.Percent), MinCurveDuty, MaxCurveDuty)));
        }

        if (_editingPoints.Count < MinCurveNodes)
        {
            _editingPoints.Clear();
            _editingPoints.Add(new Point(35, 30));
            _editingPoints.Add(new Point(85, 100));
        }

        NormalizePoints(_editingPoints);
        _hasUnsavedEdits = false;
        TxtCurveSaveStatus.Text = "已同步";
    }

    private void SyncFanChartVisuals()
    {
        EnsureEditingPointsLoaded();

        FanChart.EnableNeonGlow = TryFindResource("ChartEnableNeonGlow") is true;
        FanChart.MinX = MinCurveTemp;
        FanChart.MaxX = MaxCurveTemp;
        FanChart.MinY = 0;
        FanChart.MaxY = 100;
        FanChart.YAxisUnit = "%";
        FanChart.IsEditable = true;
        FanChart.EditablePoints = new List<Point>(_editingPoints);

        UpdateCpuTempMarker();
        RefreshPointTable();
    }

    private void UpdateCpuTempMarker()
    {
        if (_lastCpuTemp > 10)
        {
            FanChart.VerticalMarkerRatio = Math.Clamp((_lastCpuTemp - MinCurveTemp) / (MaxCurveTemp - MinCurveTemp), 0, 1);
            FanChart.VerticalMarkerText = $"当前 {_lastCpuTemp:F0}°C";
        }
        else
        {
            FanChart.VerticalMarkerRatio = null;
            FanChart.VerticalMarkerText = null;
        }
    }

    private void RefreshPointTable()
    {
        var canDelete = _editingPoints.Count > MinCurveNodes;
        var rows = new List<CurvePointVm>(_editingPoints.Count);
        for (var i = 0; i < _editingPoints.Count; i++)
        {
            rows.Add(new CurvePointVm(
                i,
                $"{_editingPoints[i].X:F0}",
                $"{_editingPoints[i].Y:F0}",
                canDelete));
        }
        CurvePointsList.ItemsSource = rows;
        TxtPointCount.Text = $"{_editingPoints.Count} / {MaxCurveNodes} 点";
        BtnAddCurvePoint.IsEnabled = _editingPoints.Count < MaxCurveNodes;
    }

    private void OnFanChartPreviewChanged(IReadOnlyList<Point> pts)
    {
        if (pts.Count < MinCurveNodes) return;
        _editingPoints.Clear();
        foreach (var p in pts)
        {
            _editingPoints.Add(p);
        }
        _hasUnsavedEdits = true;
        TxtCurveSaveStatus.Text = "拖动调整中...";
        RefreshPointTable();
    }

    private async void OnFanChartPointsEdited(IReadOnlyList<Point> pts)
    {
        if (pts.Count < MinCurveNodes) return;
        _editingPoints.Clear();
        foreach (var p in pts)
        {
            _editingPoints.Add(p);
        }
        NormalizePoints(_editingPoints);
        RefreshPointTable();

        await PersistActiveCurveAsync(enableFanControl: false);
    }

    private async Task PersistActiveCurveAsync(bool enableFanControl)
    {
        NormalizePoints(_editingPoints);
        var rule = GetOrCreateActiveRule();
        rule.Points = _editingPoints
            .Select(p => new FanCurvePoint((float)p.X, (float)p.Y))
            .ToList();

        if (enableFanControl)
        {
            _config.FanControl.Enabled = true;
            ChkFanControl.IsChecked = true;
            UpdateFanStatusText();
        }

        _hasUnsavedEdits = false;
        TxtCurveSaveStatus.Text = "正在应用...";
        try
        {
            await _onSaveConfig(_config.Clone());
            TxtCurveSaveStatus.Text = enableFanControl ? "自定义曲线已应用" : "已保存至配置";
        }
        catch
        {
            TxtCurveSaveStatus.Text = "保存失败，请重试";
        }
    }

    private static void NormalizePoints(List<Point> pts)
    {
        if (pts.Count == 0) return;

        for (var i = 0; i < pts.Count; i++)
        {
            pts[i] = new Point(
                Math.Clamp(Math.Round(pts[i].X), MinCurveTemp, MaxCurveTemp),
                Math.Clamp(Math.Round(pts[i].Y), MinCurveDuty, MaxCurveDuty));
        }

        pts.Sort(static (a, b) => a.X.CompareTo(b.X));

        for (var i = 1; i < pts.Count; i++)
        {
            var minX = pts[i - 1].X + MinTempGap;
            if (pts[i].X < minX)
            {
                pts[i] = new Point(Math.Min(MaxCurveTemp, minX), pts[i].Y);
            }
        }

        for (var i = pts.Count - 2; i >= 0; i--)
        {
            var maxX = pts[i + 1].X - MinTempGap;
            if (pts[i].X > maxX)
            {
                pts[i] = new Point(Math.Max(MinCurveTemp, maxX), pts[i].Y);
            }
        }
    }

    private void CommitPointInput(TextBox tb, bool isTemp)
    {
        if (tb.DataContext is not CurvePointVm vm) return;
        var idx = vm.Index;
        if (idx < 0 || idx >= _editingPoints.Count) return;

        if (!double.TryParse(tb.Text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
            !double.TryParse(tb.Text?.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out parsed))
        {
            RefreshPointTable();
            return;
        }

        var current = _editingPoints[idx];
        var updated = isTemp
            ? new Point(Math.Clamp(Math.Round(parsed), MinCurveTemp, MaxCurveTemp), current.Y)
            : new Point(current.X, Math.Clamp(Math.Round(parsed), MinCurveDuty, MaxCurveDuty));

        if (updated == current)
        {
            tb.Text = isTemp ? $"{current.X:F0}" : $"{current.Y:F0}";
            return;
        }

        _editingPoints[idx] = updated;
        NormalizePoints(_editingPoints);
        _hasUnsavedEdits = true;
        TxtCurveSaveStatus.Text = "未应用更改";
        SyncFanChartVisuals();
    }

    private void PointTemp_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb) CommitPointInput(tb, isTemp: true);
    }

    private void PointPercent_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb) CommitPointInput(tb, isTemp: false);
    }

    private void PointInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox tb)
        {
            Keyboard.ClearFocus();
            tb.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            e.Handled = true;
        }
    }

    private void BtnAddCurvePoint_Click(object sender, RoutedEventArgs e)
    {
        EnsureEditingPointsLoaded();
        if (_editingPoints.Count >= MaxCurveNodes) return;

        // Pick the widest temperature interval to insert a balanced midpoint
        var bestGap = -1.0;
        var insertAt = -1;
        Point newPt = new(60, 60);

        for (var i = 0; i < _editingPoints.Count - 1; i++)
        {
            var gap = _editingPoints[i + 1].X - _editingPoints[i].X;
            if (gap >= MinTempGap * 2.0 && gap > bestGap)
            {
                bestGap = gap;
                insertAt = i + 1;
                var midX = Math.Round((_editingPoints[i].X + _editingPoints[i + 1].X) * 0.5);
                var midY = Math.Round((_editingPoints[i].Y + _editingPoints[i + 1].Y) * 0.5);
                newPt = new Point(midX, midY);
            }
        }

        if (insertAt < 0)
        {
            if (_editingPoints[0].X >= MinCurveTemp + MinTempGap * 2.0)
            {
                insertAt = 0;
                newPt = new Point(Math.Max(MinCurveTemp, _editingPoints[0].X - 8.0), _editingPoints[0].Y);
            }
            else if (_editingPoints[^1].X <= MaxCurveTemp - MinTempGap * 2.0)
            {
                insertAt = _editingPoints.Count;
                newPt = new Point(Math.Min(MaxCurveTemp, _editingPoints[^1].X + 8.0), _editingPoints[^1].Y);
            }
            else
            {
                return;
            }
        }

        _editingPoints.Insert(insertAt, newPt);
        NormalizePoints(_editingPoints);
        _hasUnsavedEdits = true;
        TxtCurveSaveStatus.Text = "已添加节点，点击应用生效";
        SyncFanChartVisuals();
    }

    private void BtnDeleteCurvePoint_Click(object sender, RoutedEventArgs e)
    {
        if (_editingPoints.Count <= MinCurveNodes) return;
        if (sender is Button btn && btn.Tag is int idx && idx >= 0 && idx < _editingPoints.Count)
        {
            _editingPoints.RemoveAt(idx);
            NormalizePoints(_editingPoints);
            _hasUnsavedEdits = true;
            TxtCurveSaveStatus.Text = "已删除节点，点击应用生效";
            SyncFanChartVisuals();
        }
    }

    private async void BtnApplyCustomCurve_Click(object sender, RoutedEventArgs e)
    {
        BtnApplyCustomCurve.IsEnabled = false;
        try
        {
            await PersistActiveCurveAsync(enableFanControl: true);
        }
        finally
        {
            BtnApplyCustomCurve.IsEnabled = true;
        }
    }

    private async void BtnResetProfilePreset_Click(object sender, RoutedEventArgs e)
    {
        var defaults = FanControlConfig.CreateDefaultProfiles();
        var profile = _config.FanControl.ActiveProfile;
        if (!defaults.TryGetValue(profile, out var defRules))
        {
            defRules = defaults["均衡"];
        }

        _config.FanControl.Profiles[profile] = defRules;
        LoadEditingPointsFromActiveProfile();
        SyncFanChartVisuals();
        await PersistActiveCurveAsync(enableFanControl: false);
        TxtCurveSaveStatus.Text = "已恢复默认预设";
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

    private void Seg_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ViewSensors.Visibility = ReferenceEquals(sender, SegSensors) ? Visibility.Visible : Visibility.Collapsed;
        ViewFanCurve.Visibility = ReferenceEquals(sender, SegFanCurve) ? Visibility.Visible : Visibility.Collapsed;
        ViewSmart.Visibility = ReferenceEquals(sender, SegSmart) ? Visibility.Visible : Visibility.Collapsed;
        TxtSensorFilter.Visibility = ReferenceEquals(sender, SegSensors) ? Visibility.Visible : Visibility.Collapsed;
        if (ReferenceEquals(sender, SegFanCurve))
        {
            Dispatcher.InvokeAsync(SyncFanChartVisuals);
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
        UpdateFanStatusText();
        await _onSaveConfig(_config.Clone());
    }

    private async void BtnProfile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string profile)
        {
            _config.FanControl.ActiveProfile = profile;
            _config.FanControl.Enabled = true;
            ChkFanControl.IsChecked = true;
            UpdateFanStatusText();
            LoadEditingPointsFromActiveProfile();
            SyncFanChartVisuals();
            await _onSaveConfig(_config.Clone());
        }
    }

    private async void BtnRestoreBios_Click(object sender, RoutedEventArgs e)
    {
        _config.FanControl.Enabled = false;
        ChkFanControl.IsChecked = false;
        UpdateFanStatusText();
        await _onRestoreBios();
        await _onSaveConfig(_config.Clone());
        TxtCurveSaveStatus.Text = "已交还 BIOS 控制";
    }
}
