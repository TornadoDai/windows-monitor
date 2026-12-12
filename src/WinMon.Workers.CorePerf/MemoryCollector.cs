using System.Runtime.InteropServices;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.CorePerf;

internal sealed class MemoryCollector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PERFORMANCE_INFORMATION
    {
        public uint cb;
        public nuint CommitTotal;
        public nuint CommitLimit;
        public nuint CommitPeak;
        public nuint PhysicalTotal;
        public nuint PhysicalAvailable;
        public nuint SystemCache;
        public nuint KernelTotal;
        public nuint KernelPaged;
        public nuint KernelNonpaged;
        public nuint PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, uint cb);

    public void Sample(ref CorePerfSnapshot snapshot)
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem))
        {
            snapshot.MemTotalBytes = mem.ullTotalPhys;
            snapshot.MemAvailableBytes = mem.ullAvailPhys;
            snapshot.MemUsedBytes = mem.ullTotalPhys >= mem.ullAvailPhys
                ? mem.ullTotalPhys - mem.ullAvailPhys
                : 0;
        }

        if (GetPerformanceInfo(out var perf, (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>()))
        {
            var pageSize = (ulong)perf.PageSize;
            snapshot.MemCommitBytes = (ulong)perf.CommitTotal * pageSize;
            snapshot.MemStandbyBytes = (ulong)perf.SystemCache * pageSize;
        }
    }
}
