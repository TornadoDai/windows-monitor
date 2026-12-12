using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.CorePerf;

internal sealed class DiskGpuCollector : IDisposable
{
    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const uint PDH_MORE_DATA = 0x800007D2;

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct PDH_FMT_COUNTERVALUE
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE_ITEM_W
    {
        public IntPtr SzName;
        public PDH_FMT_COUNTERVALUE FmtValue;
    }

    [DllImport("pdh.dll")]
    private static extern uint PdhOpenQueryW(IntPtr szDataSource, IntPtr dwUserData, out IntPtr phQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr hQuery);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr hCounter, uint dwFormat, out uint lpdwType, out PDH_FMT_COUNTERVALUE pValue);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr hCounter, uint dwFormat, ref uint lpdwBufferSize, out uint lpdwItemCount, IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr hQuery);

    private IntPtr _query;
    private IntPtr _diskReadCounter;
    private IntPtr _diskWriteCounter;
    private IntPtr _diskTimeCounter;
    private IntPtr _gpuEngineCounter;
    private IntPtr _gpuDedicatedCounter;
    private bool _primed;
    private readonly ulong _gpuVramTotalBytes;
    private long _lastGpuRefreshTick;

    public DiskGpuCollector()
    {
        _gpuVramTotalBytes = ReadMaxGpuDedicatedMemoryBytes();
        InitializePdh();
    }

    private void InitializePdh()
    {
        if (PdhOpenQueryW(IntPtr.Zero, IntPtr.Zero, out _query) != 0)
        {
            _query = IntPtr.Zero;
            return;
        }

        PdhAddEnglishCounterW(_query, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", IntPtr.Zero, out _diskReadCounter);
        PdhAddEnglishCounterW(_query, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", IntPtr.Zero, out _diskWriteCounter);
        PdhAddEnglishCounterW(_query, @"\PhysicalDisk(_Total)\% Disk Time", IntPtr.Zero, out _diskTimeCounter);
        PdhAddEnglishCounterW(_query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _gpuEngineCounter);
        PdhAddEnglishCounterW(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _gpuDedicatedCounter);

        PdhCollectQueryData(_query);
        _lastGpuRefreshTick = Environment.TickCount64;
    }

    public List<LogicalDiskDto> Sample(ref CorePerfSnapshot snapshot)
    {
        if (_query != IntPtr.Zero)
        {
            // Periodically rebind wildcard GPU Engine counters every 15s to capture new GPU processes without overhead
            if (Environment.TickCount64 - _lastGpuRefreshTick > 15000)
            {
                PdhCloseQuery(_query);
                _primed = false;
                InitializePdh();
            }

            if (PdhCollectQueryData(_query) == 0 && _primed)
            {
                snapshot.DiskReadBytesPerSec = (ulong)Math.Max(0, ReadScalar(_diskReadCounter));
                snapshot.DiskWriteBytesPerSec = (ulong)Math.Max(0, ReadScalar(_diskWriteCounter));
                snapshot.DiskActivePercent = (float)Math.Clamp(ReadScalar(_diskTimeCounter), 0, 100);
                snapshot.Gpu3DPercent = (float)Math.Clamp(ReadWildcardSum(_gpuEngineCounter), 0, 100);
                snapshot.GpuVramUsedBytes = (ulong)Math.Max(0, ReadWildcardMax(_gpuDedicatedCounter));
            }
            _primed = true;
        }

        snapshot.GpuVramTotalBytes = _gpuVramTotalBytes;

        var drives = new List<LogicalDiskDto>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (!d.IsReady || d.DriveType != DriveType.Fixed)
                {
                    continue;
                }

                drives.Add(new LogicalDiskDto(
                    d.Name.TrimEnd('\\'),
                    string.IsNullOrWhiteSpace(d.VolumeLabel) ? "本地磁盘" : d.VolumeLabel,
                    d.DriveFormat,
                    (ulong)Math.Max(0, d.TotalSize),
                    (ulong)Math.Max(0, d.AvailableFreeSpace)));
            }
        }
        catch
        {
            // Ignore transient drive readiness race
        }

        return drives;
    }

    private static double ReadScalar(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return 0;
        if (PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE, out _, out var val) == 0 && val.CStatus <= 1)
        {
            return val.DoubleValue;
        }
        return 0;
    }

    private static double ReadWildcardSum(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return 0;
        uint bufSize = 0;
        var status = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref bufSize, out var count, IntPtr.Zero);
        if (status != PDH_MORE_DATA || bufSize == 0) return 0;

        var buf = Marshal.AllocHGlobal((int)bufSize);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref bufSize, out count, buf) != 0)
                return 0;

            double sum = 0;
            var itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM_W>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM_W>(buf + i * itemSize);
                if (item.FmtValue.CStatus <= 1)
                {
                    sum += item.FmtValue.DoubleValue;
                }
            }
            return sum;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private static double ReadWildcardMax(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return 0;
        uint bufSize = 0;
        var status = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref bufSize, out var count, IntPtr.Zero);
        if (status != PDH_MORE_DATA || bufSize == 0) return 0;

        var buf = Marshal.AllocHGlobal((int)bufSize);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref bufSize, out count, buf) != 0)
                return 0;

            double max = 0;
            var itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM_W>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM_W>(buf + i * itemSize);
                if (item.FmtValue.CStatus <= 1 && item.FmtValue.DoubleValue > max)
                {
                    max = item.FmtValue.DoubleValue;
                }
            }
            return max;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private static ulong ReadMaxGpuDedicatedMemoryBytes()
    {
        ulong maxBytes = 0;
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (classKey is null) return 0;

            foreach (var subName in classKey.GetSubKeyNames())
            {
                if (!int.TryParse(subName, out _)) continue;
                using var sub = classKey.OpenSubKey(subName);
                var raw = sub?.GetValue("HardwareInformation.qwMemorySize");
                if (raw is long l && l > 0 && (ulong)l > maxBytes)
                {
                    maxBytes = (ulong)l;
                }
                else if (raw is byte[] bytes && bytes.Length >= 8)
                {
                    var val = BitConverter.ToUInt64(bytes, 0);
                    if (val > maxBytes) maxBytes = val;
                }
                else if (raw is int iVal && iVal > 0 && (ulong)iVal > maxBytes)
                {
                    maxBytes = (ulong)iVal;
                }
            }
        }
        catch
        {
            // Ignore registry read failure
        }
        return maxBytes;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero)
        {
            PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }
}
