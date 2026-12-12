using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.CorePerf;

internal sealed class CpuCollector
{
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

    private readonly int _coreCount = Math.Min(Environment.ProcessorCount, IpcConstants.CorePerfMaxCores);
    private readonly SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[] _prev;
    private readonly SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[] _curr;
    private bool _hasPrev;

    public string CpuModel { get; }

    public CpuCollector()
    {
        _prev = new SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[_coreCount];
        _curr = new SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[_coreCount];
        CpuModel = ReadCpuBrandString();
        PrimeBaseline();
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

        snapshot.CpuFrequencyMhz = ReadAverageFrequencyMhz();
    }

    private float ReadAverageFrequencyMhz()
    {
        var structSize = Marshal.SizeOf<PROCESSOR_POWER_INFORMATION>();
        var totalSize = structSize * _coreCount;
        var buf = Marshal.AllocHGlobal(totalSize);
        try
        {
            if (CallNtPowerInformation(11, IntPtr.Zero, 0, buf, totalSize) == 0)
            {
                double sum = 0;
                for (var i = 0; i < _coreCount; i++)
                {
                    var info = Marshal.PtrToStructure<PROCESSOR_POWER_INFORMATION>(buf + i * structSize);
                    sum += info.CurrentMhz;
                }
                return (float)(sum / _coreCount);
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
        return 0f;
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
}
