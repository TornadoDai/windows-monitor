using System.Windows;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.UI.Services;

namespace WinMon.UI.Views;

public partial class GameHudWindow : Window
{
    private SurfaceConfig _config;

    public GameHudWindow(SurfaceConfig config)
    {
        InitializeComponent();
        _config = config;
        SourceInitialized += (_, _) =>
        {
            Win32OverlayHelper.ConfigureOverlayWindow(this, clickThrough: true);
            PositionCorner();
        };
        Loaded += (_, _) => PositionCorner();
    }

    public void ApplyConfig(SurfaceConfig config)
    {
        _config = config;
        PositionCorner();
    }

    public void UpdateTelemetry(CorePerfSnapshot core, HardwareSnapshot hw)
    {
        TxtCpu.Text = $"{core.CpuTotalPercent:F0}%";
        TxtCpuTemp.Text = hw.CpuPackageTempC > 0 ? $"{hw.CpuPackageTempC:F0}°C" : "--°C";
        TxtGpu.Text = $"{core.Gpu3DPercent:F0}%";
        TxtGpuTemp.Text = hw.GpuCoreTempC > 0 ? $"{hw.GpuCoreTempC:F0}°C" : "--°C";
        var memPct = core.MemTotalBytes > 0 ? (core.MemUsedBytes * 100.0 / core.MemTotalBytes) : 0;
        TxtMem.Text = $"{memPct:F0}%";
        TxtNet.Text = $"↓ {FormatHelper.FormatSpeed(core.NetRxBytesPerSec)}";
    }

    private void PositionCorner()
    {
        var bounds = SystemParameters.PrimaryScreenWidth > 0
            ? new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight)
            : SystemParameters.WorkArea;
        var w = ActualWidth > 0 ? ActualWidth : 340;
        var h = ActualHeight > 0 ? ActualHeight : 30;
        const double pad = 16.0;

        switch (_config.HudCorner)
        {
            case "TopLeft":
                Left = bounds.Left + pad;
                Top = bounds.Top + pad;
                break;
            case "BottomLeft":
                Left = bounds.Left + pad;
                Top = bounds.Bottom - h - pad - 48;
                break;
            case "BottomRight":
                Left = bounds.Right - w - pad;
                Top = bounds.Bottom - h - pad - 48;
                break;
            default:
                Left = bounds.Right - w - pad;
                Top = bounds.Top + pad;
                break;
        }
    }
}
