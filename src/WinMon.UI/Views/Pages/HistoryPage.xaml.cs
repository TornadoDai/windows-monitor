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
            TxtStatusMsg.Text = "暂无样本";
        }
        else
        {
            var minVal = _points.Min(p => p.MinValue);
            var maxVal = _points.Max(p => p.MaxValue);
            TxtAvg.Text = $"{_points.Average(p => p.AvgValue):F1}";
            TxtMin.Text = $"{minVal:F1}";
            TxtMax.Text = $"{maxVal:F1}";
            TxtStatusMsg.Text = $"样本数 {_points.Count}";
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

        var metric = (CmbMetric.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "cpu.total";
        var unit = metric.Contains("temp", StringComparison.OrdinalIgnoreCase) ? "°C"
            : metric.Contains("bps", StringComparison.OrdinalIgnoreCase) ? "B/s"
            : "%";
        HistoryChart.YAxisUnit = unit;
        HistoryChart.AutoScaleY = true;

        var firstTime = DateTimeOffset.FromUnixTimeSeconds(_points[0].TimestampUtcSec).ToLocalTime();
        var midTime = DateTimeOffset.FromUnixTimeSeconds(_points[_points.Count / 2].TimestampUtcSec).ToLocalTime();
        var lastTime = DateTimeOffset.FromUnixTimeSeconds(_points[^1].TimestampUtcSec).ToLocalTime();
        var fmt = _granularity == "1h" ? "MM-dd HH:mm" : "HH:mm:ss";
        HistoryChart.XAxisLabels = [firstTime.ToString(fmt), midTime.ToString(fmt), lastTime.ToString(fmt)];

        var stroke = TryFindResource("BrushAccent9") as Brush ?? Brushes.DeepSkyBlue;
        var fill = TryFindResource("BrushChartCpuArea") as Brush ?? Brushes.Transparent;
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
