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
    private const int MaxPoints = 60;
    private readonly Action<SkinId> _onSkinChanged;
    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly List<double> _cpuHistory = new(MaxPoints);
    private readonly List<double> _memHistory = new(MaxPoints);
    private readonly List<double> _gpuHistory = new(MaxPoints);
    private readonly List<double> _cpuTempHistory = new(MaxPoints);
    private readonly List<double> _gpuTempHistory = new(MaxPoints);
    private readonly List<double> _diskReadHistory = new(MaxPoints);
    private readonly List<double> _diskWriteHistory = new(MaxPoints);
    private readonly List<double> _netRxHistory = new(MaxPoints);
    private readonly List<double> _netTxHistory = new(MaxPoints);

    private List<Win32OverlayHelper.MonitorBoundsInfo> _monitors = [];
    private int _currentMonitorIndex;
    private bool _hasThermalData;
    private bool _hasProcessData;

    public sealed record WallCoreVm(string Label, string ValueText, double BarHeight);
    public sealed record WallTopVm(string Name, string ValueText, double Percent);
    public sealed record WallDiskVm(string DriveTag, string Label, string CapacityText, double UsedPercent);
    public sealed record WallAdapterVm(string Name, string RateText);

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
        RingWallMem.EnableNeonGlow = glow;
        RingWallGpu.EnableNeonGlow = glow;
        RingWallTemp.EnableNeonGlow = glow;
        RingWallNet.EnableNeonGlow = glow;
        ChartCompute.EnableNeonGlow = glow;
        ChartThermalIo.EnableNeonGlow = glow;
        ChartNetwork.EnableNeonGlow = glow;

        RedrawAllCharts();
    }

    private void UpdateMonitorButtonText()
    {
        var count = Math.Max(1, _monitors.Count);
        BtnSwitchMonitor.Content = count > 1
            ? $"屏幕 {_currentMonitorIndex + 1}/{count}"
            : "主屏幕";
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
        TxtWallClock.Text = DateTime.Now.ToString("HH:mm:ss");

        TxtWallCpuPct.Text = $"{core.CpuTotalPercent:F1}%";
        RingWallCpu.Value = Math.Clamp(core.CpuTotalPercent, 0, 100);
        var freqText = core.CpuFrequencyMhz > 0 ? $"{core.CpuFrequencyMhz:F0} MHz" : "-- MHz";
        TxtWallCpuSub.Text = hw.CpuPackageTempC > 0 ? $"{freqText} | {hw.CpuPackageTempC:F0}°C | {hw.CpuPackagePowerW:F0}W" : freqText;

        var memPct = core.MemTotalBytes > 0 ? (core.MemUsedBytes * 100.0 / core.MemTotalBytes) : 0;
        TxtWallMemPct.Text = $"{memPct:F1}%";
        RingWallMem.Value = Math.Clamp(memPct, 0, 100);
        TxtWallMemSub.Text = $"{FormatHelper.FormatBytes(core.MemUsedBytes)} / {FormatHelper.FormatBytes(core.MemTotalBytes)}";

        TxtWallGpuPct.Text = $"{core.Gpu3DPercent:F1}%";
        RingWallGpu.Value = Math.Clamp(core.Gpu3DPercent, 0, 100);
        var vramText = core.GpuVramTotalBytes > 0
            ? $"显存 {FormatHelper.FormatBytes(core.GpuVramUsedBytes)}/{FormatHelper.FormatBytes(core.GpuVramTotalBytes)}"
            : $"显存 {FormatHelper.FormatBytes(core.GpuVramUsedBytes)}";
        TxtWallGpuSub.Text = hw.GpuCoreTempC > 0 ? $"{vramText} | {hw.GpuCoreTempC:F0}°C" : vramText;

        _hasThermalData = hw.CpuPackageTempC > 0 || hw.GpuCoreTempC > 0;
        if (_hasThermalData)
        {
            TxtWallTempLabel.Text = "核心散热 TEMP";
            TxtWallTempHero.Text = $"{hw.CpuPackageTempC:F0}°C";
            RingWallTemp.Value = Math.Clamp(hw.CpuPackageTempC, 0, 100);
            var fanA = hw.PrimaryFanRpm > 0 ? $"{hw.PrimaryFanRpm:F0} RPM" : "风扇待机";
            var fanB = hw.GpuFanRpm > 0 ? $" | GPU {hw.GpuFanRpm:F0}" : string.Empty;
            TxtWallFanSub.Text = $"GPU {hw.GpuCoreTempC:F0}°C | {fanA}{fanB}";
        }
        else
        {
            TxtWallTempLabel.Text = "图形温度 / 散热";
            TxtWallTempHero.Text = "待开启";
            RingWallTemp.Value = 0;
            TxtWallFanSub.Text = "启用硬件传感器可显实时温度";
        }

        TxtWallNetHero.Text = FormatHelper.FormatSpeed(core.NetRxBytesPerSec);
        var netMbps = (core.NetRxBytesPerSec + core.NetTxBytesPerSec) * 8.0 / 1_000_000.0;
        RingWallNet.Value = Math.Clamp(netMbps, 0, 100);
        TxtWallIoSub.Text = $"↑ {FormatHelper.FormatSpeed(core.NetTxBytesPerSec)} | 盘 {FormatHelper.FormatSpeed(core.DiskReadBytesPerSec + core.DiskWriteBytesPerSec)}";

        WallLegCpu.Text = $"CPU {core.CpuTotalPercent:F0}%";
        WallLegMem.Text = $"内存 {memPct:F0}%";
        WallLegGpu.Text = $"GPU {core.Gpu3DPercent:F0}%";

        Push(_cpuHistory, core.CpuTotalPercent);
        Push(_memHistory, memPct);
        Push(_gpuHistory, core.Gpu3DPercent);
        Push(_cpuTempHistory, hw.CpuPackageTempC);
        Push(_gpuTempHistory, hw.GpuCoreTempC);
        Push(_diskReadHistory, core.DiskReadBytesPerSec / (1024.0 * 1024.0));
        Push(_diskWriteHistory, core.DiskWriteBytesPerSec / (1024.0 * 1024.0));
        Push(_netRxHistory, core.NetRxBytesPerSec / 1024.0);
        Push(_netTxHistory, core.NetTxBytesPerSec / 1024.0);

        RedrawAllCharts();
    }

    public void UpdateCoreDetails(CoreDetailsDto details)
    {
        TxtWallCpuModel.Text = details.CpuModel;

        const double maxH = 36.0;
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
            cores.Add(new WallCoreVm($"C{i}", $"{val:F0}%", Math.Max(3.0, val / 100.0 * maxH)));
        }
        WallCoreList.ItemsSource = cores;
        TxtWallPeakCore.Text = details.CoreLoads.Length > 0 ? $"峰值 C{peakIdx} {peakVal:F0}%" : "--";

        if (!_hasProcessData && details.CoreLoads.Length > 0)
        {
            TxtWallRankTitle.Text = "高负载核心排行 Top 5";
            BtnEnableProcOnWall.Visibility = Visibility.Visible;
            WallTopList.ItemsSource = details.CoreLoads
                .Select((load, idx) => new { idx, load = Math.Clamp(load, 0, 100) })
                .OrderByDescending(x => x.load)
                .Take(5)
                .Select(x => new WallTopVm($"逻辑核心 {x.idx}", $"{x.load:F1}%", x.load))
                .ToList();
        }

        WallDiskList.ItemsSource = details.Disks.Take(4).Select(d =>
        {
            var used = d.TotalBytes > d.FreeBytes ? d.TotalBytes - d.FreeBytes : 0;
            var pct = d.TotalBytes > 0 ? (used * 100.0 / d.TotalBytes) : 0;
            var tag = string.IsNullOrWhiteSpace(d.Name) ? "?" : d.Name.TrimEnd('\\');
            var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "本地磁盘" : d.VolumeLabel;
            return new WallDiskVm(tag, label, $"余 {FormatHelper.FormatBytes(d.FreeBytes)}", pct);
        }).ToList();

        WallAdapterList.ItemsSource = details.Adapters.Take(2).Select(a =>
            new WallAdapterVm(a.Name, $"↓ {FormatHelper.FormatSpeed(a.RxBytesPerSec)} | ↑ {FormatHelper.FormatSpeed(a.TxBytesPerSec)}")).ToList();
    }

    public void UpdateProcessNetDetails(ProcessNetDetailsDto? details)
    {
        if (details is null || details.Processes.Count == 0)
        {
            _hasProcessData = false;
            return;
        }

        _hasProcessData = true;
        TxtWallRankTitle.Text = "进程 CPU 占用排行 Top 5";
        BtnEnableProcOnWall.Visibility = Visibility.Collapsed;

        WallTopList.ItemsSource = details.Processes
            .OrderByDescending(p => p.CpuPercent)
            .Take(5)
            .Select(p => new WallTopVm(
                p.Name,
                $"{p.CpuPercent:F1}% | {FormatHelper.FormatMegabytes(p.WorkingSetBytes)}",
                Math.Clamp(p.CpuPercent, 0, 100)))
            .ToList();
    }

    public void SetProcessModuleState(bool enabled)
    {
        if (!enabled)
        {
            _hasProcessData = false;
        }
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
        var warn = TryFindResource("BrushWarning9") as Brush ?? Brushes.Gold;

        var spanSec = Math.Max(1, _cpuHistory.Count - 1);
        string[] xLabels = [$"-{spanSec}s", $"-{Math.Max(1, spanSec / 2)}s", "现在"];

        // 1. Compute chart
        ChartCompute.EnableNeonGlow = glow;
        ChartCompute.MinY = 0;
        ChartCompute.MaxY = 100;
        ChartCompute.YAxisUnit = "%";
        ChartCompute.XAxisLabels = xLabels;
        ChartCompute.Series =
        [
            new ChartSeries { Name = "内存", Unit = "%", Values = _memHistory.ToArray(), Stroke = success, Fill = successFill },
            new ChartSeries { Name = "GPU", Unit = "%", Values = _gpuHistory.ToArray(), Stroke = secondary, Fill = secondaryFill },
            new ChartSeries { Name = "CPU", Unit = "%", Values = _cpuHistory.ToArray(), Stroke = accent, Fill = accentFill }
        ];

        // 2. Thermal (if active) or Disk R/W
        ChartThermalIo.EnableNeonGlow = glow;
        ChartThermalIo.XAxisLabels = xLabels;
        if (_hasThermalData)
        {
            TxtMidChartTitle.Text = "核心温度实时趋势";
            TxtMidChartLegend.Text = $"CPU {_cpuTempHistory[^1]:F0}°C | GPU {_gpuTempHistory[^1]:F0}°C";
            ChartThermalIo.AutoScaleY = false;
            ChartThermalIo.MinY = 20;
            ChartThermalIo.MaxY = 100;
            ChartThermalIo.YAxisUnit = "°";
            ChartThermalIo.Series =
            [
                new ChartSeries { Name = "GPU温度", Unit = "°C", Values = _gpuTempHistory.ToArray(), Stroke = secondary, Fill = secondaryFill },
                new ChartSeries { Name = "CPU温度", Unit = "°C", Values = _cpuTempHistory.ToArray(), Stroke = warn, Fill = accentFill }
            ];
        }
        else
        {
            TxtMidChartTitle.Text = "磁盘读写实时吞吐";
            TxtMidChartLegend.Text = $"读 {_diskReadHistory[^1]:F1} | 写 {_diskWriteHistory[^1]:F1} MB/s";
            ChartThermalIo.AutoScaleY = true;
            ChartThermalIo.YAxisUnit = "M";
            ChartThermalIo.Series =
            [
                new ChartSeries { Name = "写入", Unit = " MB/s", Values = _diskWriteHistory.ToArray(), Stroke = secondary, Fill = secondaryFill },
                new ChartSeries { Name = "读取", Unit = " MB/s", Values = _diskReadHistory.ToArray(), Stroke = accent, Fill = accentFill }
            ];
        }

        // 3. Network chart
        ChartNetwork.EnableNeonGlow = glow;
        ChartNetwork.AutoScaleY = true;
        ChartNetwork.XAxisLabels = xLabels;
        var peakNetKb = Math.Max(_netRxHistory.Max(), _netTxHistory.Max());
        if (peakNetKb >= 1024.0)
        {
            ChartNetwork.YAxisUnit = "M";
            TxtNetChartLegend.Text = $"↓ {_netRxHistory[^1] / 1024.0:F1} | ↑ {_netTxHistory[^1] / 1024.0:F1} MB/s";
            ChartNetwork.Series =
            [
                new ChartSeries { Name = "上行", Unit = " MB/s", Values = _netTxHistory.Select(v => v / 1024.0).ToArray(), Stroke = secondary, Fill = secondaryFill },
                new ChartSeries { Name = "下行", Unit = " MB/s", Values = _netRxHistory.Select(v => v / 1024.0).ToArray(), Stroke = accent, Fill = accentFill }
            ];
        }
        else
        {
            ChartNetwork.YAxisUnit = "K";
            TxtNetChartLegend.Text = $"↓ {_netRxHistory[^1]:F0} | ↑ {_netTxHistory[^1]:F0} KB/s";
            ChartNetwork.Series =
            [
                new ChartSeries { Name = "上行", Unit = " KB/s", Values = _netTxHistory.ToArray(), Stroke = secondary, Fill = secondaryFill },
                new ChartSeries { Name = "下行", Unit = " KB/s", Values = _netRxHistory.ToArray(), Stroke = accent, Fill = accentFill }
            ];
        }
    }

    private void WallSkin_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, WallSkinCyber)) _onSkinChanged(SkinId.CyberCockpit);
        else if (ReferenceEquals(sender, WallSkinLight)) _onSkinChanged(SkinId.PrecisionLight);
        else _onSkinChanged(SkinId.PrecisionDark);
    }

    private void BtnSwitchMonitor_Click(object sender, RoutedEventArgs e)
    {
        ApplyMonitorBounds(_currentMonitorIndex + 1);
    }

    private async void BtnEnableProcOnWall_Click(object sender, RoutedEventArgs e)
    {
        BtnEnableProcOnWall.IsEnabled = false;
        try
        {
            await _onToggleModule(ModuleId.ProcessNet, true).ConfigureAwait(true);
        }
        finally
        {
            BtnEnableProcOnWall.IsEnabled = true;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && _monitors.Count <= 1)
        {
            DragMove();
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
