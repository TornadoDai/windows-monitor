using System.Diagnostics;
using System.Runtime.InteropServices;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Security;

namespace WinMon.Workers.ProcessNet;

internal static class MemoryCleaner
{
    private const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
    private const uint TOKEN_QUERY = 0x0008;
    private const uint SE_PRIVILEGE_ENABLED = 0x00000002;
    private const int SystemMemoryListInformation = 80;
    private const int MemoryPurgeStandbyList = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LookupPrivilegeValueW(string? lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr TokenHandle, bool DisableAllPrivileges, ref TOKEN_PRIVILEGES NewState,
        uint BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int SystemInformationClass, IntPtr SystemInformation, int SystemInformationLength);

    public static CleanMemoryResultDto CleanAll()
    {
        var trimmed = 0;
        long freed = 0;

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (SafetyPolicy.IsProtectedProcess(proc.Id, proc.ProcessName))
                    continue;

                var before = proc.WorkingSet64;
                if (EmptyWorkingSet(proc.Handle))
                {
                    proc.Refresh();
                    var after = proc.WorkingSet64;
                    if (before > after)
                        freed += (before - after);
                    trimmed++;
                }
            }
            catch
            {
                // Skip protected or inaccessible processes
            }
            finally
            {
                proc.Dispose();
            }
        }

        var standbyPurged = PurgeStandbyList();
        var msg = standbyPurged
            ? $"已修剪 {trimmed} 个进程工作集并清理系统备用内存"
            : $"已修剪 {trimmed} 个进程工作集";

        return new CleanMemoryResultDto(trimmed, freed, standbyPurged, msg);
    }

    private static bool PurgeStandbyList()
    {
        TryEnablePrivilege("SeProfileSingleProcessPrivilege");
        var ptr = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            Marshal.WriteInt32(ptr, MemoryPurgeStandbyList);
            var status = NtSetSystemInformation(SystemMemoryListInformation, ptr, sizeof(int));
            return status == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    private static void TryEnablePrivilege(string privilegeName)
    {
        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out var token))
            return;

        try
        {
            if (!LookupPrivilegeValueW(null, privilegeName, out var luid))
                return;

            var tp = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = SE_PRIVILEGE_ENABLED
            };
            AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            CloseHandle(token);
        }
    }
}
