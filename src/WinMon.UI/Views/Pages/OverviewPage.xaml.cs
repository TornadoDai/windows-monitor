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

    public sealed record CoreItemVm(string Label, string ValueText, double Percent);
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
        OverviewRadar.EnableNeonGlow = glow;
        RingCpu.EnableNeonGlow = glow;
        RingMem.EnableNeonGlow = glow;
        RingGpu.EnableNeonGlow = glow;
        RingNet.EnableNeonGlow = glow;
    }

    public void UpdateSnapshot(CorePerfSnapshot snap, HardwareSnapshot hw)
    {
        var cpuPct = Math.Clamp(snap.CpuTotalPercent, 0, 100);
        TxtCpuValue.Text = $"{cpuPct:F1}%";
        RingCpu.Value = cpuPct;
        RingCpu.CenterText = $"{cpuPct:F0}%";
        var freqText = snap.CpuFrequencyMhz > 0 ? $"{snap.CpuFrequencyMhz / 1000.0:F2} GHz" : "-- GHz";
        TxtCpuSub.Text = hw.CpuPackageTempC > 0 ? $"{freqText} | {hw.CpuPackageTempC:F0}°C" : freqText;

        var memPct = snap.MemTotalBytes > 0 ? Math.Clamp(snap.MemUsedBytes * 100.0 / snap.MemTotalBytes, 0, 100) : 0;
        TxtMemValue.Text = $"{memPct:F1}%";
        RingMem.Value = memPct;
        RingMem.CenterText = $"{memPct:F0}%";
        TxtMemSub.Text = $"{FormatHelper.FormatBytes(snap.MemUsedBytes)} / {FormatHelper.FormatBytes(snap.MemTotalBytes)}";

        var gpuPct = Math.Clamp(snap.Gpu3DPercent, 0, 100);
        TxtGpuValue.Text = $"{gpuPct:F1}%";
        RingGpu.Value = gpuPct;
        RingGpu.CenterText = $"{gpuPct:F0}%";
        var vramText = snap.GpuVramTotalBytes > 0
            ? $"{FormatHelper.FormatBytes(snap.GpuVramUsedBytes)} / {FormatHelper.FormatBytes(snap.GpuVramTotalBytes)}"
            : $"{FormatHelper.FormatBytes(snap.GpuVramUsedBytes)}";
        TxtGpuSub.Text = hw.GpuCoreTempC > 0 ? $"{vramText} | {hw.GpuCoreTempC:F0}°C" : vramText;

        TxtNetDownValue.Text = FormatHelper.FormatSpeed(snap.NetRxBytesPerSec);
        var netMbps = (snap.NetRxBytesPerSec + snap.NetTxBytesPerSec) * 8.0 / 1_000_000.0;
        RingNet.Value = Math.Clamp(netMbps, 0, 100);
        RingNet.CenterText = netMbps >= 100 ? "99+" : $"{netMbps:F0}M";
        TxtNetUpSub.Text = $"↑ {FormatHelper.FormatSpeed(snap.NetTxBytesPerSec)}";

        LegendCpu.Text = $"CPU {cpuPct:F0}%";
        LegendMem.Text = $"内存 {memPct:F0}%";
        LegendGpu.Text = $"GPU {gpuPct:F0}%";

        TxtDiskIo.Text = $"R {FormatHelper.FormatSpeed(snap.DiskReadBytesPerSec)} | W {FormatHelper.FormatSpeed(snap.DiskWriteBytesPerSec)}";

        var vramPct = snap.GpuVramTotalBytes > 0 ? Math.Clamp(snap.GpuVramUsedBytes * 100.0 / snap.GpuVramTotalBytes, 0, 100) : 0;
        var diskScore = Math.Clamp((snap.DiskReadBytesPerSec + snap.DiskWriteBytesPerSec) / (1024.0 * 1024.0) / 50.0 * 100.0, 5, 100);
        var netScore = Math.Clamp(netMbps * 2.0, 5, 100);
        OverviewRadar.Values = [cpuPct, gpuPct, memPct, vramPct, diskScore, netScore];

        PushPoint(_cpuHistory, cpuPct);
        PushPoint(_memHistory, memPct);
        PushPoint(_gpuHistory, gpuPct);
        RedrawSparklines();
    }

    public void UpdateDetails(CoreDetailsDto details)
    {
        var cpuModel = string.IsNullOrWhiteSpace(details.CpuModel) ? "CPU" : details.CpuModel.Trim();
        TxtCpuModel.Text = cpuModel;
        TxtCpuModel.ToolTip = cpuModel;

        var gpuModel = string.IsNullOrWhiteSpace(details.GpuModel) ? "GPU" : details.GpuModel.Trim();
        TxtGpuModel.Text = FormatCompactGpuTitle(gpuModel);
        TxtGpuModel.ToolTip = gpuModel;

        var cores = new List<CoreItemVm>(details.CoreLoads.Length);
        for (var i = 0; i < details.CoreLoads.Length; i++)
        {
            var val = Math.Clamp(details.CoreLoads[i], 0, 100);
            cores.Add(new CoreItemVm($"C{i + 1:D2}", $"{val:F0}%", val));
        }
        CoreLoadsList.ItemsSource = cores;

        var disks = new List<DiskItemVm>(details.Disks.Count);
        foreach (var d in details.Disks)
        {
            var used = d.TotalBytes > d.FreeBytes ? d.TotalBytes - d.FreeBytes : 0;
            var pct = d.TotalBytes > 0 ? (used * 100.0 / d.TotalBytes) : 0;
            var driveTag = string.IsNullOrWhiteSpace(d.Name) ? "?" : d.Name.TrimEnd('\\');
            var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "SSD" : d.VolumeLabel;
            disks.Add(new DiskItemVm(
                driveTag,
                label,
                $"余 {FormatHelper.FormatBytes(d.FreeBytes)} / {FormatHelper.FormatBytes(d.TotalBytes)}",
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

    private static string FormatCompactGpuTitle(string fullName)
    {
        if (fullName.Length <= 26) return fullName;
        var trimmed = fullName;
        if (trimmed.StartsWith("NVIDIA ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[7..].TrimStart();
        else if (trimmed.StartsWith("AMD ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[4..].TrimStart();
        else if (trimmed.StartsWith("Intel(R) ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[9..].TrimStart();
        return string.IsNullOrWhiteSpace(trimmed) ? fullName : trimmed;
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
