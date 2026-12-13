using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;

namespace WinMon.Supervisor;

internal sealed class Win32TrayHost : IDisposable
{
    private const int WM_DESTROY = 0x0002;
    private const int WM_COMMAND = 0x0111;
    private const int WM_TIMER = 0x0113;
    private const int WM_USER = 0x0400;
    private const int WM_TRAYICON = WM_USER + 42;
    private const int WM_SHOW_BALLOON = WM_USER + 43;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_QUIT = 0x0012;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;

    private const uint NIIF_INFO = 0x00000001;
    private const uint NIIF_WARNING = 0x00000002;
    private const uint NIIF_ERROR = 0x00000003;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint MF_CHECKED = 0x00000008;
    private const uint TPM_RIGHTALIGN = 0x0008;
    private const uint TPM_BOTTOMALIGN = 0x0020;

    private const int ID_OPEN_DASHBOARD = 1001;
    private const int ID_TOGGLE_WIDGET = 1002;
    private const int ID_TOGGLE_TASKBAR = 1003;
    private const int ID_CYCLE_SKIN = 1004;
    private const int ID_EXIT_ALL = 1005;

    private const uint TIMER_REFRESH_ID = 1;

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    private static extern nuint SetTimer(IntPtr hWnd, nuint nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(IntPtr hWnd, nuint uIDEvent);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, IntPtr lpBits);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private sealed record BalloonRequest(string Title, string Message, string Severity);

    private readonly SharedSnapshotBus _bus;
    private readonly Func<AppConfig> _getConfig;
    private readonly Action _onOpenDashboard;
    private readonly Action<bool> _onToggleWidget;
    private readonly Action<bool> _onToggleTaskbar;
    private readonly Action _onCycleSkin;
    private readonly Action _onExitAll;
    private readonly WndProcDelegate _wndProc;
    private readonly byte[] _pixelBuffer = new byte[16 * 16 * 4];
    private readonly ConcurrentQueue<BalloonRequest> _balloonQueue = new();
    private readonly Thread _thread;
    private IntPtr _hwnd;
    private IntPtr _currentIcon;
    private bool _iconAdded;
    private volatile bool _visible;
    private volatile bool _disposed;

