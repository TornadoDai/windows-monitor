using System.Windows;
using System.Windows.Media;
using WinMon.Contracts.Ipc;
using WinMon.UI.Services;

namespace WinMon.UI.Views;

public partial class TaskbarStripWindow : Window
{
    private int _offsetXDip;
    private bool? _lastLightTaskbar;

    public TaskbarStripWindow(int offsetXDip, bool autoDock = true)
    {
        InitializeComponent();
        _offsetXDip = offsetXDip;
        ApplyTaskbarPalette();
        SourceInitialized += (_, _) =>
        {
            Win32OverlayHelper.ConfigureOverlayWindow(this, clickThrough: true);
            ApplyTaskbarPalette();
            if (autoDock) SyncPosition();
        };
    }

    public void ApplyTaskbarPalette()
    {
        var isLight = Win32OverlayHelper.IsSystemTaskbarLight();
        if (_lastLightTaskbar == isLight) return;
        _lastLightTaskbar = isLight;

        var prefix = isLight ? "BrushTaskbarLight" : "BrushTaskbarDark";
        var primary = Application.Current.TryFindResource($"{prefix}Primary") as Brush ?? Brushes.White;
        var muted = Application.Current.TryFindResource($"{prefix}Muted") as Brush ?? Brushes.Silver;
        var accent = Application.Current.TryFindResource($"{prefix}Accent") as Brush ?? Brushes.DeepSkyBlue;
        var success = Application.Current.TryFindResource($"{prefix}Success") as Brush ?? Brushes.LimeGreen;

        TxtUpArrow.Foreground = muted;
        TxtUp.Foreground = muted;
        TxtDownArrow.Foreground = accent;
        TxtDown.Foreground = primary;
        LblCpu.Foreground = muted;
        TxtCpu.Foreground = accent;
        LblMem.Foreground = muted;
        TxtMem.Foreground = success;
    }

    public void UpdateOffset(int offsetXDip)
    {
        _offsetXDip = offsetXDip;
        SyncPosition();
    }

    public void SyncPosition()
    {
        ApplyTaskbarPalette();

        if (Win32OverlayHelper.IsFullscreenAppActive())
        {
            if (Visibility == Visibility.Visible)
                Visibility = Visibility.Hidden;
            return;
        }

        if (Win32OverlayHelper.TryGetTaskbarDockRect(Width, Height, _offsetXDip, out var rect))
        {
            Left = rect.Left;
            Top = rect.Top;
            if (Visibility != Visibility.Visible)
                Visibility = Visibility.Visible;
        }
        else if (Visibility == Visibility.Visible)
        {
            Visibility = Visibility.Hidden;
        }
    }

    public void UpdateTelemetry(CorePerfSnapshot core)
    {
        TxtCpu.Text = $"{core.CpuTotalPercent:F0}%";
        var memPct = core.MemTotalBytes > 0 ? (core.MemUsedBytes * 100.0 / core.MemTotalBytes) : 0;
        TxtMem.Text = $"{memPct:F0}%";
        TxtDown.Text = FormatHelper.FormatSpeed(core.NetRxBytesPerSec);
        TxtUp.Text = FormatHelper.FormatSpeed(core.NetTxBytesPerSec);
    }
}
