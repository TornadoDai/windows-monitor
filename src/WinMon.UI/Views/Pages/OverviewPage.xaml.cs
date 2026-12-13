using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinMon.Contracts.Ipc;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class OverviewPage : UserControl
{
    private const int MaxHistoryPoints = 90;
    private readonly List<double> _cpuHistory = new(MaxHistoryPoints);
    private readonly List<double> _memHistory = new(MaxHistoryPoints);
    private readonly List<double> _gpuHistory = new(MaxHistoryPoints);

    public sealed record CoreItemVm(string Label, string ValueText, double Percent);
    public sealed record DiskItemVm(string Title, string CapacityText, double UsedPercent);
    public sealed record AdapterItemVm(string Name, string RateText);

    public OverviewPage()
    {
        InitializeComponent();
        SizeChanged += (_, _) => RedrawSparklines();
    }

    public void UpdateSnapshot(CorePerfSnapshot snap, HardwareSnapshot hw)
    {
        TxtCpuValue.Text = $"{snap.CpuTotalPercent:F1}%";
        BarCpu.Value = Math.Clamp(snap.CpuTotalPercent, 0, 100);
        var freqText = snap.CpuFrequencyMhz > 0 ? $"{snap.CpuFrequencyMhz:F0} MHz" : "-- MHz";
        TxtCpuSub.Text = hw.CpuPackageTempC > 0 ? $"{freqText} | {hw.CpuPackageTempC:F0} °C" : freqText;

        var memPct = snap.MemTotalBytes > 0 ? (snap.MemUsedBytes * 100.0 / snap.MemTotalBytes) : 0;
        TxtMemValue.Text = $"{memPct:F1}%";
        BarMem.Value = Math.Clamp(memPct, 0, 100);
        TxtMemSub.Text = $"{FormatHelper.FormatBytes(snap.MemUsedBytes)} / {FormatHelper.FormatBytes(snap.MemTotalBytes)}";

        TxtGpuValue.Text = $"{snap.Gpu3DPercent:F1}%";
        BarGpu.Value = Math.Clamp(snap.Gpu3DPercent, 0, 100);
        var vramText = snap.GpuVramTotalBytes > 0
            ? $"显存 {FormatHelper.FormatBytes(snap.GpuVramUsedBytes)} / {FormatHelper.FormatBytes(snap.GpuVramTotalBytes)}"
            : $"显存 {FormatHelper.FormatBytes(snap.GpuVramUsedBytes)}";
        TxtGpuSub.Text = hw.GpuCoreTempC > 0 ? $"{vramText} | {hw.GpuCoreTempC:F0} °C" : vramText;

        TxtNetDownValue.Text = FormatHelper.FormatSpeed(snap.NetRxBytesPerSec);
        var netMbps = (snap.NetRxBytesPerSec + snap.NetTxBytesPerSec) * 8.0 / 1_000_000.0;
        BarNet.Value = Math.Clamp(netMbps, 0, 100);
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

        var cores = new List<CoreItemVm>(details.CoreLoads.Length);
        for (var i = 0; i < details.CoreLoads.Length; i++)
        {
            var val = details.CoreLoads[i];
            cores.Add(new CoreItemVm($"核心 {i}", $"{val:F0}%", val));
        }
        CoreLoadsList.ItemsSource = cores;

        var disks = new List<DiskItemVm>(details.Disks.Count);
        foreach (var d in details.Disks)
        {
            var used = d.TotalBytes > d.FreeBytes ? d.TotalBytes - d.FreeBytes : 0;
            var pct = d.TotalBytes > 0 ? (used * 100.0 / d.TotalBytes) : 0;
            disks.Add(new DiskItemVm(
                $"{d.Name} {d.VolumeLabel}",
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

    private static void PushPoint(List<double> list, double value)
    {
        if (list.Count >= MaxHistoryPoints)
            list.RemoveAt(0);
        list.Add(Math.Clamp(value, 0, 100));
    }

    private void RedrawSparklines()
    {
        var w = ChartHost.ActualWidth;
        var h = ChartHost.ActualHeight;
        if (w <= 10 || h <= 10) return;

        BuildSeries(_cpuHistory, w, h, out var cpuLine, out var cpuArea);
        BuildSeries(_memHistory, w, h, out var memLine, out var memArea);
        BuildSeries(_gpuHistory, w, h, out var gpuLine, out var gpuArea);

        LineCpu.Points = cpuLine;
        AreaCpu.Points = cpuArea;
        LineMem.Points = memLine;
        AreaMem.Points = memArea;
        LineGpu.Points = gpuLine;
        AreaGpu.Points = gpuArea;
    }

    private static void BuildSeries(
        List<double> values,
        double width,
        double height,
        out PointCollection linePts,
        out PointCollection areaPts)
    {
        linePts = new PointCollection(values.Count);
        areaPts = new PointCollection(values.Count + 2);
        if (values.Count == 0) return;

        var step = values.Count > 1 ? width / (MaxHistoryPoints - 1) : 0;
        var startX = width - (values.Count - 1) * step;
        var baselineY = height - 2;

        areaPts.Add(new Point(startX, baselineY));
        for (var i = 0; i < values.Count; i++)
        {
            var x = startX + i * step;
            var y = height - (values[i] / 100.0) * (height - 8) - 4;
            var pt = new Point(x, y);
            linePts.Add(pt);
            areaPts.Add(pt);
        }
        areaPts.Add(new Point(width, baselineY));
    }
}
