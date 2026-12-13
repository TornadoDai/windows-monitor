using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.CorePerf;

internal sealed class CpuCollector : IDisposable
{
    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const double MinValidFrequencyMhz = 400.0;
    private const double MaxValidFrequencyMhz = 8500.0;

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION
    {
        public long IdleTime;
        public long KernelTime;
        public long UserTime;
        public long DpcTime;
        public long InterruptTime;
        public uint InterruptCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESSOR_POWER_INFORMATION
    {
        public uint Number;
        public uint MaxMhz;
        public uint CurrentMhz;
        public uint MhzLimit;
        public uint MaxIdleState;
        public uint CurrentIdleState;
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct PDH_FMT_COUNTERVALUE
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(
        int systemInformationClass,
        IntPtr systemInformation,
        int systemInformationLength,
        out int returnLength);

    [DllImport("powrprof.dll")]
    private static extern uint CallNtPowerInformation(
        int informationLevel,
        IntPtr inputBuffer,
        int inputBufferLength,
        IntPtr outputBuffer,
        int outputBufferLength);

    [DllImport("pdh.dll")]
    private static extern uint PdhOpenQueryW(IntPtr szDataSource, IntPtr dwUserData, out IntPtr phQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr hQuery);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr hCounter, uint dwFormat, out uint lpdwType, out PDH_FMT_COUNTERVALUE pValue);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr hQuery);

    private readonly int _coreCount = Math.Min(Environment.ProcessorCount, IpcConstants.CorePerfMaxCores);
    private readonly SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[] _prev;
    private readonly SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[] _curr;
    private bool _hasPrev;

    private IntPtr _perfQuery;
    private IntPtr _perfCounter;
    private bool _perfHasBaseline;
    private float _nominalBaseMhz;

    public string CpuModel { get; }

    public CpuCollector()
    {
        _prev = new SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[_coreCount];
        _curr = new SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[_coreCount];
        CpuModel = ReadCpuBrandString();
        _nominalBaseMhz = DetectNominalBaseMhz();
        InitializePerfCounter();
        PrimeBaseline();
    }

    private void InitializePerfCounter()
    {
        try
        {
            if (PdhOpenQueryW(IntPtr.Zero, IntPtr.Zero, out var query) != 0 || query == IntPtr.Zero)
            {
                return;
            }

            if (PdhAddEnglishCounterW(query, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out var counter) != 0 ||
                counter == IntPtr.Zero)
            {
                PdhCloseQuery(query);
                return;
            }

            _perfQuery = query;
            _perfCounter = counter;
            _perfHasBaseline = PdhCollectQueryData(_perfQuery) == 0;
        }
        catch
        {
            Dispose();
        }
    }

