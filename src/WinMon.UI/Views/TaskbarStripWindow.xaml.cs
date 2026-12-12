using System.Windows;
using WinMon.Contracts.Ipc;
using WinMon.UI.Services;

namespace WinMon.UI.Views;

public partial class TaskbarStripWindow : Window
{
    private int _offsetXDip;

    public TaskbarStripWindow(int offsetXDip)
    {
        InitializeComponent();
        _offsetXDip = offsetXDip;
        SourceInitialized += (_, _) =>
        {
            Win32OverlayHelper.ConfigureOverlayWindow(this, clickThrough: true);
            SyncPosition();
        };
    }

    public void UpdateOffset(int offsetXDip)
    {
        _offsetXDip = offsetXDip;
        SyncPosition();
    }

    public void SyncPosition()
    {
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
        TxtDown.Text = $"↓ {FormatHelper.FormatSpeed(core.NetRxBytesPerSec)}";
        TxtUp.Text = $"↑ {FormatHelper.FormatSpeed(core.NetTxBytesPerSec)}";
    }
}
