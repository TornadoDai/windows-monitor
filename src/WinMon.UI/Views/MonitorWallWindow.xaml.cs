using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.UI.Controls;
using WinMon.UI.Services;

namespace WinMon.UI.Views;

public partial class MonitorWallWindow : Window
{
    private const int MaxPoints = 50;
    private readonly Action<SkinId> _onSkinChanged;
    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly List<double> _cpuHistory = new(MaxPoints);
    private readonly List<double> _memHistory = new(MaxPoints);
    private readonly List<double> _gpuHistory = new(MaxPoints);
    private readonly List<double> _cpuTempHistory = new(MaxPoints);
    private readonly List<double> _gpuTempHistory = new(MaxPoints);
    private readonly List<double> _diskIoHistory = new(MaxPoints);
    private readonly List<double> _diskEqualizer = [0, 0, 0, 0, 0, 0, 0, 0];
    private readonly List<double> _netRxHistory = new(MaxPoints);
    private readonly List<double> _netTxHistory = new(MaxPoints);

    private List<Win32OverlayHelper.MonitorBoundsInfo> _monitors = [];
    private int _currentMonitorIndex;
    private bool _hasThermalData;
    private bool _hasProcessData;

    public sealed record WallCoreVm(string Label, string ValueText, double Percent);
    public sealed record WallTopVm(string Name, string ValueText, double Percent);
    public sealed record WallDiskVm(string DriveTag, string Label, string CapacityText, double UsedPercent);

    public MonitorWallWindow(
        Action<SkinId> onSkinChanged,
        Func<ModuleId, bool, Task> onToggleModule,
        int? preferredMonitorIndex = null,
        bool autoPosition = true)
    {
        InitializeComponent();
        _onSkinChanged = onSkinChanged;
        _onToggleModule = onToggleModule;

        _monitors = Win32OverlayHelper.GetMonitors();
        if (preferredMonitorIndex is int p && p >= 0 && p < _monitors.Count)
        {
            _currentMonitorIndex = p;
        }
        else
        {
            var secondary = _monitors.FirstOrDefault(m => !m.IsPrimary);
            _currentMonitorIndex = secondary?.Index ?? 0;
        }

        if (autoPosition)
        {
            var mon = _monitors[_currentMonitorIndex];
            Left = mon.BoundsDip.Left;
            Top = mon.BoundsDip.Top;
            Width = mon.BoundsDip.Width;
            Height = mon.BoundsDip.Height;
        }

        SourceInitialized += (_, _) =>
        {
            if (autoPosition)
            {
                ApplyMonitorBounds(_currentMonitorIndex);
            }
            Win32OverlayHelper.ApplyWindowCornerPreference(this, ThemeManager.CurrentSkin == SkinId.CyberCockpit);
        };

        Loaded += (_, _) =>
        {
            ThemeManager.SkinChanged += OnThemeSkinChanged;
            SyncSkinState(ThemeManager.CurrentSkin);
        };
        Closed += (_, _) => ThemeManager.SkinChanged -= OnThemeSkinChanged;

        UpdateMonitorButtonText();
        SyncSkinState(ThemeManager.CurrentSkin);
    }

    private void OnThemeSkinChanged(SkinId skin)
    {
        if (Dispatcher.CheckAccess()) SyncSkinState(skin);
        else Dispatcher.InvokeAsync(() => SyncSkinState(skin));
    }

