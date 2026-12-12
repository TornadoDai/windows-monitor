using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;

namespace WinMon.Workers.Activity;

public static class Program
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint NOTIFY_FOR_THIS_SESSION = 0;
    private const int WM_WTSSESSION_CHANGE = 0x02B1;
    private const int WTS_SESSION_LOCK = 0x7;
    private const int WTS_SESSION_UNLOCK = 0x8;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_DESTROY = 0x0002;
    private const uint TIMER_TICK_ID = 1;

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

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
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    [DllImport("wtsapi32.dll")]
    private static extern bool WTSRegisterSessionNotification(IntPtr hWnd, uint dwFlags);

    [DllImport("wtsapi32.dll")]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr hWnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int code);

    [DllImport("user32.dll")]
    private static extern nuint SetTimer(IntPtr hWnd, nuint id, uint elapseMs, IntPtr fn);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(IntPtr hWnd, nuint id);

    private static readonly object StateLock = new();
    private static readonly Dictionary<string, (string ExePath, long Seconds, int Sessions)> AppTotals = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<AppUsageSessionDto> Sessions = new();
    private static long _totalActiveSeconds;
    private static long _totalIdleSeconds;
    private static string _currentApp = string.Empty;
    private static string _currentExe = string.Empty;
    private static string _currentTitle = string.Empty;
    private static long _currentSessionStartMs;
    private static long _lastTickMs;
    private static bool _isLocked;
    private static bool _isIdle;
    private static int _idleThresholdSec = 300;
    private static IntPtr _sinkHwnd;

    public static async Task<int> Main(string[] args)
    {
        var desc = ModuleCatalog.Get(ModuleId.Activity);
        var cmdArgs = WorkerCommandArgs.Parse(args, desc.PipeName, desc.DefaultSampleMs);
        _idleThresholdSec = Math.Max(30, ConfigStore.LoadOrCreate().Activity.IdleThresholdSeconds);

        using var cts = new CancellationTokenSource();
        SupervisorWatchdog.Start(cmdArgs.SupervisorPid, cts);

        var pumpReady = new ManualResetEventSlim(false);
        var pumpThread = new Thread(() => RunEventPump(pumpReady))
        {
            IsBackground = true,
            Name = "WinMonActivityPump"
        };
        pumpThread.SetApartmentState(ApartmentState.STA);
        pumpThread.Start();
        pumpReady.Wait(2000);

        cts.Token.Register(() =>
        {
            if (_sinkHwnd != IntPtr.Zero)
                PostMessageW(_sinkHwnd, WM_DESTROY, IntPtr.Zero, IntPtr.Zero);
        });

        var pipeTask = PipeServerRunner.RunAsync(cmdArgs.PipeName, (req, _) =>
        {
            switch (req.Command)
            {
                case IpcCommands.Ping:
                    return Task.FromResult(IpcResponse.Ok("Activity"));

                case IpcCommands.GetActivityDetails:
                    var dto = BuildSnapshotDto();
                    return Task.FromResult(IpcResponse.Ok(JsonSerializer.Serialize(dto, WinMonJsonContext.Default.ActivityDetailsDto)));

                case IpcCommands.Shutdown:
                    cts.Cancel();
                    return Task.FromResult(IpcResponse.Ok());

                default:
                    return Task.FromResult(IpcResponse.Fail($"Unsupported command: {req.Command}"));
            }
        }, cts.Token);

        await pipeTask.ConfigureAwait(false);
        pumpThread.Join(1000);
        return 0;
    }

    private static void RunEventPump(ManualResetEventSlim ready)
    {
        WinEventDelegate hookProc = (_, _, hwnd, _, _, _, _) => CaptureForegroundWindow(hwnd);
        WndProcDelegate wndProc = WndProc;

        var hInst = GetModuleHandleW(null);
        var cls = $"WinMonActivitySink_{Environment.ProcessId}";
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProc),
            hInstance = hInst,
            lpszClassName = cls
        };
        RegisterClassExW(ref wc);

        _sinkHwnd = CreateWindowExW(0, cls, "WinMonActivitySink", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        if (_sinkHwnd != IntPtr.Zero)
        {
            WTSRegisterSessionNotification(_sinkHwnd, NOTIFY_FOR_THIS_SESSION);
            SetTimer(_sinkHwnd, TIMER_TICK_ID, 5000, IntPtr.Zero);
        }

        var hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, hookProc, 0, 0, WINEVENT_OUTOFCONTEXT);
        _lastTickMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        CaptureForegroundWindow(GetForegroundWindow());
        ready.Set();

        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        if (hook != IntPtr.Zero) UnhookWinEvent(hook);
        if (_sinkHwnd != IntPtr.Zero) WTSUnRegisterSessionNotification(_sinkHwnd);
        GC.KeepAlive(hookProc);
        GC.KeepAlive(wndProc);
    }

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_TIMER:
                if (wParam == (IntPtr)TIMER_TICK_ID)
                {
                    TickIdleAndAccumulate();
                    MemoryTrimHelper.TrimCurrentProcessWorkingSet();
                }
                return IntPtr.Zero;

            case WM_WTSSESSION_CHANGE:
                var evt = wParam.ToInt32();
                if (evt == WTS_SESSION_LOCK)
                {
                    lock (StateLock)
                    {
                        FlushCurrentWindowLocked(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _isIdle || _isLocked);
                        _isLocked = true;
                    }
                }
                else if (evt == WTS_SESSION_UNLOCK)
                {
                    lock (StateLock)
                    {
                        _isLocked = false;
                        _lastTickMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    }
                    CaptureForegroundWindow(GetForegroundWindow());
                }
                return IntPtr.Zero;

            case WM_DESTROY:
                KillTimer(hwnd, TIMER_TICK_ID);
                lock (StateLock)
                {
                    FlushCurrentWindowLocked(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _isIdle || _isLocked);
                }
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static void TickIdleAndAccumulate()
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var idleSec = GetIdleSeconds();

        lock (StateLock)
        {
            var wasIdle = _isIdle || _isLocked;
            var nowIdle = _isLocked || idleSec >= _idleThresholdSec;

            var deltaSec = Math.Max(0, (nowMs - _lastTickMs) / 1000);
            if (wasIdle)
            {
                _totalIdleSeconds += deltaSec;
            }
            else if (!string.IsNullOrEmpty(_currentApp))
            {
                _totalActiveSeconds += deltaSec;
                AddAppTimeLocked(_currentApp, _currentExe, deltaSec, addSession: false);
            }

            if (wasIdle != nowIdle)
            {
                FlushCurrentWindowLocked(nowMs, wasIdle);
                _isIdle = nowIdle;
                _currentSessionStartMs = nowMs;
            }

            _lastTickMs = nowMs;
        }
    }

    private static void CaptureForegroundWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return;

        var name = $"PID {pid}";
        var exe = string.Empty;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            name = proc.ProcessName;
            exe = proc.MainModule?.FileName ?? string.Empty;
        }
        catch { }

        var sb = new StringBuilder(256);
        _ = GetWindowTextW(hwnd, sb, sb.Capacity);
        var title = sb.ToString();

        lock (StateLock)
        {
            var deltaSec = Math.Max(0, (nowMs - _lastTickMs) / 1000);
            if (_isIdle || _isLocked)
            {
                _totalIdleSeconds += deltaSec;
            }
            else if (!string.IsNullOrEmpty(_currentApp))
            {
                _totalActiveSeconds += deltaSec;
                AddAppTimeLocked(_currentApp, _currentExe, deltaSec, addSession: false);
            }

            FlushCurrentWindowLocked(nowMs, _isIdle || _isLocked);

            _currentApp = name;
            _currentExe = exe;
            _currentTitle = title;
            _currentSessionStartMs = nowMs;
            _lastTickMs = nowMs;
            AddAppTimeLocked(name, exe, 0, addSession: true);
        }
    }

    private static void FlushCurrentWindowLocked(long nowMs, bool wasIdle)
    {
        if (string.IsNullOrEmpty(_currentApp) || _currentSessionStartMs <= 0)
            return;

        var sec = Math.Max(0, (nowMs - _currentSessionStartMs) / 1000);
        if (sec >= 1)
        {
            Sessions.Insert(0, new AppUsageSessionDto(_currentApp, _currentExe, _currentTitle, _currentSessionStartMs, nowMs, sec, wasIdle));
            if (Sessions.Count > 100)
                Sessions.RemoveRange(100, Sessions.Count - 100);
        }
        _currentSessionStartMs = nowMs;
    }

    private static void AddAppTimeLocked(string name, string exe, long seconds, bool addSession)
    {
        if (AppTotals.TryGetValue(name, out var cur))
        {
            AppTotals[name] = (string.IsNullOrEmpty(cur.ExePath) ? exe : cur.ExePath, cur.Seconds + seconds, cur.Sessions + (addSession ? 1 : 0));
        }
        else
        {
            AppTotals[name] = (exe, seconds, addSession ? 1 : 0);
        }
    }

    private static int GetIdleSeconds()
    {
        var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref lii)) return 0;
        var idleTicks = unchecked((uint)Environment.TickCount - lii.dwTime);
        return (int)(idleTicks / 1000);
    }

    private static ActivityDetailsDto BuildSnapshotDto()
    {
        TickIdleAndAccumulate();
        lock (StateLock)
        {
            var total = Math.Max(1, _totalActiveSeconds);
            var summaries = AppTotals
                .Select(kv => new AppUsageSummaryDto(
                    kv.Key,
                    kv.Value.ExePath,
                    kv.Value.Seconds,
                    kv.Value.Sessions,
                    Math.Round(kv.Value.Seconds * 100.0 / total, 1)))
                .OrderByDescending(s => s.ActiveSeconds)
                .Take(30)
                .ToList();

            return new ActivityDetailsDto(
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                _totalActiveSeconds,
                _totalIdleSeconds,
                _isIdle || _isLocked,
                _currentApp,
                summaries,
                Sessions.Take(40).ToList());
        }
    }
}
