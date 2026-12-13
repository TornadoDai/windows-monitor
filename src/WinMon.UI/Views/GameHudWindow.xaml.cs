using System.Windows;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.UI.Services;

namespace WinMon.UI.Views;

public partial class GameHudWindow : Window
{
    private SurfaceConfig _config;
    private readonly bool _autoPosition;

    public GameHudWindow(SurfaceConfig config, bool autoPosition = true)
    {
        InitializeComponent();
        _config = config;
        _autoPosition = autoPosition;
        SourceInitialized += (_, _) =>
        {
            Win32OverlayHelper.ConfigureOverlayWindow(this, clickThrough: true);
            Win32OverlayHelper.ApplyWindowCornerPreference(this, ThemeManager.CurrentSkin == SkinId.CyberCockpit);
            PositionWindow();
        };
        Loaded += (_, _) => PositionWindow();
        SizeChanged += (_, _) => PositionWindow();
    }

    public void ApplyConfig(SurfaceConfig config)
    {
        _config = config;
        PositionWindow();
    }

    public void UpdateTelemetry(CorePerfSnapshot core, HardwareSnapshot hw)
    {
        TxtCpu.Text = $"{core.CpuTotalPercent:F0}%";
        TxtCpuTemp.Text = hw.CpuPackageTempC > 0 ? $"{hw.CpuPackageTempC:F0}°C" : "--°C";

        if (core.CpuFrequencyMhz > 0)
        {
            TxtCpuFreq.Text = $"{core.CpuFrequencyMhz / 1000.0:F2}G";
            TxtCpuFreq.Visibility = Visibility.Visible;
        }
        else
        {
            TxtCpuFreq.Visibility = Visibility.Collapsed;
        }

        TxtGpu.Text = $"{core.Gpu3DPercent:F0}%";
        TxtGpuTemp.Text = hw.GpuCoreTempC > 0 ? $"{hw.GpuCoreTempC:F0}°C" : "--°C";

        if (hw.GpuPowerW > 1)
        {
            TxtGpuPower.Text = $"{hw.GpuPowerW:F0}W";
            TxtGpuPower.Visibility = Visibility.Visible;
        }
        else
        {
            TxtGpuPower.Visibility = Visibility.Collapsed;
        }

        var memPct = core.MemTotalBytes > 0 ? Math.Clamp(core.MemUsedBytes * 100.0 / core.MemTotalBytes, 0, 100) : 0;
        TxtMem.Text = $"{memPct:F0}%";

        var fanRpm = hw.PrimaryFanRpm > 0 ? hw.PrimaryFanRpm : hw.GpuFanRpm;
        if (fanRpm > 0)
        {
            TxtFan.Text = $"{fanRpm:F0} RPM";
            PanelFan.Visibility = Visibility.Visible;
        }
        else
        {
            PanelFan.Visibility = Visibility.Collapsed;
        }

        if (_autoPosition && IsVisible)
        {
            PositionWindow();
        }
    }

    public void PositionWindow()
    {
        if (!_autoPosition) return;

        var bounds = Win32OverlayHelper.GetForegroundMonitorBounds(this);
        var w = ActualWidth > 0 ? ActualWidth : (DesiredSize.Width > 0 ? DesiredSize.Width : 380);
        var h = ActualHeight > 0 ? ActualHeight : (DesiredSize.Height > 0 ? DesiredSize.Height : 34);
        const double pad = 16.0;
        const double bottomOffset = 48.0;

        double targetLeft;
        double targetTop;

        switch (_config.HudCorner)
        {
            case "TopLeft":
                targetLeft = bounds.Left + pad;
                targetTop = bounds.Top + pad;
                break;
            case "BottomLeft":
                targetLeft = bounds.Left + pad;
                targetTop = bounds.Bottom - h - pad - bottomOffset;
                break;
            case "BottomRight":
                targetLeft = bounds.Right - w - pad;
                targetTop = bounds.Bottom - h - pad - bottomOffset;
                break;
            default:
                targetLeft = bounds.Right - w - pad;
                targetTop = bounds.Top + pad;
                break;
        }

        if (double.IsNaN(Left) || Math.Abs(Left - targetLeft) >= 0.5)
        {
            Left = targetLeft;
        }
        if (double.IsNaN(Top) || Math.Abs(Top - targetTop) >= 0.5)
        {
            Top = targetTop;
        }
    }
}
