using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WinMon.UI.Services;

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