    private void SyncSkinState(SkinId skin)
    {
        WallSkinDark.IsChecked = skin == SkinId.PrecisionDark;
        WallSkinCyber.IsChecked = skin == SkinId.CyberCockpit;
        WallSkinLight.IsChecked = skin == SkinId.PrecisionLight;
        Win32OverlayHelper.ApplyWindowCornerPreference(this, skin == SkinId.CyberCockpit);

        var glow = TryFindResource("ChartEnableNeonGlow") is true;
        RingWallCpu.EnableNeonGlow = glow;
        RingWallCpuTemp.EnableNeonGlow = glow;
        RingWallGpu.EnableNeonGlow = glow;
        RingWallGpuTemp.EnableNeonGlow = glow;
        CenterDial.EnableNeonGlow = glow;
        RadarChart.EnableNeonGlow = glow;
        BusOscilloscope.EnableNeonGlow = glow;
        DiskIopsBars.EnableNeonGlow = glow;
        ChartCpuWave.EnableNeonGlow = glow;
        ChartGpuWave.EnableNeonGlow = glow;
        ChartMemMini.EnableNeonGlow = glow;
        ChartNetMini.EnableNeonGlow = glow;

        RedrawAllCharts();
    }

    private void UpdateMonitorButtonText()
    {
        var count = Math.Max(1, _monitors.Count);
        TxtScreenIndex.Text = count > 1 ? $"{_currentMonitorIndex + 1}/{count}" : "1/1";
    }

    private void ApplyMonitorBounds(int index)
    {
        _monitors = Win32OverlayHelper.GetMonitors();
        if (_monitors.Count == 0) return;
        _currentMonitorIndex = ((index % _monitors.Count) + _monitors.Count) % _monitors.Count;
        Win32OverlayHelper.MoveWindowToMonitor(this, _monitors[_currentMonitorIndex]);
        UpdateMonitorButtonText();
    }

