using System.Diagnostics;
using System.Management;
using System.ServiceProcess;
using Microsoft.Win32;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Security;

namespace WinMon.Workers.SystemInfo;

internal static class SystemCollectors
{
    private const string RunSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string DisabledBackupSubKey = @"SOFTWARE\WindowsMonitor\DisabledRun";

    public static List<PeripheralDeviceDto> SamplePeripherals()
    {
        var list = new List<PeripheralDeviceDto>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, Name, PNPClass, Status FROM Win32_PnPEntity WHERE PNPClass = 'USB' OR PNPClass = 'Bluetooth' OR PNPClass = 'HIDClass' OR PNPClass = 'AudioEndpoint'");
            foreach (ManagementObject obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString();
                if (string.IsNullOrWhiteSpace(name)) continue;

                list.Add(new PeripheralDeviceDto(
                    obj["DeviceID"]?.ToString() ?? string.Empty,
                    name,
                    obj["PNPClass"]?.ToString() ?? "Device",
                    obj["Status"]?.ToString() ?? "OK"));

                if (list.Count >= 80) break;
            }
        }
        catch
        {
            // Ignore WMI query errors
        }
        return list;
    }

    public static List<WindowsServiceDto> SampleServices()
    {
        var list = new List<WindowsServiceDto>();
        try
        {
            foreach (var sc in ServiceController.GetServices().OrderBy(s => s.DisplayName))
            {
                try
                {
                    list.Add(new WindowsServiceDto(
                        sc.ServiceName,
                        sc.DisplayName,
                        sc.Status.ToString(),
                        sc.StartType.ToString(),
                        SafetyPolicy.IsProtectedService(sc.ServiceName)));
                }
                catch
                {
                    // Skip inaccessible service
                }
                finally
                {
                    sc.Dispose();
                }
            }
        }
        catch
        {
            // Ignore
        }
        return list;
    }

    public static bool ControlService(string serviceName, string action, out string error)
    {
        error = string.Empty;
        if (SafetyPolicy.IsProtectedService(serviceName) &&
            !string.Equals(action, "Start", StringComparison.OrdinalIgnoreCase))
        {
            error = $"关键系统服务 {serviceName} 受保护，禁止停止或重启";
            return false;
        }

        try
        {
            using var sc = new ServiceController(serviceName);
            switch (action.ToLowerInvariant())
            {
                case "start":
                    if (sc.Status != ServiceControllerStatus.Running)
                    {
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8));
                    }
                    return true;

                case "stop":
                    if (sc.Status != ServiceControllerStatus.Stopped)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                    }
                    return true;

                case "restart":
                    if (sc.Status == ServiceControllerStatus.Running)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                    }
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8));
                    return true;

                default:
                    error = $"未知服务操作: {action}";
                    return false;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static List<StartupItemDto> SampleStartupItems()
    {
        var items = new List<StartupItemDto>();
        ReadRegistryRun(Registry.CurrentUser, "HKCU", RunSubKey, enabled: true, items);
        ReadRegistryRun(Registry.CurrentUser, "HKCU", DisabledBackupSubKey, enabled: false, items);
        ReadRegistryRun(Registry.LocalMachine, "HKLM", RunSubKey, enabled: true, items);
        ReadRegistryRun(Registry.LocalMachine, "HKLM", DisabledBackupSubKey, enabled: false, items);

        var startupDir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        if (Directory.Exists(startupDir))
        {
            foreach (var file in Directory.GetFiles(startupDir))
            {
                if (file.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                var name = Path.GetFileName(file);
                items.Add(new StartupItemDto($"FOLDER|{name}", name, file, "启动文件夹", true));
            }
        }

        return items;
    }

    public static bool SetStartupItemEnabled(string itemId, bool enabled, out string error)
    {
        error = string.Empty;
        var parts = itemId.Split('|', 2);
        if (parts.Length != 2)
        {
            error = "启动项 ID 无效";
            return false;
        }

        var scope = parts[0];
        var valueName = parts[1];
        if (scope == "FOLDER")
        {
            error = "暂仅支持注册表 Run 启动项启停";
            return false;
        }

        var root = scope == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;
        try
        {
            var srcPath = enabled ? DisabledBackupSubKey : RunSubKey;
            var dstPath = enabled ? RunSubKey : DisabledBackupSubKey;

            using var srcKey = root.OpenSubKey(srcPath, writable: true);
            var val = srcKey?.GetValue(valueName);
            if (val is null)
            {
                error = "未找到目标启动项";
                return false;
            }

            using var dstKey = root.CreateSubKey(dstPath, writable: true);
            dstKey.SetValue(valueName, val);
            srcKey!.DeleteValue(valueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static List<SystemEventItemDto> SampleRecentErrors()
    {
        var list = new List<SystemEventItemDto>();
        ReadLog("System", list, 20);
        ReadLog("Application", list, 20);
        list.Sort((a, b) => b.TimestampUtcMs.CompareTo(a.TimestampUtcMs));
        return list.Take(40).ToList();
    }

    private static void ReadLog(string logName, List<SystemEventItemDto> target, int maxPerLog)
    {
        try
        {
            using var log = new EventLog(logName);
            var count = log.Entries.Count;
            var picked = 0;
            for (var i = count - 1; i >= 0 && picked < maxPerLog && i >= count - 400; i--)
            {
                var e = log.Entries[i];
                if (e.EntryType != EventLogEntryType.Error)
                    continue;

                var msg = (e.Message ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (msg.Length > 180) msg = msg[..180];

                target.Add(new SystemEventItemDto(
                    new DateTimeOffset(e.TimeGenerated.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds(),
                    logName,
                    e.EntryType.ToString(),
                    e.Source,
                    (int)(e.InstanceId & 0xFFFF),
                    msg));
                picked++;
            }
        }
        catch
        {
            // Ignore restricted log access
        }
    }

    private static void ReadRegistryRun(RegistryKey root, string scopeName, string subKeyPath, bool enabled, List<StartupItemDto> items)
    {
        try
        {
            using var key = root.OpenSubKey(subKeyPath);
            if (key is null) return;
            foreach (var name in key.GetValueNames())
            {
                var cmd = key.GetValue(name)?.ToString() ?? string.Empty;
                items.Add(new StartupItemDto($"{scopeName}|{name}", name, cmd, scopeName, enabled));
            }
        }
        catch
        {
            // Ignore inaccessible hive
        }
    }
}