    private void PrimeBaseline()
    {
        var structSize = Marshal.SizeOf<SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>();
        var totalSize = structSize * _coreCount;
        var buf = Marshal.AllocHGlobal(totalSize);
        try
        {
            if (NtQuerySystemInformation(8, buf, totalSize, out _) == 0)
            {
                for (var i = 0; i < _coreCount; i++)
                {
                    _prev[i] = Marshal.PtrToStructure<SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>(buf + i * structSize);
                }
                _hasPrev = true;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    public unsafe void Sample(ref CorePerfSnapshot snapshot, out float[] perCoreLoads)
    {
        perCoreLoads = new float[_coreCount];
        var structSize = Marshal.SizeOf<SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>();
        var totalSize = structSize * _coreCount;
        var buf = Marshal.AllocHGlobal(totalSize);
        try
        {
            var status = NtQuerySystemInformation(8, buf, totalSize, out _);
            if (status == 0)
            {
                for (var i = 0; i < _coreCount; i++)
                {
                    _curr[i] = Marshal.PtrToStructure<SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>(buf + i * structSize);
                }

                if (_hasPrev)
                {
                    double sumTotal = 0;
                    double sumKernel = 0;
                    double sumUser = 0;

                    for (var i = 0; i < _coreCount; i++)
                    {
                        var idle = _curr[i].IdleTime - _prev[i].IdleTime;
                        var kernelTotal = _curr[i].KernelTime - _prev[i].KernelTime;
                        var user = _curr[i].UserTime - _prev[i].UserTime;
                        // KernelTime includes IdleTime on Windows
                        var kernelOnly = Math.Max(0, kernelTotal - idle);
                        var total = kernelOnly + user + idle;
                        if (total > 0)
                        {
                            var busyPct = (float)Math.Clamp(((kernelOnly + user) / (double)total) * 100.0, 0.0, 100.0);
                            var kernelPct = (float)Math.Clamp((kernelOnly / (double)total) * 100.0, 0.0, 100.0);
                            var userPct = (float)Math.Clamp((user / (double)total) * 100.0, 0.0, 100.0);

                            perCoreLoads[i] = busyPct;
                            snapshot.CoreLoads[i] = busyPct;
                            sumTotal += busyPct;
                            sumKernel += kernelPct;
                            sumUser += userPct;
                        }
                    }

                    snapshot.CoreCount = _coreCount;
                    snapshot.CpuTotalPercent = (float)(sumTotal / _coreCount);
                    snapshot.CpuKernelPercent = (float)(sumKernel / _coreCount);
                    snapshot.CpuUserPercent = (float)(sumUser / _coreCount);
                }

                Array.Copy(_curr, _prev, _coreCount);
                _hasPrev = true;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }

        snapshot.CpuFrequencyMhz = ReadRealTimeBoostFrequencyMhz();
    }

    private float ReadRealTimeBoostFrequencyMhz()
    {
        if (_perfQuery != IntPtr.Zero && _perfCounter != IntPtr.Zero)
        {
            try
            {
                if (PdhCollectQueryData(_perfQuery) == 0)
                {
                    if (_perfHasBaseline)
                    {
                        if (PdhGetFormattedCounterValue(_perfCounter, PDH_FMT_DOUBLE, out _, out var val) == 0 &&
                            val.CStatus <= 1 &&
                            double.IsFinite(val.DoubleValue) &&
                            val.DoubleValue > 0.0)
                        {
                            var baseMhz = _nominalBaseMhz;
                            if (baseMhz <= 0f)
                            {
                                baseMhz = DetectNominalBaseMhz();
                                if (baseMhz > 0f)
                                {
                                    _nominalBaseMhz = baseMhz;
                                }
                            }

                            if (baseMhz > 0f)
                            {
                                var effectiveMhz = baseMhz * (val.DoubleValue / 100.0);
                                return (float)Math.Clamp(effectiveMhz, MinValidFrequencyMhz, MaxValidFrequencyMhz);
                            }
                        }
                    }
                    else
                    {
                        _perfHasBaseline = true;
                    }
                }
            }
            catch
            {
                // Fall back to CallNtPowerInformation below
            }
        }

        return ReadFallbackPowerFrequencyMhz();
    }

    private float ReadFallbackPowerFrequencyMhz()
    {
        if (ReadPowerInformationMhz(out var maxMhz, out var currentMhz))
        {
            if (_nominalBaseMhz <= 0f && maxMhz > 0f)
            {
                _nominalBaseMhz = maxMhz;
            }

            var raw = currentMhz > 0f ? currentMhz : maxMhz;
            if (raw > 0f)
            {
                return (float)Math.Clamp(raw, MinValidFrequencyMhz, MaxValidFrequencyMhz);
            }
        }

        return _nominalBaseMhz > 0f
            ? (float)Math.Clamp(_nominalBaseMhz, MinValidFrequencyMhz, MaxValidFrequencyMhz)
            : 0f;
    }

    private float DetectNominalBaseMhz()
    {
        if (ReadPowerInformationMhz(out var maxMhz, out var currentMhz))
        {
            if (maxMhz > 0f)
            {
                return maxMhz;
            }

            var regMhz = ReadRegistryBaseFrequencyMhz();
            if (regMhz > 0f)
            {
                return regMhz;
            }

            return currentMhz;
        }

        return ReadRegistryBaseFrequencyMhz();
    }

    private bool ReadPowerInformationMhz(out float avgMaxMhz, out float avgCurrentMhz)
    {
        avgMaxMhz = 0f;
        avgCurrentMhz = 0f;

        if (_coreCount <= 0)
        {
            return false;
        }

        var structSize = Marshal.SizeOf<PROCESSOR_POWER_INFORMATION>();
        var totalSize = structSize * _coreCount;
        var buf = Marshal.AllocHGlobal(totalSize);
        try
        {
            if (CallNtPowerInformation(11, IntPtr.Zero, 0, buf, totalSize) == 0)
            {
                double sumMax = 0;
                double sumCurrent = 0;
                for (var i = 0; i < _coreCount; i++)
                {
                    var info = Marshal.PtrToStructure<PROCESSOR_POWER_INFORMATION>(buf + i * structSize);
                    sumMax += info.MaxMhz;
                    sumCurrent += info.CurrentMhz;
                }

                avgMaxMhz = (float)(sumMax / _coreCount);
                avgCurrentMhz = (float)(sumCurrent / _coreCount);
                return avgMaxMhz > 0f || avgCurrentMhz > 0f;
            }
        }
        catch
        {
            // Ignore
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }

        return false;
    }

    private static float ReadRegistryBaseFrequencyMhz()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var raw = key?.GetValue("~MHz");
            return raw switch
            {
                int i when i > 0 => i,
                uint u when u > 0 => u,
                long l when l > 0 => l,
                _ => 0f
            };
        }
        catch
        {
            return 0f;
        }
    }

    private static string ReadCpuBrandString()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return key?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? "Windows Processor";
        }
        catch
        {
            return "Windows Processor";
        }
    }

    public void Dispose()
    {
        var query = Interlocked.Exchange(ref _perfQuery, IntPtr.Zero);
        _perfCounter = IntPtr.Zero;
        _perfHasBaseline = false;
        if (query != IntPtr.Zero)
        {
            PdhCloseQuery(query);
        }
    }
}