    public void UpdateFastTelemetry(CorePerfSnapshot core, HardwareSnapshot hw)
    {
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        TxtTopUptime.Text = uptime.Days > 0 ? $"{uptime.Days}d {uptime.Hours}h {uptime.Minutes:D2}m" : $"{uptime.Hours}h {uptime.Minutes:D2}m";

        _hasThermalData = hw.CpuPackageTempC > 0 || hw.GpuCoreTempC > 0;
        TxtTopTemp.Text = hw.CpuPackageTempC > 0 ? $"{hw.CpuPackageTempC:F0}°C" : "-- °C";
        TxtTopNet.Text = FormatHelper.FormatSpeed(core.NetRxBytesPerSec);
        var totalWatts = hw.CpuPackagePowerW + hw.GpuPowerW;
        TxtTopPower.Text = totalWatts > 1 ? $"{totalWatts:F0} W" : (core.CpuFrequencyMhz > 0 ? $"{core.CpuFrequencyMhz:F0} MHz" : "--");

        // CPU wing
        var cpuPct = Math.Clamp(core.CpuTotalPercent, 0, 100);
        RingWallCpu.Value = cpuPct;
        RingWallCpu.CenterSubText = "CPU LOAD";
        RingWallCpu.CenterText = $"{cpuPct:F0}%";
        TxtCpuFreq.Text = core.CpuFrequencyMhz > 0 ? $"{core.CpuFrequencyMhz / 1000.0:F2}G" : "--";
        TxtCpuW.Text = hw.CpuPackagePowerW > 0 ? $"{hw.CpuPackagePowerW:F0}W" : "--W";
        TxtCpuFan.Text = hw.PrimaryFanRpm > 0 ? $"{hw.PrimaryFanRpm:F0}" : "--";

        if (hw.CpuPackageTempC > 0)
        {
            RingWallCpuTemp.Value = Math.Clamp(hw.CpuPackageTempC, 0, 100);
            RingWallCpuTemp.CenterSubText = "CPU TEMP";
            RingWallCpuTemp.CenterText = $"{hw.CpuPackageTempC:F0}°C";
        }
        else
        {
            RingWallCpuTemp.Value = cpuPct;
            RingWallCpuTemp.CenterSubText = "CLOCK";
            RingWallCpuTemp.CenterText = core.CpuFrequencyMhz > 0 ? $"{core.CpuFrequencyMhz / 1000.0:F1}G" : "--";
        }

        // GPU wing
        var gpuPct = Math.Clamp(core.Gpu3DPercent, 0, 100);
        var vramPct = core.GpuVramTotalBytes > 0 ? Math.Clamp(core.GpuVramUsedBytes * 100.0 / core.GpuVramTotalBytes, 0, 100) : 0;
        RingWallGpu.Value = gpuPct;
        RingWallGpu.CenterSubText = "GPU LOAD";
        RingWallGpu.CenterText = $"{gpuPct:F0}%";

        if (hw.GpuCoreTempC > 0)
        {
            RingWallGpuTemp.Value = Math.Clamp(hw.GpuCoreTempC, 0, 100);
            RingWallGpuTemp.CenterSubText = "GPU TEMP";
            RingWallGpuTemp.CenterText = $"{hw.GpuCoreTempC:F0}°C";
        }
        else
        {
            RingWallGpuTemp.Value = vramPct;
            RingWallGpuTemp.CenterSubText = "VRAM";
            RingWallGpuTemp.CenterText = $"{vramPct:F0}%";
        }

        TxtWallVramBadge.Text = core.GpuVramTotalBytes > 0 ? FormatHelper.FormatBytes(core.GpuVramTotalBytes) : "VRAM";
        TxtWallVramDetail.Text = $"{FormatHelper.FormatBytes(core.GpuVramUsedBytes)} / {FormatHelper.FormatBytes(core.GpuVramTotalBytes)}";
        BarWallVram.Value = vramPct;
        TxtVramPctSmall.Text = $"{vramPct:F0}%";
        TxtGpuW.Text = hw.GpuPowerW > 0 ? $"{hw.GpuPowerW:F0}W" : "--W";
        TxtGpuFanRpm.Text = hw.GpuFanRpm > 0 ? $"{hw.GpuFanRpm:F0}" : "--";

        // Memory
        var memPct = core.MemTotalBytes > 0 ? Math.Clamp(core.MemUsedBytes * 100.0 / core.MemTotalBytes, 0, 100) : 0;
        BarWallMem.Value = memPct;
        TxtWallMemCompact.Text = $"{FormatHelper.FormatBytes(core.MemUsedBytes)} / {FormatHelper.FormatBytes(core.MemTotalBytes)} ({memPct:F0}%)";

        // Disk & Network
        var diskReadMb = core.DiskReadBytesPerSec / (1024.0 * 1024.0);
        var diskWriteMb = core.DiskWriteBytesPerSec / (1024.0 * 1024.0);
        var diskTotalMb = diskReadMb + diskWriteMb;
        var diskEqScore = diskTotalMb > 0.05
            ? Math.Clamp(Math.Log10(1.0 + diskTotalMb) / Math.Log10(1.0 + 250.0) * 100.0, 4.0, 100.0)
            : 0.0;
        var diskScopeScore = Math.Clamp(diskTotalMb / 120.0 * 100.0, 0.0, 100.0);
        TxtWallDiskIoCompact.Text = $"R {diskReadMb:F1} | W {diskWriteMb:F1} MB/s";

        _diskEqualizer.RemoveAt(0);
        _diskEqualizer.Add(diskEqScore);
        DiskIopsBars.Values = _diskEqualizer.ToArray();

        TxtNetCompact.Text = $"↓ {FormatHelper.FormatSpeed(core.NetRxBytesPerSec)} | ↑ {FormatHelper.FormatSpeed(core.NetTxBytesPerSec)}";
        var avgFan = hw.PrimaryFanRpm > 0 ? $"{hw.PrimaryFanRpm:F0} RPM" : (hw.GpuFanRpm > 0 ? $"{hw.GpuFanRpm:F0} RPM" : "-- RPM");
        TxtNetFanSummary.Text = avgFan;

        // Center Concentric Dial & Distribution Bar
        var thermalNorm = hw.CpuPackageTempC > 0 ? Math.Clamp(hw.CpuPackageTempC, 0, 100) : Math.Clamp((cpuPct + gpuPct) * 0.5, 0, 100);
        CenterDial.CpuValue = cpuPct;
        CenterDial.GpuValue = gpuPct;
        CenterDial.MemValue = memPct;
        CenterDial.ThermalValue = thermalNorm;
        CenterDial.TotalLoadValue = Math.Clamp(cpuPct * 0.45 + gpuPct * 0.30 + memPct * 0.25, 0, 100);

        DistCpuCol.Width = new GridLength(Math.Max(6.0, cpuPct), GridUnitType.Star);
        DistGpuCol.Width = new GridLength(Math.Max(6.0, gpuPct), GridUnitType.Star);
        DistMemCol.Width = new GridLength(Math.Max(6.0, memPct), GridUnitType.Star);
        DistDiskCol.Width = new GridLength(Math.Max(6.0, diskEqScore), GridUnitType.Star);
        TxtDistCpu.Text = $"{cpuPct:F0}%";
        TxtDistGpu.Text = $"{gpuPct:F0}%";
        TxtDistMem.Text = $"{memPct:F0}%";
        TxtDistDisk.Text = $"{diskTotalMb:F1}M";

        var netTotalKb = (core.NetRxBytesPerSec + core.NetTxBytesPerSec) / 1024.0;
        var netScopeScore = netTotalKb > 0.5
            ? Math.Clamp(Math.Log10(1.0 + netTotalKb) / Math.Log10(1.0 + 50_000.0) * 100.0, 2.0, 100.0)
            : 0.0;
        var radarDiskScore = Math.Clamp(diskEqScore, 5.0, 100.0);
        var radarNetScore = Math.Clamp(netScopeScore, 5.0, 100.0);
        RadarChart.Values = [cpuPct, gpuPct, memPct, vramPct, radarDiskScore, radarNetScore];

        // 4-Channel Real Telemetry Oscilloscope:
        // Ch0 = CPU Temp (20..100°C -> 0..100, fallback CPU load), Ch1 = GPU Temp (fallback GPU load),
        // Ch2 = Disk Total Throughput (0..120 MB/s), Ch3 = Network Activity (log-scaled)
        var ch0Scope = hw.CpuPackageTempC > 0
            ? Math.Clamp((hw.CpuPackageTempC - 20.0) / 80.0 * 100.0, 0.0, 100.0)
            : cpuPct;
        var ch1Scope = hw.GpuCoreTempC > 0
            ? Math.Clamp((hw.GpuCoreTempC - 20.0) / 80.0 * 100.0, 0.0, 100.0)
            : gpuPct;
        TxtScopeCh0.Text = hw.CpuPackageTempC > 0 ? "CPU°" : "CPU";
        TxtScopeCh1.Text = hw.GpuCoreTempC > 0 ? "GPU°" : "GPU";
        BusOscilloscope.PushSample(ch0Scope, ch1Scope, diskScopeScore, netScopeScore);

        TxtCenterTemp.Text = hw.CpuPackageTempC > 0 ? $"{hw.CpuPackageTempC:F0}°C" : (hw.GpuCoreTempC > 0 ? $"GPU {hw.GpuCoreTempC:F0}°C" : "-- °C");
        TxtCenterFan.Text = avgFan;

        Push(_cpuHistory, cpuPct);
        Push(_memHistory, memPct);
        Push(_gpuHistory, gpuPct);
        Push(_cpuTempHistory, hw.CpuPackageTempC);
        Push(_gpuTempHistory, hw.GpuCoreTempC);
        Push(_diskIoHistory, diskTotalMb);
        Push(_netRxHistory, core.NetRxBytesPerSec / 1024.0);
        Push(_netTxHistory, core.NetTxBytesPerSec / 1024.0);

        RedrawAllCharts();
    }

