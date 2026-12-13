using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.UI.Services;

namespace WinMon.UI.Views.Pages;

public partial class HistoryPage : UserControl
{
    private readonly Func<ModuleId, bool, Task> _onToggleModule;
    private readonly SupervisorClient _client;
    private IReadOnlyList<TelemetryPointDto> _points = [];
    private string _granularity = "1s";

    public HistoryPage(Func<ModuleId, bool, Task> onToggleModule, SupervisorClient client)
    {
        InitializeComponent();
        _onToggleModule = onToggleModule;
        _client = client;
        SizeChanged += (_, _) => RenderChart();
    }

    public void SetModuleEnabled(bool enabled)
    {
        DisabledPanel.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ActivePanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    public async Task RefreshAsync()
    {
        if (ActivePanel.Visibility != Visibility.Visible) return;

        var metric = (CmbMetric.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "cpu.total";
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var lookback = _granularity switch
        {
            "1m" => 86400L,
            "1h" => 86400L * 30,
            _ => 3600L
        };

        var resp = await _client.QueryTelemetryHistoryAsync(new TelemetryHistoryRequest(metric, _granularity, now - lookback, now));
        if (resp is null) return;

        _points = resp.Points;
        if (_points.Count == 0)
        {
            TxtAvg.Text = "--";
            TxtMin.Text = "--";
            TxtMax.Text = "--";
            TxtAxisMax.Text = "--";
            TxtAxisMin.Text = "--";
            TxtStatusMsg.Text = "暂无样本";
        }
        else
        {
            var minVal = _points.Min(p => p.MinValue);
            var maxVal = _points.Max(p => p.MaxValue);
            TxtAvg.Text = $"{_points.Average(p => p.AvgValue):F1}";
            TxtMin.Text = $"{minVal:F1}";
            TxtMax.Text = $"{maxVal:F1}";
            TxtAxisMax.Text = $"{maxVal:F1}";
            TxtAxisMin.Text = $"{minVal:F1}";
            TxtStatusMsg.Text = $"样本数 {_points.Count}";
        }
        RenderChart();
    }

    private void RenderChart()
    {
        var w = ChartHost.ActualWidth;
        var h = ChartHost.ActualHeight;
        if (w <= 10 || h <= 10 || _points.Count == 0)
        {
            HistoryLine.Points = [];
            HistoryArea.Points = [];
            return;
        }

        var min = _points.Min(p => p.AvgValue);
        var max = _points.Max(p => p.AvgValue);
        var span = Math.Max(1.0, max - min);
        var linePts = new PointCollection(_points.Count);
        var areaPts = new PointCollection(_points.Count + 2);
        var baseline = h - 4;
        areaPts.Add(new Point(4, baseline));

        for (var i = 0; i < _points.Count; i++)
        {
            var x = _points.Count > 1 ? (i / (double)(_points.Count - 1)) * (w - 8) + 4 : w / 2.0;
            var norm = (_points[i].AvgValue - min) / span;
            var y = h - norm * (h - 14) - 7;
            var pt = new Point(x, y);
            linePts.Add(pt);
            areaPts.Add(pt);
        }
        areaPts.Add(new Point(w - 4, baseline));
        HistoryLine.Points = linePts;
        HistoryArea.Points = areaPts;
    }

    private async void BtnEnableModule_Click(object sender, RoutedEventArgs e)
    {
        BtnEnableModule.IsEnabled = false;
        try { await _onToggleModule(ModuleId.Telemetry, true); }
        finally { BtnEnableModule.IsEnabled = true; }
    }

    private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) await RefreshAsync();
    }

    private async void Granularity_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string g })
        {
            _granularity = g;
            if (IsLoaded) await RefreshAsync();
        }
    }

    private async void BtnRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void BtnRollup_Click(object sender, RoutedEventArgs e)
    {
        await _client.TriggerTelemetryRollupAsync();
        await RefreshAsync();
        TxtStatusMsg.Text = "已完成分级聚合";
    }

    private async void BtnExportCsv_Click(object sender, RoutedEventArgs e) => await ExportAsync("CSV");
    private async void BtnExportJson_Click(object sender, RoutedEventArgs e) => await ExportAsync("JSON");

    private async Task ExportAsync(string format)
    {
        var ext = format.ToLowerInvariant();
        var dlg = new SaveFileDialog
        {
            FileName = $"winmon_telemetry_{DateTime.Now:yyyyMMdd_HHmm}.{ext}",
            Filter = $"{format} 文件|*.{ext}"
        };
        if (dlg.ShowDialog() != true) return;

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var resp = await _client.ExportTelemetryAsync(new ExportTelemetryRequest(format, dlg.FileName, now - 86400, now));
        TxtStatusMsg.Text = resp is not null ? $"已导出 {resp.RowCount} 条至 {Path.GetFileName(resp.OutputPath)}" : "导出失败";
    }
}