    public Win32TrayHost(
        SharedSnapshotBus bus,
        Func<AppConfig> getConfig,
        Action onOpenDashboard,
        Action<bool> onToggleWidget,
        Action<bool> onToggleTaskbar,
        Action onCycleSkin,
        Action onExitAll)
    {
        _bus = bus;
        _getConfig = getConfig;
        _onOpenDashboard = onOpenDashboard;
        _onToggleWidget = onToggleWidget;
        _onToggleTaskbar = onToggleTaskbar;
        _onCycleSkin = onCycleSkin;
        _onExitAll = onExitAll;
        _wndProc = WndProc;
        _visible = getConfig().Surfaces.ShowTray;

        _thread = new Thread(MessageLoop)
        {
            IsBackground = true,
            Name = "WinMonTrayPump"
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        var hwnd = _hwnd;
        if (hwnd != IntPtr.Zero)
        {
            PostMessageW(hwnd, WM_TIMER, (IntPtr)TIMER_REFRESH_ID, IntPtr.Zero);
        }
    }

    public void ShowBalloon(string title, string message, string severity)
    {
        if (_disposed) return;

        var safeTitle = string.IsNullOrWhiteSpace(title) ? "Windows Monitor" : title.Trim();
        if (safeTitle.Length > 63) safeTitle = safeTitle[..63];

        var safeMessage = string.IsNullOrWhiteSpace(message) ? "系统监控告警通知" : message.Trim();
        if (safeMessage.Length > 255) safeMessage = safeMessage[..255];

        while (_balloonQueue.Count >= 32 && _balloonQueue.TryDequeue(out _))
        {
            // Keep pending notification queue bounded under burst alerts
        }

        _balloonQueue.Enqueue(new BalloonRequest(safeTitle, safeMessage, severity ?? "info"));

        var hwnd = _hwnd;
        if (hwnd != IntPtr.Zero)
        {
            PostMessageW(hwnd, WM_SHOW_BALLOON, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private void MessageLoop()
    {
        var hInst = GetModuleHandleW(null);
        var clsName = $"WinMonTraySink_{Environment.ProcessId}";
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = hInst,
            lpszClassName = clsName
        };
        RegisterClassExW(ref wc);

        _hwnd = CreateWindowExW(0, clsName, "WinMonTraySink", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
            return;

        UpdateTrayIcon();
        DrainPendingBalloons();
        SetTimer(_hwnd, TIMER_REFRESH_ID, 2000, IntPtr.Zero);

        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        RemoveTrayIcon();
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_TIMER:
                if (wParam == (IntPtr)TIMER_REFRESH_ID)
                {
                    UpdateTrayIcon();
                }
                return IntPtr.Zero;

            case WM_TRAYICON:
                var evt = lParam.ToInt32() & 0xFFFF;
                if (evt == WM_LBUTTONDBLCLK)
                {
                    Task.Run(_onOpenDashboard);
                }
                else if (evt == WM_RBUTTONUP)
                {
                    ShowContextMenu(hwnd);
                }
                return IntPtr.Zero;

            case WM_SHOW_BALLOON:
                DrainPendingBalloons();
                return IntPtr.Zero;

            case WM_COMMAND:
                switch (wParam.ToInt32() & 0xFFFF)
                {
                    case ID_OPEN_DASHBOARD:
                        Task.Run(_onOpenDashboard);
                        break;
                    case ID_TOGGLE_WIDGET:
                        var cfgW = _getConfig();
                        Task.Run(() => _onToggleWidget(!cfgW.Surfaces.ShowFloatingWidget));
                        break;
                    case ID_TOGGLE_TASKBAR:
                        var cfgT = _getConfig();
                        Task.Run(() => _onToggleTaskbar(!cfgT.Surfaces.ShowTaskbarStrip));
                        break;
                    case ID_CYCLE_SKIN:
                        Task.Run(_onCycleSkin);
                        break;
                    case ID_EXIT_ALL:
                        Task.Run(_onExitAll);
                        break;
                }
                return IntPtr.Zero;

            case WM_DESTROY:
                KillTimer(hwnd, TIMER_REFRESH_ID);
                RemoveTrayIcon();
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void ShowContextMenu(IntPtr hwnd)
    {
        var cfg = _getConfig();
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        try
        {
            AppendMenuW(menu, MF_STRING, ID_OPEN_DASHBOARD, "打开主仪表盘");
            AppendMenuW(menu, MF_STRING | (cfg.Surfaces.ShowFloatingWidget ? MF_CHECKED : 0), ID_TOGGLE_WIDGET, "桌面悬浮小组件");
            AppendMenuW(menu, MF_STRING | (cfg.Surfaces.ShowTaskbarStrip ? MF_CHECKED : 0), ID_TOGGLE_TASKBAR, "任务栏监控条");
            AppendMenuW(menu, MF_STRING, ID_CYCLE_SKIN, "切换界面皮肤");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            AppendMenuW(menu, MF_STRING, ID_EXIT_ALL, "退出监视器");

            GetCursorPos(out var pt);
            SetForegroundWindow(hwnd);
            TrackPopupMenu(menu, TPM_RIGHTALIGN | TPM_BOTTOMALIGN, pt.x, pt.y, 0, hwnd, IntPtr.Zero);
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void UpdateTrayIcon()
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;

        if (!_visible)
        {
            RemoveTrayIcon();
            return;
        }

        _bus.TryReadCorePerf(out var snap);
        var memPct = snap.MemTotalBytes > 0 ? (snap.MemUsedBytes * 100.0 / snap.MemTotalBytes) : 0;
        var tip = $"CPU {snap.CpuTotalPercent:F0}% | 内存 {memPct:F0}% | ↓ {FormatSpeed(snap.NetRxBytesPerSec)}";
        if (tip.Length > 127) tip = tip[..127];

        var cfg = _getConfig();
        var (bgB, bgG, bgR, accB, accG, accR) = cfg.Skin switch
        {
            SkinId.CyberCockpit => ((byte)0x1B, (byte)0x19, (byte)0x1A, (byte)0xC7, (byte)0xA2, (byte)0x00),
            SkinId.PrecisionLight => ((byte)0xFB, (byte)0xF9, (byte)0xF9, (byte)0xFF, (byte)0x90, (byte)0x00),
            _ => ((byte)0x1B, (byte)0x19, (byte)0x18, (byte)0xFF, (byte)0x90, (byte)0x00)
        };

        var newIcon = CreateCpuBarIcon(snap.CpuTotalPercent, bgB, bgG, bgR, accB, accG, accR);
        if (newIcon == IntPtr.Zero) return;

        var nid = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = newIcon,
            szTip = tip
        };

        Shell_NotifyIconW(_iconAdded ? NIM_MODIFY : NIM_ADD, ref nid);
        _iconAdded = true;

        if (_currentIcon != IntPtr.Zero)
        {
            DestroyIcon(_currentIcon);
        }
        _currentIcon = newIcon;
    }

    private void DrainPendingBalloons()
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;

        if (!_iconAdded)
        {
            if (_visible)
            {
                UpdateTrayIcon();
            }

            if (!_iconAdded)
            {
                while (_balloonQueue.TryDequeue(out _))
                {
                    // Tray icon hidden; discard stale balloon notifications
                }
                return;
            }
        }

        while (_balloonQueue.TryDequeue(out var req))
        {
            var infoFlags = (req.Severity ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "critical" or "error" or "fatal" => NIIF_ERROR,
                "warning" or "warn" => NIIF_WARNING,
                _ => NIIF_INFO
            };

            var nid = new NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = 1,
                uFlags = NIF_INFO,
                szTip = string.Empty,
                szInfoTitle = req.Title,
                szInfo = req.Message,
                dwInfoFlags = infoFlags,
                uTimeoutOrVersion = 6000
            };

            Shell_NotifyIconW(NIM_MODIFY, ref nid);
        }
    }

    private void RemoveTrayIcon()
    {
        if (_iconAdded && _hwnd != IntPtr.Zero)
        {
            var nid = new NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = 1
            };
            Shell_NotifyIconW(NIM_DELETE, ref nid);
            _iconAdded = false;
        }
        if (_currentIcon != IntPtr.Zero)
        {
            DestroyIcon(_currentIcon);
            _currentIcon = IntPtr.Zero;
        }
    }

    private IntPtr CreateCpuBarIcon(float cpuPercent, byte bgB, byte bgG, byte bgR, byte accB, byte accG, byte accR)
    {
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = 16,
            biHeight = -16, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0
        };

        var colorBmp = CreateDIBSection(IntPtr.Zero, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        if (colorBmp == IntPtr.Zero || bits == IntPtr.Zero)
            return IntPtr.Zero;

        var maskBmp = CreateBitmap(16, 16, 1, 1, IntPtr.Zero);
        try
        {
            var clamped = Math.Clamp(cpuPercent, 0f, 100f);
            var barRows = Math.Max(2, (int)Math.Round((clamped / 100.0) * 12));
            var barTop = 14 - barRows;

            for (var y = 0; y < 16; y++)
            {
                for (var x = 0; x < 16; x++)
                {
                    var idx = (y * 16 + x) * 4;
                    var isBorder = x == 0 || x == 15 || y == 0 || y == 15;
                    var isBar = x >= 3 && x <= 12 && y >= barTop && y <= 13;

                    if (isBorder || isBar)
                    {
                        _pixelBuffer[idx + 0] = accB;
                        _pixelBuffer[idx + 1] = accG;
                        _pixelBuffer[idx + 2] = accR;
                        _pixelBuffer[idx + 3] = 255;
                    }
                    else
                    {
                        _pixelBuffer[idx + 0] = bgB;
                        _pixelBuffer[idx + 1] = bgG;
                        _pixelBuffer[idx + 2] = bgR;
                        _pixelBuffer[idx + 3] = 255;
                    }
                }
            }

            Marshal.Copy(_pixelBuffer, 0, bits, _pixelBuffer.Length);

            var ii = new ICONINFO
            {
                fIcon = true,
                hbmMask = maskBmp,
                hbmColor = colorBmp
            };
            return CreateIconIndirect(ref ii);
        }
        finally
        {
            DeleteObject(colorBmp);
            if (maskBmp != IntPtr.Zero)
                DeleteObject(maskBmp);
        }
    }

    private static string FormatSpeed(ulong bytesPerSec)
    {
        if (bytesPerSec >= 1024UL * 1024 * 1024)
            return $"{bytesPerSec / (1024.0 * 1024 * 1024):F2} GB/s";
        if (bytesPerSec >= 1024UL * 1024)
            return $"{bytesPerSec / (1024.0 * 1024):F1} MB/s";
        if (bytesPerSec >= 1024UL)
            return $"{bytesPerSec / 1024.0:F0} KB/s";
        return $"{bytesPerSec} B/s";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hwnd != IntPtr.Zero)
        {
            PostMessageW(_hwnd, WM_DESTROY, IntPtr.Zero, IntPtr.Zero);
            _thread.Join(1000);
        }
    }
}
