using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.SystemInfo;

internal static class PowerBatteryCollector
{
    private const uint ACCESS_SCHEME = 16;
    private const uint ERROR_NO_MORE_ITEMS = 259;

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr UserRootPowerKey, out IntPtr ActivePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr UserRootPowerKey, ref Guid SchemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(
        IntPtr RootPowerKey, IntPtr SchemeGuid, IntPtr SubGroupOfPowerSettingsGuid,
        uint AccessFlags, uint Index, IntPtr Buffer, ref uint BufferSize);

    [DllImport("powrprof.dll", CharSet = CharSet.Unicode)]
    private static extern uint PowerReadFriendlyName(
        IntPtr RootPowerKey, ref Guid SchemeGuid, IntPtr SubGroupOfPowerSettingsGuid,
        IntPtr PowerSettingGuid, IntPtr Buffer, ref uint BufferSize);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static (BatteryStatusDto Battery, List<PowerPlanDto> Plans) Sample()
    {
        var activeGuid = GetActivePlanGuid();
        var plans = EnumeratePlans(activeGuid);
        var activeName = plans.FirstOrDefault(p => p.IsActive)?.Name ?? "未知计划";

        GetSystemPowerStatus(out var sps);
        var hasBattery = (sps.BatteryFlag & 128) == 0 && sps.BatteryFlag != 255 && sps.BatteryLifePercent <= 100;
        var isCharging = (sps.BatteryFlag & 8) != 0;
        var lineStatus = sps.ACLineStatus switch
        {
            1 => "交流供电",
            0 => "电池供电",
            _ => "未知"
        };

        double? healthPct = null;
        double? chargeRate = null;
        if (hasBattery)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT DesignCapacity, FullChargeCapacity FROM Win32_Battery");
                foreach (ManagementObject obj in searcher.Get())
                {
                    var design = Convert.ToDouble(obj["DesignCapacity"] ?? 0);
                    var full = Convert.ToDouble(obj["FullChargeCapacity"] ?? 0);
                    if (design > 0 && full > 0)
                    {
                        healthPct = Math.Round(Math.Clamp(full * 100.0 / design, 0, 100), 1);
                    }
                    break;
                }
            }
            catch { }
        }

        var battery = new BatteryStatusDto(
            hasBattery,
            hasBattery ? sps.BatteryLifePercent : 100,
            isCharging,
            lineStatus,
            chargeRate,
            healthPct,
            activeGuid.ToString(),
            activeName);

        return (battery, plans);
    }

    public static bool SetActivePlan(string guidText, out string error)
    {
        error = string.Empty;
        if (!Guid.TryParse(guidText, out var guid))
        {
            error = "无效的电源计划 GUID";
            return false;
        }

        var rc = PowerSetActiveScheme(IntPtr.Zero, ref guid);
        if (rc != 0)
        {
            error = $"PowerSetActiveScheme 失败 ({rc})";
            return false;
        }
        return true;
    }

    private static Guid GetActivePlanGuid()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var ptr) == 0 && ptr != IntPtr.Zero)
        {
            try
            {
                return Marshal.PtrToStructure<Guid>(ptr);
            }
            finally
            {
                LocalFree(ptr);
            }
        }
        return Guid.Empty;
    }

    private static List<PowerPlanDto> EnumeratePlans(Guid activeGuid)
    {
        var list = new List<PowerPlanDto>();
        uint idx = 0;
        var guidSize = (uint)Marshal.SizeOf<Guid>();
        var buf = Marshal.AllocHGlobal((int)guidSize);
        try
        {
            while (true)
            {
                var size = guidSize;
                var rc = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ACCESS_SCHEME, idx, buf, ref size);
                if (rc == ERROR_NO_MORE_ITEMS) break;
                if (rc != 0) break;

                var g = Marshal.PtrToStructure<Guid>(buf);
                var name = ReadPlanName(g);
                list.Add(new PowerPlanDto(g.ToString(), name, g == activeGuid));
                idx++;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
        return list;
    }

    private static string ReadPlanName(Guid schemeGuid)
    {
        uint size = 0;
        _ = PowerReadFriendlyName(IntPtr.Zero, ref schemeGuid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
        if (size == 0) return schemeGuid.ToString();

        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PowerReadFriendlyName(IntPtr.Zero, ref schemeGuid, IntPtr.Zero, IntPtr.Zero, buf, ref size) == 0)
            {
                return Marshal.PtrToStringUni(buf)?.TrimEnd('\0') ?? schemeGuid.ToString();
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
        return schemeGuid.ToString();
    }
}