    public void UpdateCoreDetails(CoreDetailsDto details)
    {
        var cpuModel = string.IsNullOrWhiteSpace(details.CpuModel) ? "CPU" : details.CpuModel.Trim();
        TxtWallCpuModel.Text = cpuModel;
        TxtWallCpuModel.ToolTip = cpuModel;
        TxtWallThreadsTag.Text = $"{details.CoreLoads.Length}T";

        var gpuModel = string.IsNullOrWhiteSpace(details.GpuModel) ? "GPU // GRAPHICS" : details.GpuModel.Trim();
        TxtWallGpuModel.Text = gpuModel;
        TxtWallGpuModel.ToolTip = gpuModel;

        var cores = new List<WallCoreVm>(details.CoreLoads.Length);
        var peakIdx = 0;
        var peakVal = 0.0;
        for (var i = 0; i < details.CoreLoads.Length; i++)
        {
            var val = Math.Clamp(details.CoreLoads[i], 0, 100);
            if (val > peakVal)
            {
                peakVal = val;
                peakIdx = i;
            }
            cores.Add(new WallCoreVm($"C{i + 1:D2}", $"{val:F0}%", val));
        }
        WallCoreList.ItemsSource = cores;
        TxtCpuPeak.Text = $"C{peakIdx + 1:D2} {peakVal:F0}%";

        if (!_hasProcessData && details.CoreLoads.Length > 0)
        {
            WallTopList.ItemsSource = details.CoreLoads
                .Select((load, idx) => new { idx, load = Math.Clamp(load, 0, 100) })
                .OrderByDescending(x => x.load)
                .Take(3)
                .Select(x => new WallTopVm($"CORE {x.idx + 1:D2}", $"{x.load:F0}%", x.load))
                .ToList();
        }

        WallDiskList.ItemsSource = details.Disks.Take(3).Select(d =>
        {
            var used = d.TotalBytes > d.FreeBytes ? d.TotalBytes - d.FreeBytes : 0;
            var pct = d.TotalBytes > 0 ? (used * 100.0 / d.TotalBytes) : 0;
            var tag = string.IsNullOrWhiteSpace(d.Name) ? "?" : d.Name.TrimEnd('\\');
            var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "SSD" : d.VolumeLabel;
            return new WallDiskVm(tag, label, $"{pct:F0}% | 余 {FormatHelper.FormatBytes(d.FreeBytes)}", pct);
        }).ToList();
    }

