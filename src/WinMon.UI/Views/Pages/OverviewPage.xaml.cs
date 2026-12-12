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
        var freqText = snap.CpuFrequencyMhz > 0 ? $"{snap.CpuFrequencyMhz:F0} MHz" : "-- MHz";
        TxtCpuSub.Text = hw.CpuPackageTempC > 0 ? $"{freqText} | {hw.CpuPackageTempC:F0} °C" : freqText;

        var memPct = snap.MemTotalBytes > 0 ? (snap.MemUsedBytes * 100.0 / snap.MemTotalBytes) : 0;
        TxtMemValue.Text = $"{memPct:F1}%";
        TxtMemSub.Text = $"{FormatHelper.FormatBytes(snap.MemUsedBytes)} / {FormatHelper.FormatBytes(snap.MemTotalBytes)}";

        TxtGpuValue.Text = $"{snap.Gpu3DPercent:F1}%";
        var vramText = snap.GpuVramTotalBytes > 0
            ? $"VRAM {FormatHelper.FormatBytes(snap.GpuVramUsedBytes)} / {FormatHelper.FormatBytes(snap.GpuVramTotalBytes)}"
            : $"VRAM {FormatHelper.FormatBytes(snap.GpuVramUsedBytes)}";
        TxtGpuSub.Text = hw.GpuCoreTempC > 0 ? $"{vramText} | {hw.GpuCoreTempC:F0} °C" : vramText;

        TxtNetDownValue.Text = FormatHelper.FormatSpeed(snap.NetRxBytesPerSec);
        TxtNetUpSub.Text = $"上传 {FormatHelper.FormatSpeed(snap.NetTxBytesPerSec)}";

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
            cores.Add(new CoreItemVm($"C{i}", $"{val:F0}%", val));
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

        LineCpu.Points = BuildPoints(_cpuHistory, w, h);
        LineMem.Points = BuildPoints(_memHistory, w, h);
        LineGpu.Points = BuildPoints(_gpuHistory, w, h);
    }

    private static PointCollection BuildPoints(List<double> values, double width, double height)
    {
        var pts = new PointCollection(values.Count);
        if (values.Count == 0) return pts;

        var step = values.Count > 1 ? width / (MaxHistoryPoints - 1) : 0;
        var startX = width - (values.Count - 1) * step;

        for (var i = 0; i < values.Count; i++)
        {
            var x = startX + i * step;
            var y = height - (values[i] / 100.0) * (height - 8) - 4;
            pts.Add(new Point(x, y));
        }
        return pts;
    }
}
