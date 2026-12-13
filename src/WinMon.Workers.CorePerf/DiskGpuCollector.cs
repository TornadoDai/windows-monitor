using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.CorePerf;

internal sealed class DiskGpuCollector : IDisposable
{
    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const uint PDH_MORE_DATA = 0x800007D2;
    private const uint DXGI_ADAPTER_FLAG_SOFTWARE = 0x00000002;
    private const uint VendorIdNvidia = 0x10DE;
    private const uint VendorIdMicrosoft = 0x1414;
    private const long GpuRefreshIntervalMs = 15_000;
    private const ulong DiscreteVramThresholdBytes = 2UL * 1024 * 1024 * 1024;

    private static readonly Guid IidIdxgifactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");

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

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct DXGI_ADAPTER_DESC1
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public LUID AdapterLuid;
        public uint Flags;
    }

    private sealed record RegistryGpuCandidate(string Name, ulong VramBytes, int Tier);

    private sealed record DxgiAdapterCandidate(
        int Index,
        string Name,
        uint VendorId,
        ulong VramBytes,
        string LuidKey,
        bool IsSoftware,
        int Tier);

    private sealed class GpuPdhQuery : IDisposable
    {
        public IntPtr Query;
        public IntPtr EngineCounter;
        public IntPtr DedicatedCounter;
        public bool HasBaseline;

        public static GpuPdhQuery? TryCreateAndPrime()
        {
            if (PdhOpenQueryW(IntPtr.Zero, IntPtr.Zero, out var query) != 0 || query == IntPtr.Zero)
            {
                return null;
            }

            if (PdhAddEnglishCounterW(query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out var engineCounter) != 0)
            {
                engineCounter = IntPtr.Zero;
            }

            if (PdhAddEnglishCounterW(query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out var dedicatedCounter) != 0)
            {
                dedicatedCounter = IntPtr.Zero;
            }

            if (engineCounter == IntPtr.Zero && dedicatedCounter == IntPtr.Zero)
            {
                PdhCloseQuery(query);
                return null;
            }

            var primed = PdhCollectQueryData(query) == 0;
            return new GpuPdhQuery
            {
                Query = query,
                EngineCounter = engineCounter,
                DedicatedCounter = dedicatedCounter,
                HasBaseline = primed
            };
        }

        public void Dispose()
        {
            var query = Interlocked.Exchange(ref Query, IntPtr.Zero);
            EngineCounter = IntPtr.Zero;
            DedicatedCounter = IntPtr.Zero;
            HasBaseline = false;
            if (query != IntPtr.Zero)
            {
                PdhCloseQuery(query);
            }
        }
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

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

    // Static disk PDH query: created once and never rebuilt -> zero dropped disk samples.
    private IntPtr _diskQuery;
    private IntPtr _diskReadCounter;
    private IntPtr _diskWriteCounter;
    private IntPtr _diskTimeCounter;
    private bool _diskHasBaseline;

    // Double-buffered dynamic GPU PDH queries: staging query is primed across a tick and swapped atomically.
    private GpuPdhQuery? _activeGpuQuery;
    private GpuPdhQuery? _stagingGpuQuery;
    private long _lastGpuRefreshTick;

    private readonly ulong _gpuVramTotalBytes;
    private readonly List<string> _preferredHardwareLuids;
    private readonly HashSet<string> _softwareLuids;

    public string GpuModel { get; }

    public DiskGpuCollector()
    {
        var regCandidates = ReadRegistryGpuCandidates();
        var dxgiAdapters = ReadDxgiAdapters();

        _softwareLuids = new HashSet<string>(
            dxgiAdapters.Where(a => a.IsSoftware).Select(a => a.LuidKey),
            StringComparer.OrdinalIgnoreCase);

        var rankedHardwareDxgi = dxgiAdapters
            .Where(a => !a.IsSoftware)
            .OrderByDescending(a => a.Tier)
            .ThenByDescending(a => a.VramBytes)
            .ThenBy(a => a.Index)
            .ToList();

        _preferredHardwareLuids = new List<string>(rankedHardwareDxgi.Count);
        var seenLuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var adapter in rankedHardwareDxgi)
        {
            if (seenLuids.Add(adapter.LuidKey))
            {
                _preferredHardwareLuids.Add(adapter.LuidKey);
            }
        }

        ResolvePrimaryGpuIdentity(regCandidates, rankedHardwareDxgi, out var gpuModel, out var vramTotalBytes);
        GpuModel = gpuModel;
        _gpuVramTotalBytes = vramTotalBytes;

        InitializeDiskPdh();
        _activeGpuQuery = GpuPdhQuery.TryCreateAndPrime();
        _lastGpuRefreshTick = Environment.TickCount64;
    }

    private void InitializeDiskPdh()
    {
        if (PdhOpenQueryW(IntPtr.Zero, IntPtr.Zero, out var query) != 0 || query == IntPtr.Zero)
        {
            return;
        }

        if (PdhAddEnglishCounterW(query, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", IntPtr.Zero, out _diskReadCounter) != 0)
        {
            _diskReadCounter = IntPtr.Zero;
        }

        if (PdhAddEnglishCounterW(query, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", IntPtr.Zero, out _diskWriteCounter) != 0)
        {
            _diskWriteCounter = IntPtr.Zero;
        }

        if (PdhAddEnglishCounterW(query, @"\PhysicalDisk(_Total)\% Disk Time", IntPtr.Zero, out _diskTimeCounter) != 0)
        {
            _diskTimeCounter = IntPtr.Zero;
        }

        if (_diskReadCounter == IntPtr.Zero && _diskWriteCounter == IntPtr.Zero && _diskTimeCounter == IntPtr.Zero)
        {
            PdhCloseQuery(query);
            return;
        }

        _diskQuery = query;
        _diskHasBaseline = PdhCollectQueryData(_diskQuery) == 0;
    }

    public List<LogicalDiskDto> Sample(ref CorePerfSnapshot snapshot)
    {
        SampleDisk(ref snapshot);
        SampleGpu(ref snapshot);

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

    private void SampleDisk(ref CorePerfSnapshot snapshot)
    {
        if (_diskQuery == IntPtr.Zero)
        {
            return;
        }

        if (PdhCollectQueryData(_diskQuery) != 0)
        {
            return;
        }

        if (!_diskHasBaseline)
        {
            _diskHasBaseline = true;
            return;
        }

        snapshot.DiskReadBytesPerSec = (ulong)Math.Max(0, ReadScalar(_diskReadCounter));
        snapshot.DiskWriteBytesPerSec = (ulong)Math.Max(0, ReadScalar(_diskWriteCounter));
        snapshot.DiskActivePercent = (float)Math.Clamp(ReadScalar(_diskTimeCounter), 0, 100);
    }

    private void SampleGpu(ref CorePerfSnapshot snapshot)
    {
        var nowTick = Environment.TickCount64;
        var swappedThisTick = false;

        // If a staging query was created and primed on the previous tick, collect its second sample
        // and swap it in atomically so the 3D utilization rate counter has a complete delta with zero dropped frames.
        if (_stagingGpuQuery is not null)
        {
            if (PdhCollectQueryData(_stagingGpuQuery.Query) == 0)
            {
                if (_stagingGpuQuery.HasBaseline)
                {
                    var old = _activeGpuQuery;
                    _activeGpuQuery = _stagingGpuQuery;
                    _stagingGpuQuery = null;
                    old?.Dispose();
                    _lastGpuRefreshTick = nowTick;
                    swappedThisTick = true;

                    ReadPrimaryGpuMetrics(_activeGpuQuery, out var gpu3d, out var vramUsed);
                    snapshot.Gpu3DPercent = gpu3d;
                    snapshot.GpuVramUsedBytes = vramUsed;
                }
                else
                {
                    _stagingGpuQuery.HasBaseline = true;
                }
            }
            else
            {
                _stagingGpuQuery.Dispose();
                _stagingGpuQuery = null;
                _lastGpuRefreshTick = nowTick;
            }
        }

        if (!swappedThisTick)
        {
            if (_activeGpuQuery is not null && PdhCollectQueryData(_activeGpuQuery.Query) == 0)
            {
                if (_activeGpuQuery.HasBaseline)
                {
                    ReadPrimaryGpuMetrics(_activeGpuQuery, out var gpu3d, out var vramUsed);
                    snapshot.Gpu3DPercent = gpu3d;
                    snapshot.GpuVramUsedBytes = vramUsed;
                }
                else
                {
                    _activeGpuQuery.HasBaseline = true;
                }
            }

            // Periodically build & prime a fresh GPU query alongside the active one to pick up new GPU processes.
            if (_stagingGpuQuery is null && nowTick - _lastGpuRefreshTick >= GpuRefreshIntervalMs)
            {
                _stagingGpuQuery = GpuPdhQuery.TryCreateAndPrime();
                if (_stagingGpuQuery is null)
                {
                    _lastGpuRefreshTick = nowTick;
                }
            }
        }
    }

    private void ReadPrimaryGpuMetrics(GpuPdhQuery gpuQuery, out float gpu3dPercent, out ulong vramUsedBytes)
    {
        var dedicatedByLuid = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        var utilByLuid = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        ReadCounterArrayByLuid(gpuQuery.DedicatedCounter, (luid, val) =>
        {
            var bytes = (ulong)Math.Max(0.0, val);
            if (!dedicatedByLuid.TryGetValue(luid, out var existing) || bytes > existing)
            {
                dedicatedByLuid[luid] = bytes;
            }
        });

        ReadCounterArrayByLuid(gpuQuery.EngineCounter, (luid, val) =>
        {
            var pct = Math.Max(0.0, val);
            utilByLuid.TryGetValue(luid, out var existing);
            utilByLuid[luid] = existing + pct;
        });

        var selectedLuid = SelectPrimaryLuid(dedicatedByLuid, utilByLuid);
        if (selectedLuid is null)
        {
            gpu3dPercent = 0f;
            vramUsedBytes = 0;
            return;
        }

        gpu3dPercent = utilByLuid.TryGetValue(selectedLuid, out var totalUtil)
            ? (float)Math.Clamp(totalUtil, 0.0, 100.0)
            : 0f;
        vramUsedBytes = dedicatedByLuid.TryGetValue(selectedLuid, out var vram)
            ? vram
            : 0UL;
    }

    private string? SelectPrimaryLuid(
        Dictionary<string, ulong> dedicatedByLuid,
        Dictionary<string, double> utilByLuid)
    {
        // 1. Prefer the highest-ranked live DXGI hardware adapter LUID that appears in PDH.
        foreach (var luid in _preferredHardwareLuids)
        {
            if (dedicatedByLuid.ContainsKey(luid) || utilByLuid.ContainsKey(luid))
            {
                return luid;
            }
        }

        if (_preferredHardwareLuids.Count > 0)
        {
            return _preferredHardwareLuids[0];
        }

        // 2. Fallback when DXGI is unavailable: pick the non-software LUID with largest dedicated VRAM usage.
        string? bestLuid = null;
        ulong bestDedicated = 0;
        foreach (var kv in dedicatedByLuid)
        {
            if (_softwareLuids.Contains(kv.Key))
            {
                continue;
            }

            if (kv.Value > bestDedicated)
            {
                bestDedicated = kv.Value;
                bestLuid = kv.Key;
            }
        }

        if (bestLuid is not null)
        {
            return bestLuid;
        }

        // 3. Integrated-only or idle fallback: pick the non-software LUID with highest active 3D utilization.
        double bestUtil = -1.0;
        foreach (var kv in utilByLuid)
        {
            if (_softwareLuids.Contains(kv.Key))
            {
                continue;
            }

            if (kv.Value > bestUtil)
            {
                bestUtil = kv.Value;
                bestLuid = kv.Key;
            }
        }

        if (bestLuid is not null)
        {
            return bestLuid;
        }

        foreach (var key in dedicatedByLuid.Keys)
        {
            if (!_softwareLuids.Contains(key))
            {
                return key;
            }
        }

        return null;
    }

    private static double ReadScalar(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return 0;
        if (PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE, out _, out var val) == 0 &&
            val.CStatus <= 1 &&
            double.IsFinite(val.DoubleValue))
        {
            return val.DoubleValue;
        }
        return 0;
    }

    private static void ReadCounterArrayByLuid(IntPtr counter, Action<string, double> onItem)
    {
        if (counter == IntPtr.Zero)
        {
            return;
        }

        uint bufSize = 0;
        var status = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref bufSize, out var count, IntPtr.Zero);
        if (status != PDH_MORE_DATA || bufSize == 0)
        {
            return;
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var buf = Marshal.AllocHGlobal((int)bufSize);
            try
            {
                status = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref bufSize, out count, buf);
                if (status == PDH_MORE_DATA && bufSize > 0)
                {
                    continue;
                }

                if (status != 0)
                {
                    return;
                }

                var itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM_W>();
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM_W>(buf + i * itemSize);
                    if (item.FmtValue.CStatus > 1 || !double.IsFinite(item.FmtValue.DoubleValue))
                    {
                        continue;
                    }

                    var instanceName = item.SzName != IntPtr.Zero ? Marshal.PtrToStringUni(item.SzName) : null;
                    var luidKey = TryExtractLuid(instanceName, out var extracted) ? extracted : string.Empty;
                    onItem(luidKey, item.FmtValue.DoubleValue);
                }

                return;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
    }

    private static bool TryExtractLuid(string? instanceName, out string luidKey)
    {
        luidKey = string.Empty;
        if (string.IsNullOrEmpty(instanceName))
        {
            return false;
        }

        var start = instanceName.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return false;
        }

        var u1 = instanceName.IndexOf('_', start + 5);
        if (u1 < 0 || u1 + 1 >= instanceName.Length)
        {
            return false;
        }

        var u2 = instanceName.IndexOf('_', u1 + 1);
        var end = u2 < 0 ? instanceName.Length : u2;
        if (end <= u1 + 1)
        {
            return false;
        }

        luidKey = instanceName.Substring(start, end - start);
        return luidKey.StartsWith("luid_0x", StringComparison.OrdinalIgnoreCase);
    }

    private static void ResolvePrimaryGpuIdentity(
        List<RegistryGpuCandidate> regCandidates,
        List<DxgiAdapterCandidate> rankedHardwareDxgi,
        out string gpuModel,
        out ulong vramTotalBytes)
    {
        var bestReg = regCandidates
            .OrderByDescending(c => c.Tier)
            .ThenByDescending(c => c.VramBytes)
            .FirstOrDefault();

        var bestDxgi = rankedHardwareDxgi.FirstOrDefault();

        if (bestDxgi is not null)
        {
            var matchingReg = regCandidates
                .Where(c => string.Equals(c.Name, bestDxgi.Name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => c.VramBytes)
                .FirstOrDefault();

            if (matchingReg is not null)
            {
                gpuModel = matchingReg.Name;
                vramTotalBytes = matchingReg.VramBytes > 0 ? matchingReg.VramBytes : bestDxgi.VramBytes;
                return;
            }

            gpuModel = bestDxgi.Name;
            vramTotalBytes = bestDxgi.VramBytes > 0 ? bestDxgi.VramBytes : (bestReg?.VramBytes ?? 0UL);
            return;
        }

        if (bestReg is not null)
        {
            gpuModel = bestReg.Name;
            vramTotalBytes = bestReg.VramBytes;
            return;
        }

        gpuModel = string.Empty;
        vramTotalBytes = 0;
    }

    private static List<RegistryGpuCandidate> ReadRegistryGpuCandidates()
    {
        var list = new List<RegistryGpuCandidate>();
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (classKey is null)
            {
                return list;
            }

            foreach (var subName in classKey.GetSubKeyNames())
            {
                if (!int.TryParse(subName, out _))
                {
                    continue;
                }

                try
                {
                    using var sub = classKey.OpenSubKey(subName);
                    if (sub is null)
                    {
                        continue;
                    }

                    var name = ReadRegistryString(sub.GetValue("DriverDesc"));
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        name = ReadRegistryString(sub.GetValue("HardwareInformation.AdapterString"));
                    }

                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    var vramBytes = ParseRegistryMemoryValue(sub.GetValue("HardwareInformation.qwMemorySize"));
                    if (vramBytes == 0)
                    {
                        vramBytes = ParseRegistryMemoryValue(sub.GetValue("HardwareInformation.MemorySize"));
                    }

                    var tier = ClassifyGpuTier(name, vendorId: 0, vramBytes);
                    list.Add(new RegistryGpuCandidate(name, vramBytes, tier));
                }
                catch
                {
                    // Ignore unreadable subkey
                }
            }
        }
        catch
        {
            // Ignore registry read failure
        }

        return list;
    }

    private static unsafe List<DxgiAdapterCandidate> ReadDxgiAdapters()
    {
        var list = new List<DxgiAdapterCandidate>();
        try
        {
            var iid = IidIdxgifactory1;
            if (CreateDXGIFactory1(ref iid, out var factory) != 0 || factory == IntPtr.Zero)
            {
                return list;
            }

            try
            {
                var factoryVtbl = *(IntPtr**)factory;
                var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)factoryVtbl[12];
                for (uint i = 0; ; i++)
                {
                    var adapter = IntPtr.Zero;
                    if (enumAdapters1(factory, i, &adapter) != 0 || adapter == IntPtr.Zero)
                    {
                        break;
                    }

                    try
                    {
                        var adapterVtbl = *(IntPtr**)adapter;
                        var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, DXGI_ADAPTER_DESC1*, int>)adapterVtbl[10];
                        DXGI_ADAPTER_DESC1 desc = default;
                        if (getDesc1(adapter, &desc) != 0)
                        {
                            continue;
                        }

                        char* pDesc = desc.Description;
                        var len = 0;
                        while (len < 128 && pDesc[len] != '\0')
                        {
                            len++;
                        }

                        var name = new string(pDesc, 0, len).Trim();
                        var vramBytes = (ulong)desc.DedicatedVideoMemory;
                        var luidKey = $"luid_0x{unchecked((uint)desc.AdapterLuid.HighPart):x8}_0x{desc.AdapterLuid.LowPart:x8}";
                        var isSoftware = (desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) != 0 ||
                                         desc.VendorId == VendorIdMicrosoft ||
                                         IsVirtualOrBasicName(name);
                        var tier = isSoftware ? 0 : ClassifyGpuTier(name, desc.VendorId, vramBytes);

                        list.Add(new DxgiAdapterCandidate(
                            (int)i,
                            name,
                            desc.VendorId,
                            vramBytes,
                            luidKey,
                            isSoftware,
                            tier));
                    }
                    finally
                    {
                        var adapterVtbl = *(IntPtr**)adapter;
                        ((delegate* unmanaged[Stdcall]<IntPtr, uint>)adapterVtbl[2])(adapter);
                    }
                }
            }
            finally
            {
                var factoryVtbl = *(IntPtr**)factory;
                ((delegate* unmanaged[Stdcall]<IntPtr, uint>)factoryVtbl[2])(factory);
            }
        }
        catch
        {
            // Fall back cleanly to Registry + PDH heuristics
        }

        return list;
    }

    private static string ReadRegistryString(object? raw)
    {
        return raw switch
        {
            string s => s.Trim('\0', ' ', '\t', '\r', '\n'),
            byte[] bytes when bytes.Length >= 2 => Encoding.Unicode.GetString(bytes).Trim('\0', ' ', '\t', '\r', '\n'),
            _ => string.Empty
        };
    }

    private static ulong ParseRegistryMemoryValue(object? raw)
    {
        return raw switch
        {
            long l when l > 0 => (ulong)l,
            ulong ul => ul,
            int i when i != 0 => unchecked((uint)i),
            uint u => u,
            byte[] bytes when bytes.Length >= 8 => BitConverter.ToUInt64(bytes, 0),
            byte[] bytes when bytes.Length >= 4 => BitConverter.ToUInt32(bytes, 0),
            _ => 0
        };
    }

    private static bool IsVirtualOrBasicName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return true;
        }

        return name.Contains("microsoft basic", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("basic render", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("virtual display", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("remote display", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("indirect display", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("mirror", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("citrix", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("parsec", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("spacedesk", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("todesk", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("mumu", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("gameviewer", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("oray", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("sunlogin", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("splashtop", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("teamviewer", StringComparison.OrdinalIgnoreCase);
    }

    private static int ClassifyGpuTier(string name, uint vendorId, ulong vramBytes)
    {
        if (IsVirtualOrBasicName(name) || vendorId == VendorIdMicrosoft)
        {
            return 0;
        }

        // NVIDIA discrete GPUs
        if (vendorId == VendorIdNvidia ||
            name.Contains("nvidia", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("geforce", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("quadro", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("tesla", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("titan", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("rtx", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("gtx", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        // AMD discrete GPUs
        if (name.Contains("radeon rx", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("radeon pro", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("radeon vii", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("firepro", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("instinct", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        // Intel Arc / discrete GPUs
        if (name.Contains("intel", StringComparison.OrdinalIgnoreCase) &&
            (name.Contains("arc", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("xe max", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("flex", StringComparison.OrdinalIgnoreCase)))
        {
            return 3;
        }

        // Any other hardware GPU with >= 2 GiB dedicated VRAM is treated as discrete
        if (vramBytes >= DiscreteVramThresholdBytes)
        {
            return 3;
        }

        // Integrated hardware GPU (AMD Radeon(TM) Graphics, Intel UHD/Iris Xe, etc.)
        return 2;
    }

    public void Dispose()
    {
        var diskQuery = Interlocked.Exchange(ref _diskQuery, IntPtr.Zero);
        _diskReadCounter = IntPtr.Zero;
        _diskWriteCounter = IntPtr.Zero;
        _diskTimeCounter = IntPtr.Zero;
        _diskHasBaseline = false;
        if (diskQuery != IntPtr.Zero)
        {
            PdhCloseQuery(diskQuery);
        }

        Interlocked.Exchange(ref _stagingGpuQuery, null)?.Dispose();
        Interlocked.Exchange(ref _activeGpuQuery, null)?.Dispose();
    }
}
