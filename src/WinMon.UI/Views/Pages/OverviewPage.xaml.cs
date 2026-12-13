using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinMon.Contracts.Ipc;
using WinMon.UI.Controls;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class OverviewPage : UserControl
{
    private const int MaxHistoryPoints = 60;
    private readonly List<double> _cpuHistory = new(MaxHistoryPoints);
    private readonly List<double> _memHistory = new(MaxHistoryPoints);
    private readonly List<double> _gpuHistory = new(MaxHistoryPoints);

    public sealed record CoreItemVm(string Label, string ValueText, double BarHeight);
    public sealed record DiskItemVm(string DriveTag, string Label, string CapacityText, double UsedPercent);
    public sealed record AdapterItemVm(string Name, string RateText);

    public OverviewPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ThemeManager.SkinChanged += OnSkinChanged;
            SyncThemeChartProps();
            RedrawSparklines();
        };
        Unloaded += (_, _) => ThemeManager.SkinChanged -= OnSkinChanged;
    }

    private void OnSkinChanged(Contracts.Config.SkinId _)
    {
        if (Dispatcher.CheckAccess())
        {
            SyncThemeChartProps();
            RedrawSparklines();
        }
        else
        {
            Dispatcher.InvokeAsync(() =>
            {
                SyncThemeChartProps();
                RedrawSparklines();
            });
        }
    }

    private void SyncThemeChartProps()
    {
        var glow = TryFindResource("ChartEnableNeonGlow") is true;
        PerfChart.EnableNeonGlow = glow;
        RingCpu.EnableNeonGlow = glow;
        RingMem.EnableNeonGlow = glow;
        RingGpu.EnableNeonGlow = glow;
        RingNet.EnableNeonGlow = glow;
    }

    public void UpdateSnapshot(CorePerfSnapshot snap, HardwareSnapshot hw)
    {
        TxtCpuValue.Text = $"{snap.CpuTotalPercent:F1}%";
        RingCpu.Value = Math.Clamp(snap.CpuTotalPercent, 0, 100);
        var freqText = snap.CpuFrequencyMhz > 0 ? $"{snap.CpuFrequencyMhz:F0} MHz" : "-- MHz";
        TxtCpuSub.Text = hw.CpuPackageTempC > 0 ? $"{freqText} | {hw.CpuPackageTempC:F0} °C" : freqText;

        var memPct = snap.MemTotalBytes > 0 ? (snap.MemUsedBytes * 100.0 / snap.MemTotalBytes) : 0;
        TxtMemValue.Text = $"{memPct:F1}%";
        RingMem.Value = Math.Clamp(memPct, 0, 100);
        TxtMemSub.Text = $"{FormatHelper.FormatBytes(snap.MemUsedBytes)} / {FormatHelper.FormatBytes(snap.MemTotalBytes)}";

        TxtGpuValue.Text = $"{snap.Gpu3DPercent:F1}%";
        RingGpu.Value = Math.Clamp(snap.Gpu3DPercent, 0, 100);
        var vramText = snap.GpuVramTotalBytes > 0
            ? $"显存 {FormatHelper.FormatBytes(snap.GpuVramUsedBytes)} / {FormatHelper.FormatBytes(snap.GpuVramTotalBytes)}"
            : $"显存 {FormatHelper.FormatBytes(snap.GpuVramUsedBytes)}";
        TxtGpuSub.Text = hw.GpuCoreTempC > 0 ? $"{vramText} | {hw.GpuCoreTempC:F0} °C" : vramText;

        TxtNetDownValue.Text = FormatHelper.FormatSpeed(snap.NetRxBytesPerSec);
        var netMbps = (snap.NetRxBytesPerSec + snap.NetTxBytesPerSec) * 8.0 / 1_000_000.0;
        RingNet.Value = Math.Clamp(netMbps, 0, 100);
        TxtNetUpSub.Text = $"上传 {FormatHelper.FormatSpeed(snap.NetTxBytesPerSec)}";

        LegendCpu.Text = $"CPU {snap.CpuTotalPercent:F0}%";
        LegendMem.Text = $"内存 {memPct:F0}%";
        LegendGpu.Text = $"GPU {snap.Gpu3DPercent:F0}%";

        TxtDiskIo.Text = $"读 {FormatHelper.FormatSpeed(snap.DiskReadBytesPerSec)} | 写 {FormatHelper.FormatSpeed(snap.DiskWriteBytesPerSec)}";

        PushPoint(_cpuHistory, snap.CpuTotalPercent);
        PushPoint(_memHistory, memPct);
        PushPoint(_gpuHistory, snap.Gpu3DPercent);
        RedrawSparklines();
    }

    public void UpdateDetails(CoreDetailsDto details)
    {
        TxtCpuModel.Text = details.CpuModel;

        const double maxBarHeight = 56.0;
        var cores = new List<CoreItemVm>(details.CoreLoads.Length);
        for (var i = 0; i < details.CoreLoads.Length; i++)
        {
            var val = Math.Clamp(details.CoreLoads[i], 0, 100);
            var bh = Math.Max(3.0, val / 100.0 * maxBarHeight);
            cores.Add(new CoreItemVm($"C{i}", $"{val:F0}%", bh));
        }
        CoreLoadsList.ItemsSource = cores;

        var disks = new List<DiskItemVm>(details.Disks.Count);
        foreach (var d in details.Disks)
        {
            var used = d.TotalBytes > d.FreeBytes ? d.TotalBytes - d.FreeBytes : 0;
            var pct = d.TotalBytes > 0 ? (used * 100.0 / d.TotalBytes) : 0;
            var driveTag = string.IsNullOrWhiteSpace(d.Name) ? "?" : d.Name.TrimEnd('\\');
            var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "本地磁盘" : d.VolumeLabel;
            disks.Add(new DiskItemVm(
                driveTag,
                label,
                $"可用 {FormatHelper.FormatBytes(d.FreeBytes)} / {FormatHelper.FormatBytes(d.TotalBytes)}",
                pct));
        }
        DiskList.ItemsSource = disks;

        var adapters = new List<AdapterItemVm>(details.Adapters.Count);
        foreach (var a in details.Adapters)
        {
            adapters.Add(new AdapterItemVm(
                a.Name,
                $"↓ {FormatHelper.FormatSpeed(a.RxBytesPerSec)} | ↑ {FormatHelper.FormatSpeed(a.TxBytesPerSec)}"));
        }
        AdapterList.ItemsSource = adapters;
    }

    private void LegendToggle_Click(object sender, RoutedEventArgs e) => RedrawSparklines();

    private static void PushPoint(List<double> list, double value)
    {
        if (list.Count >= MaxHistoryPoints)
            list.RemoveAt(0);
        list.Add(Math.Clamp(value, 0, 100));
    }

    private void RedrawSparklines()
    {
        if (_cpuHistory.Count < 2) return;

        var cpuStroke = TryFindResource("BrushAccent9") as Brush ?? Brushes.DeepSkyBlue;
        var cpuFill = TryFindResource("BrushChartCpuArea") as Brush ?? Brushes.Transparent;
        var memStroke = TryFindResource("BrushSuccess9") as Brush ?? Brushes.LimeGreen;
        var memFill = TryFindResource("BrushChartMemArea") as Brush ?? Brushes.Transparent;
        var gpuStroke = TryFindResource("BrushSecondary9") as Brush ?? Brushes.MediumPurple;
        var gpuFill = TryFindResource("BrushChartGpuArea") as Brush ?? Brushes.Transparent;

        PerfChart.EnableNeonGlow = TryFindResource("ChartEnableNeonGlow") is true;
        PerfChart.MinY = 0;
        PerfChart.MaxY = 100;
        PerfChart.YAxisUnit = "%";

        var spanSec = Math.Max(1, _cpuHistory.Count - 1);
        PerfChart.XAxisLabels = [$"-{spanSec}s", $"-{Math.Max(1, spanSec / 2)}s", "现在"];

        PerfChart.Series =
        [
            new ChartSeries
            {
                Name = "内存",
                Unit = "%",
                Values = _memHistory.ToArray(),
                Stroke = memStroke,
                Fill = memFill,
                IsVisible = BtnLegendMem.IsChecked == true
            },
            new ChartSeries
            {
                Name = "GPU",
                Unit = "%",
                Values = _gpuHistory.ToArray(),
                Stroke = gpuStroke,
                Fill = gpuFill,
                IsVisible = BtnLegendGpu.IsChecked == true
            },
            new ChartSeries
            {
                Name = "CPU",
                Unit = "%",
                Values = _cpuHistory.ToArray(),
                Stroke = cpuStroke,
                Fill = cpuFill,
                IsVisible = BtnLegendCpu.IsChecked == true
            }
        ];
    }
}
