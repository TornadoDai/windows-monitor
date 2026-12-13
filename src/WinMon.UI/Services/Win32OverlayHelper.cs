using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace WinMon.UI.Services;

public sealed record MonitorInfo(
    IntPtr MonitorHandle,
    bool IsPrimary,
    Rect BoundsPx,
    Rect WorkAreaPx,
    Rect BoundsDip,
    Rect WorkAreaDip,
    uint DpiX,
    uint DpiY)
{
    public double ScaleX => DpiX > 0 ? DpiX / 96.0 : 1.0;
    public double ScaleY => DpiY > 0 ? DpiY / 96.0 : 1.0;
}

public static class Win32OverlayHelper
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    private const uint ABM_GETSTATE = 0x00000004;
    private const uint ABS_AUTOHIDE = 0x0000001;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string? className, string? windowTitle);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private const uint MONITOR_DEFAULTTOPRIMARY = 0x00000001;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const uint MONITORINFOF_PRIMARY = 0x00000001;
    private const int MDT_EFFECTIVE_DPI = 0;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    public sealed record MonitorBoundsInfo(int Index, bool IsPrimary, Rect BoundsDip, int LeftPx, int TopPx, int WidthPx, int HeightPx);

    private static bool TryGetMonitorDpi(IntPtr hMonitor, IntPtr fallbackHwnd, out uint dpiX, out uint dpiY)
    {
        dpiX = 0;
        dpiY = 0;

        try
        {
            if (hMonitor != IntPtr.Zero &&
                GetDpiForMonitor(hMonitor, MDT_EFFECTIVE_DPI, out var dx, out var dy) == 0 &&
                dx >= 96 && dy >= 96)
            {
                dpiX = dx;
                dpiY = dy;
                return true;
            }
        }
        catch
        {
            // Fall through when shcore.dll is unavailable
        }

        try
        {
            if (fallbackHwnd != IntPtr.Zero)
            {
                var winDpi = GetDpiForWindow(fallbackHwnd);
                if (winDpi >= 96)
                {
                    dpiX = winDpi;
                    dpiY = winDpi;
                    return true;
                }
            }
        }
        catch
        {
            // Fall through to caller Visual DPI or 96 DPI default
        }

        return false;
    }

    public static MonitorInfo? GetForegroundMonitorInfo()
    {
        var hwnd = GetForegroundWindow();
        var hMonitor = hwnd != IntPtr.Zero
            ? MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST)
            : MonitorFromWindow(IntPtr.Zero, MONITOR_DEFAULTTOPRIMARY);

        if (hMonitor == IntPtr.Zero)
        {
            hMonitor = MonitorFromWindow(IntPtr.Zero, MONITOR_DEFAULTTOPRIMARY);
        }
        if (hMonitor == IntPtr.Zero) return null;

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(hMonitor, ref mi))
            return null;

        var widthPx = Math.Max(0, mi.rcMonitor.Right - mi.rcMonitor.Left);
        var heightPx = Math.Max(0, mi.rcMonitor.Bottom - mi.rcMonitor.Top);
        if (widthPx == 0 || heightPx == 0)
            return null;

        var workWidthPx = Math.Max(0, mi.rcWork.Right - mi.rcWork.Left);
        var workHeightPx = Math.Max(0, mi.rcWork.Bottom - mi.rcWork.Top);

        if (!TryGetMonitorDpi(hMonitor, hwnd, out var dpiX, out var dpiY))
        {
            dpiX = 96;
            dpiY = 96;
        }

        var scaleX = dpiX / 96.0;
        var scaleY = dpiY / 96.0;

        var boundsPx = new Rect(mi.rcMonitor.Left, mi.rcMonitor.Top, widthPx, heightPx);
        var workPx = new Rect(mi.rcWork.Left, mi.rcWork.Top, workWidthPx, workHeightPx);
        var boundsDip = new Rect(
            boundsPx.Left / scaleX,
            boundsPx.Top / scaleY,
            boundsPx.Width / scaleX,
            boundsPx.Height / scaleY);
        var workDip = new Rect(
            workPx.Left / scaleX,
            workPx.Top / scaleY,
            workPx.Width / scaleX,
            workPx.Height / scaleY);

        var isPrimary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0;
        return new MonitorInfo(hMonitor, isPrimary, boundsPx, workPx, boundsDip, workDip, dpiX, dpiY);
    }

    public static Rect GetForegroundMonitorBounds(Visual? dpiVisual = null)
    {
        var hwnd = GetForegroundWindow();
        var hMonitor = hwnd != IntPtr.Zero
            ? MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST)
            : MonitorFromWindow(IntPtr.Zero, MONITOR_DEFAULTTOPRIMARY);

        if (hMonitor == IntPtr.Zero)
        {
            hMonitor = MonitorFromWindow(IntPtr.Zero, MONITOR_DEFAULTTOPRIMARY);
        }

        if (hMonitor != IntPtr.Zero)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(hMonitor, ref mi))
            {
                var widthPx = Math.Max(0, mi.rcMonitor.Right - mi.rcMonitor.Left);
                var heightPx = Math.Max(0, mi.rcMonitor.Bottom - mi.rcMonitor.Top);
                if (widthPx > 0 && heightPx > 0)
                {
                    double scaleX = 1.0;
                    double scaleY = 1.0;

                    if (TryGetMonitorDpi(hMonitor, hwnd, out var dpiX, out var dpiY))
                    {
                        scaleX = dpiX / 96.0;
                        scaleY = dpiY / 96.0;
                    }
                    else if (dpiVisual is not null)
                    {
                        try
                        {
                            var visualDpi = VisualTreeHelper.GetDpi(dpiVisual);
                            if (visualDpi.DpiScaleX > 0) scaleX = visualDpi.DpiScaleX;
                            if (visualDpi.DpiScaleY > 0) scaleY = visualDpi.DpiScaleY;
                        }
                        catch
                        {
                            scaleX = 1.0;
                            scaleY = 1.0;
                        }
                    }

                    return new Rect(
                        mi.rcMonitor.Left / scaleX,
                        mi.rcMonitor.Top / scaleY,
                        widthPx / scaleX,
                        heightPx / scaleY);
                }
            }
        }

        return SystemParameters.PrimaryScreenWidth > 0 && SystemParameters.PrimaryScreenHeight > 0
            ? new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight)
            : SystemParameters.WorkArea;
    }

    public static void MoveWindowToMonitor(Window window, MonitorBoundsInfo monitor)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero && monitor.WidthPx > 0 && monitor.HeightPx > 0)
        {
            const uint SwpNoZOrder = 0x0004;
            SetWindowPos(hwnd, IntPtr.Zero, monitor.LeftPx, monitor.TopPx, monitor.WidthPx, monitor.HeightPx, SwpNoZOrder);
        }
        else
        {
            window.Left = monitor.BoundsDip.Left;
            window.Top = monitor.BoundsDip.Top;
            window.Width = monitor.BoundsDip.Width;
            window.Height = monitor.BoundsDip.Height;
        }
    }

    public static List<MonitorBoundsInfo> GetMonitors()
    {
        var list = new List<MonitorBoundsInfo>();
        var idx = 0;

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMon, ref mi))
            {
                uint dpiX = 96;
                try
                {
                    if (GetDpiForMonitor(hMon, 0, out var dx, out _) == 0 && dx >= 96)
                    {
                        dpiX = dx;
                    }
                }
                catch
                {
                    dpiX = 96;
                }

                var scale = dpiX / 96.0;
                var wPx = mi.rcMonitor.Right - mi.rcMonitor.Left;
                var hPx = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                var bounds = new Rect(
                    mi.rcMonitor.Left / scale,
                    mi.rcMonitor.Top / scale,
                    wPx / scale,
                    hPx / scale);
                var isPrimary = (mi.dwFlags & 1) != 0;
                list.Add(new MonitorBoundsInfo(idx++, isPrimary, bounds, mi.rcMonitor.Left, mi.rcMonitor.Top, wPx, hPx));
            }
            return true;
        }, IntPtr.Zero);

        if (list.Count == 0)
        {
            var pw = (int)SystemParameters.PrimaryScreenWidth;
            var ph = (int)SystemParameters.PrimaryScreenHeight;
            list.Add(new MonitorBoundsInfo(0, true, new Rect(0, 0, pw, ph), 0, 0, pw, ph));
        }

        return list;
    }

    public static void ApplyWindowCornerPreference(Window window, bool sharpCorners)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        // DWMWA_WINDOW_CORNER_PREFERENCE = 33; DWMWCP_DONOTROUND = 1, DWMWCP_ROUND = 2
        const int DwmwaWindowCornerPreference = 33;
        var preference = sharpCorners ? 1 : 2;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));
    }

    public static bool IsSystemTaskbarLight()
    {
        try
        {
            var val = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "SystemUsesLightTheme",
                0);
            return val is not null && Convert.ToInt32(val) == 1;
        }
        catch
        {
            return false;
        }
    }

    public static void ConfigureOverlayWindow(Window window, bool clickThrough)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var style = GetWindowLong(hwnd, GWL_EXSTYLE);
        style |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        if (clickThrough)
            style |= WS_EX_TRANSPARENT;
        else
            style &= ~WS_EX_TRANSPARENT;

        SetWindowLong(hwnd, GWL_EXSTYLE, style);
    }

    public static bool IsFullscreenAppActive()
    {
        if (SHQueryUserNotificationState(out var state) == 0)
        {
            // 2 = QUNS_BUSY (fullscreen), 3 = QUNS_RUNNING_D3D_FULL_SCREEN, 4 = QUNS_PRESENTATION_MODE
            if (state is 2 or 3 or 4)
                return true;
        }
        return false;
    }

    public static bool TryGetTaskbarDockRect(double stripWidthDip, double stripHeightDip, int offsetXDip, out Rect dockDip)
    {
        dockDip = Rect.Empty;
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar))
            return false;

        var appBar = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = taskbar };
        var abState = (uint)SHAppBarMessage(ABM_GETSTATE, ref appBar).ToInt64();
        if ((abState & ABS_AUTOHIDE) != 0)
        {
            // Keep visible only when taskbar is not collapsed offscreen
            if (!GetWindowRect(taskbar, out var tbRectCheck)) return false;
            if (tbRectCheck.Bottom - tbRectCheck.Top < 12) return false;
        }

        if (!GetWindowRect(taskbar, out var tbRect))
            return false;

        var tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        RECT trayRect = default;
        var hasTray = tray != IntPtr.Zero && GetWindowRect(tray, out trayRect);
        if (!hasTray)
        {
            trayRect = new RECT { Left = tbRect.Right - 140, Top = tbRect.Top, Right = tbRect.Right, Bottom = tbRect.Bottom };
        }

        var dpi = GetDpiForWindow(taskbar);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;

        var stripWidthPx = stripWidthDip * scale;
        var stripHeightPx = stripHeightDip * scale;
        var tbHeightPx = tbRect.Bottom - tbRect.Top;

        // Horizontal taskbar at bottom or top
        if (tbRect.Right - tbRect.Left > tbHeightPx)
        {
            var leftPx = trayRect.Left - stripWidthPx - 8 * scale + offsetXDip * scale;
            leftPx = Math.Max(tbRect.Left + 4 * scale, leftPx);
            var topPx = tbRect.Top + (tbHeightPx - stripHeightPx) / 2.0;

            dockDip = new Rect(leftPx / scale, topPx / scale, stripWidthDip, stripHeightDip);
            return true;
        }

        return false;
    }
}
