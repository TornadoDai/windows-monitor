using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.UI.Services;

namespace WinMon.UI.Views;

public partial class FloatingWidgetWindow : Window
{
    private readonly Action<double, double> _onPositionChanged;
    private SurfaceConfig _surfaceConfig;
    private bool _userDismissed;

    public FloatingWidgetWindow(SurfaceConfig config, Action<double, double> onPositionChanged)
    {
        InitializeComponent();
        _surfaceConfig = config;
        _onPositionChanged = onPositionChanged;

        SourceInitialized += (_, _) => ApplyConfig(config);
        Loaded += (_, _) =>
        {
            if (config.WidgetX >= 0 && config.WidgetY >= 0)
            {
                Left = config.WidgetX;
                Top = config.WidgetY;
            }
            else
            {
                var area = SystemParameters.WorkArea;
                Left = area.Right - ActualWidth - 20;
                Top = area.Top + 20;
            }
        };
    }

    public void ApplyConfig(SurfaceConfig config)
    {
        _surfaceConfig = config;
        if (config.ShowFloatingWidget)
        {
            _userDismissed = false;
            RootContainer.Visibility = Visibility.Visible;
        }

        UpdateLockVisual(config.WidgetLocked);
        Win32OverlayHelper.ConfigureOverlayWindow(this, config.WidgetClickThrough);

        var metrics = config.WidgetMetrics ?? ["Cpu", "Memory", "Gpu", "Network"];
        RowCpu.Visibility = metrics.Contains("Cpu") ? Visibility.Visible : Visibility.Collapsed;
        RowMemory.Visibility = metrics.Contains("Memory") ? Visibility.Visible : Visibility.Collapsed;
        RowGpu.Visibility = metrics.Contains("Gpu") ? Visibility.Visible : Visibility.Collapsed;
        RowNetwork.Visibility = metrics.Contains("Network") ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateLockVisual(bool locked)
    {
        LockBadge.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        if (TryFindResource(locked ? "IconLock" : "IconUnlock") is Geometry geom)
        {
            LockBtnIcon.Data = geom;
        }
        BtnToggleLock.ToolTip = locked ? "解锁悬浮窗位置" : "锁定悬浮窗位置";
    }

    public void UpdateTelemetry(CorePerfSnapshot core, HardwareSnapshot hw)
    {
        if (_userDismissed) return;

        TxtCpuLoad.Text = $"{core.CpuTotalPercent:F1}%";
        BarCpu.Value = Math.Clamp(core.CpuTotalPercent, 0, 100);
        TxtCpuTemp.Text = hw.CpuPackageTempC > 0 ? $"{hw.CpuPackageTempC:F0} °C" : "-- °C";

        var memPct = core.MemTotalBytes > 0 ? (core.MemUsedBytes * 100.0 / core.MemTotalBytes) : 0;
        TxtMemPercent.Text = $"{memPct:F0}%";
        BarMem.Value = Math.Clamp(memPct, 0, 100);
        TxtMemUsed.Text = FormatHelper.FormatBytes(core.MemUsedBytes);

        TxtGpuLoad.Text = $"{core.Gpu3DPercent:F1}%";
        BarGpu.Value = Math.Clamp(core.Gpu3DPercent, 0, 100);
        TxtGpuTemp.Text = hw.GpuCoreTempC > 0 ? $"{hw.GpuCoreTempC:F0} °C" : "-- °C";

        TxtNetRx.Text = $"↓ {FormatHelper.FormatSpeed(core.NetRxBytesPerSec)}";
        TxtNetTx.Text = $"↑ {FormatHelper.FormatSpeed(core.NetTxBytesPerSec)}";
    }

    private void BtnToggleLock_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _surfaceConfig.WidgetLocked = !_surfaceConfig.WidgetLocked;
        UpdateLockVisual(_surfaceConfig.WidgetLocked);
        _onPositionChanged(Left, Top);
    }

    private void BtnCloseWidget_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _userDismissed = true;
        _surfaceConfig.ShowFloatingWidget = false;
        RootContainer.Visibility = Visibility.Collapsed;
        _onPositionChanged(Left, Top);
    }

    private static bool IsClickOnButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button) return true;
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsClickOnButton(e.OriginalSource as DependencyObject))
            return;

        if (_surfaceConfig.WidgetLocked || _surfaceConfig.WidgetClickThrough)
            return;

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
            SnapToScreenEdges();
            _onPositionChanged(Left, Top);
        }
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (IsClickOnButton(e.OriginalSource as DependencyObject))
            return;

        if (!_surfaceConfig.WidgetLocked)
        {
            SnapToScreenEdges();
            _onPositionChanged(Left, Top);
        }
    }

    private void SnapToScreenEdges()
    {
        const double snapMargin = 16.0;
        var area = SystemParameters.WorkArea;
        if (Math.Abs(Left - area.Left) <= snapMargin)
            Left = area.Left + 8;
        else if (Math.Abs((Left + ActualWidth) - area.Right) <= snapMargin)
            Left = area.Right - ActualWidth - 8;

        if (Math.Abs(Top - area.Top) <= snapMargin)
            Top = area.Top + 8;
        else if (Math.Abs((Top + ActualHeight) - area.Bottom) <= snapMargin)
            Top = area.Bottom - ActualHeight - 8;
    }
}
