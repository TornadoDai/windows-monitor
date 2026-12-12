using System.Diagnostics;
using System.Runtime.InteropServices;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Security;

namespace WinMon.Workers.ProcessNet;

internal sealed class ProcessCollector
{
    private const uint TH32CS_SNAPPROCESS = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr hProcess, out IO_COUNTERS lpIoCounters);

    private readonly Dictionary<int, (TimeSpan Cpu, ulong ReadBytes, ulong WriteBytes, long TsMs)> _prev = new();

    public List<ProcessItemDto> Sample(IReadOnlySet<string> blockedExePaths, out Dictionary<int, string> pidNameMap)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var parentMap = ReadParentPidMap();
        pidNameMap = new Dictionary<int, string>();
        var list = new List<ProcessItemDto>(256);
        var seenPids = new HashSet<int>();

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                var pid = proc.Id;
                seenPids.Add(pid);
                pidNameMap[pid] = proc.ProcessName;

                parentMap.TryGetValue(pid, out var ppid);

                string exePath = string.Empty;
                try { exePath = proc.MainModule?.FileName ?? string.Empty; } catch { }

                double cpuPct = 0;
                ulong diskReadBps = 0;
                ulong diskWriteBps = 0;

                TimeSpan totalCpu = default;
                try { totalCpu = proc.TotalProcessorTime; } catch { }

                ulong readBytes = 0;
                ulong writeBytes = 0;
                try
                {
                    if (GetProcessIoCounters(proc.Handle, out var io))
                    {
                        readBytes = io.ReadTransferCount;
                        writeBytes = io.WriteTransferCount;
                    }
                }
                catch { }

                if (_prev.TryGetValue(pid, out var prev) && nowMs > prev.TsMs)
                {
                    var elapsedSec = (nowMs - prev.TsMs) / 1000.0;
                    var deltaCpuMs = (totalCpu - prev.Cpu).TotalMilliseconds;
                    cpuPct = Math.Clamp((deltaCpuMs / (elapsedSec * 1000.0 * Environment.ProcessorCount)) * 100.0, 0.0, 100.0);
                    if (readBytes >= prev.ReadBytes)
                        diskReadBps = (ulong)((readBytes - prev.ReadBytes) / elapsedSec);
                    if (writeBytes >= prev.WriteBytes)
                        diskWriteBps = (ulong)((writeBytes - prev.WriteBytes) / elapsedSec);
                }

                _prev[pid] = (totalCpu, readBytes, writeBytes, nowMs);

                var isProtected = SafetyPolicy.IsProtectedProcess(pid, proc.ProcessName);
                var isBlocked = !string.IsNullOrEmpty(exePath) && blockedExePaths.Contains(exePath);

                list.Add(new ProcessItemDto(
                    pid,
                    ppid,
                    proc.ProcessName,
                    exePath,
                    cpuPct,
                    proc.WorkingSet64,
                    proc.PrivateMemorySize64,
                    diskReadBps,
                    diskWriteBps,
                    isProtected,
                    isBlocked));
            }
            catch
            {
                // Transient process access / exit
            }
            finally
            {
                proc.Dispose();
            }
        }

        // Prune exited processes from history
        foreach (var stale in _prev.Keys.Where(k => !seenPids.Contains(k)).ToList())
        {
            _prev.Remove(stale);
        }

        list.Sort((a, b) =>
        {
            var cmp = b.CpuPercent.CompareTo(a.CpuPercent);
            return cmp != 0 ? cmp : b.WorkingSetBytes.CompareTo(a.WorkingSetBytes);
        });

        return list;
    }

    private static Dictionary<int, int> ReadParentPidMap()
    {
        var map = new Dictionary<int, int>(256);
        var snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1))
            return map;

        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (Process32FirstW(snap, ref entry))
            {
                do
                {
                    map[(int)entry.th32ProcessID] = (int)entry.th32ParentProcessID;
                }
                while (Process32NextW(snap, ref entry));
            }
        }
        finally
        {
            CloseHandle(snap);
        }

        return map;
    }
}