    public void UpdateProcessNetDetails(ProcessNetDetailsDto? details)
    {
        if (details is null || details.Processes.Count == 0)
        {
            _hasProcessData = false;
            return;
        }

        _hasProcessData = true;
        WallTopList.ItemsSource = details.Processes
            .OrderByDescending(p => p.CpuPercent)
            .Take(3)
            .Select(p => new WallTopVm(
                p.Name,
                $"{p.CpuPercent:F1}%",
                Math.Clamp(p.CpuPercent, 0, 100)))
            .ToList();
    }

    public void SetProcessModuleState(bool enabled)
    {
        if (!enabled) _hasProcessData = false;
    }

    private static void Push(List<double> list, double value)
    {
        if (list.Count >= MaxPoints) list.RemoveAt(0);
        list.Add(Math.Max(0, value));
    }

    private void RedrawAllCharts()
    {
        if (_cpuHistory.Count < 2) return;

        var glow = TryFindResource("ChartEnableNeonGlow") is true;
        var accent = TryFindResource("BrushAccent9") as Brush ?? Brushes.DeepSkyBlue;
        var accentFill = TryFindResource("BrushChartCpuArea") as Brush ?? Brushes.Transparent;
        var success = TryFindResource("BrushSuccess9") as Brush ?? Brushes.LimeGreen;
        var successFill = TryFindResource("BrushChartMemArea") as Brush ?? Brushes.Transparent;
        var secondary = TryFindResource("BrushSecondary9") as Brush ?? Brushes.MediumPurple;
        var secondaryFill = TryFindResource("BrushChartGpuArea") as Brush ?? Brushes.Transparent;
        var warn = TryFindResource("BrushWarning9") as Brush ?? Brushes.Orange;
        var warnFill = TryFindResource("BrushThermalArea") as Brush ?? accentFill;

        var spanSec = Math.Max(1, _cpuHistory.Count - 1);
        string[] xLabels = [$"-{spanSec}s", "现在"];

        ChartCpuWave.EnableNeonGlow = glow;
        ChartCpuWave.MinY = 0;
        ChartCpuWave.MaxY = 100;
        ChartCpuWave.YAxisUnit = "%";
        ChartCpuWave.XAxisLabels = xLabels;
        ChartCpuWave.Series = _hasThermalData
            ? [
                new ChartSeries { Name = "TEMP", Unit = "°C", Values = _cpuTempHistory.ToArray(), Stroke = warn, Fill = warnFill },
                new ChartSeries { Name = "CPU", Unit = "%", Values = _cpuHistory.ToArray(), Stroke = accent, Fill = accentFill }
              ]
            : [
                new ChartSeries { Name = "CPU", Unit = "%", Values = _cpuHistory.ToArray(), Stroke = accent, Fill = accentFill }
              ];

        ChartGpuWave.EnableNeonGlow = glow;
        ChartGpuWave.MinY = 0;
        ChartGpuWave.MaxY = 100;
        ChartGpuWave.YAxisUnit = "%";
        ChartGpuWave.XAxisLabels = xLabels;
        ChartGpuWave.Series = _hasThermalData
            ? [
                new ChartSeries { Name = "TEMP", Unit = "°C", Values = _gpuTempHistory.ToArray(), Stroke = warn, Fill = warnFill },
                new ChartSeries { Name = "GPU", Unit = "%", Values = _gpuHistory.ToArray(), Stroke = secondary, Fill = secondaryFill }
              ]
            : [
                new ChartSeries { Name = "GPU", Unit = "%", Values = _gpuHistory.ToArray(), Stroke = secondary, Fill = secondaryFill }
              ];

        ChartMemMini.EnableNeonGlow = glow;
        ChartMemMini.MinY = 0;
        ChartMemMini.MaxY = 100;
        ChartMemMini.YAxisUnit = "%";
        ChartMemMini.XAxisLabels = [];
        ChartMemMini.Series =
        [
            new ChartSeries { Name = "MEM", Unit = "%", Values = _memHistory.ToArray(), Stroke = success, Fill = successFill }
        ];

        ChartNetMini.EnableNeonGlow = glow;
        ChartNetMini.AutoScaleY = true;
        ChartNetMini.XAxisLabels = [];
        var peakNetKb = Math.Max(_netRxHistory.Max(), _netTxHistory.Max());
        if (peakNetKb >= 1024.0)
        {
            ChartNetMini.YAxisUnit = "M";
            ChartNetMini.Series =
            [
                new ChartSeries { Name = "TX", Unit = " MB/s", Values = _netTxHistory.Select(v => v / 1024.0).ToArray(), Stroke = secondary, Fill = secondaryFill },
                new ChartSeries { Name = "RX", Unit = " MB/s", Values = _netRxHistory.Select(v => v / 1024.0).ToArray(), Stroke = accent, Fill = accentFill }
            ];
        }
        else
        {
            ChartNetMini.YAxisUnit = "K";
            ChartNetMini.Series =
            [
                new ChartSeries { Name = "TX", Unit = " KB/s", Values = _netTxHistory.ToArray(), Stroke = secondary, Fill = secondaryFill },
                new ChartSeries { Name = "RX", Unit = " KB/s", Values = _netRxHistory.ToArray(), Stroke = accent, Fill = accentFill }
            ];
        }
    }

    private void WallSkin_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, WallSkinCyber)) _onSkinChanged(SkinId.CyberCockpit);
        else if (ReferenceEquals(sender, WallSkinLight)) _onSkinChanged(SkinId.PrecisionLight);
        else _onSkinChanged(SkinId.PrecisionDark);
    }

    private void BtnSwitchMonitor_Click(object sender, RoutedEventArgs e) => ApplyMonitorBounds(_currentMonitorIndex + 1);

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && _monitors.Count <= 1) DragMove();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
