using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.UI.Controls;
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
        Loaded += (_, _) =>
        {
            ThemeManager.SkinChanged += OnSkinChanged;
            RenderChart();
        };
        Unloaded += (_, _) => ThemeManager.SkinChanged -= OnSkinChanged;
    }

    private void OnSkinChanged(SkinId _)
    {
        if (Dispatcher.CheckAccess()) RenderChart();
        else Dispatcher.InvokeAsync(RenderChart);
    }

    public void SetModuleEnabled(bool enabled)
    {
        DisabledPanel.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ActivePanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private string GetSelectedMetricKey()
    {
        if (CmbMetric.SelectedItem is ComboBoxItem item)
        {
            return item.Tag?.ToString() ?? item.Content?.ToString() ?? "cpu.total";
        }
        return "cpu.total";
    }

    private static string GetMetricUnit(string metric)
        => metric.Contains("temp", StringComparison.OrdinalIgnoreCase) ? "°C"
        : metric.Contains("bps", StringComparison.OrdinalIgnoreCase) ? " B/s"
        : "%";

    public async Task RefreshAsync()
    {
        if (ActivePanel.Visibility != Visibility.Visible) return;

        var metric = GetSelectedMetricKey();
        var unit = GetMetricUnit(metric);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var (lookback, windowLabel) = _granularity switch
        {
            "1m" => (86400L, "过去 24 小时均值"),
            "1h" => (86400L * 30, "过去 30 天均值"),
            _ => (3600L, "过去 1 小时均值")
        };
        TxtAvgSub.Text = windowLabel;

        var resp = await _client.QueryTelemetryHistoryAsync(new TelemetryHistoryRequest(metric, _granularity, now - lookback, now));
        if (resp is null) return;

        _points = resp.Points;
        if (_points.Count == 0)
        {
            TxtAvg.Text = "--";
            TxtMin.Text = "--";
            TxtMax.Text = "--";
            TxtStatusMsg.Text = "暂无样本";
        }
        else
        {
            var minVal = _points.Min(p => p.MinValue);
            var maxVal = _points.Max(p => p.MaxValue);
            TxtAvg.Text = $"{_points.Average(p => p.AvgValue):F1}{unit}";
            TxtMin.Text = $"{minVal:F1}{unit}";
            TxtMax.Text = $"{maxVal:F1}{unit}";
            TxtStatusMsg.Text = $"样本数 {_points.Count} | {_granularity}";
        }
        RenderChart();
    }

    private void RenderChart()
    {
        HistoryChart.EnableNeonGlow = TryFindResource("ChartEnableNeonGlow") is true;
        if (_points.Count < 2)
        {
            HistoryChart.Series = [];
            HistoryChart.XAxisLabels = [];
            return;
        }

        var metric = GetSelectedMetricKey();
        var unit = GetMetricUnit(metric).Trim();
        HistoryChart.YAxisUnit = unit;
        HistoryChart.AutoScaleY = true;

        var firstTime = DateTimeOffset.FromUnixTimeSeconds(_points[0].TimestampUtcSec).ToLocalTime();
        var midTime = DateTimeOffset.FromUnixTimeSeconds(_points[_points.Count / 2].TimestampUtcSec).ToLocalTime();
        var lastTime = DateTimeOffset.FromUnixTimeSeconds(_points[^1].TimestampUtcSec).ToLocalTime();
        var fmt = _granularity == "1h" ? "MM-dd HH:mm" : "HH:mm:ss";
        HistoryChart.XAxisLabels = [firstTime.ToString(fmt), midTime.ToString(fmt), lastTime.ToString(fmt)];

        var strokeKey = metric.Contains("temp", StringComparison.OrdinalIgnoreCase) ? "BrushWarning9"
            : metric.Contains("mem", StringComparison.OrdinalIgnoreCase) ? "BrushSuccess9"
            : metric.Contains("gpu", StringComparison.OrdinalIgnoreCase) ? "BrushSecondary9"
            : "BrushAccent9";
        var fillKey = metric.Contains("temp", StringComparison.OrdinalIgnoreCase) ? "BrushThermalArea"
            : metric.Contains("mem", StringComparison.OrdinalIgnoreCase) ? "BrushChartMemArea"
            : metric.Contains("gpu", StringComparison.OrdinalIgnoreCase) ? "BrushChartGpuArea"
            : "BrushChartCpuArea";

        var stroke = TryFindResource(strokeKey) as Brush ?? Brushes.DeepSkyBlue;
        var fill = TryFindResource(fillKey) as Brush ?? Brushes.Transparent;
        HistoryChart.Series =
        [
            new ChartSeries
            {
                Name = metric,
                Unit = unit,
                Values = _points.Select(p => (double)p.AvgValue).ToList(),
                Stroke = stroke,
                Fill = fill
            }
        ];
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
