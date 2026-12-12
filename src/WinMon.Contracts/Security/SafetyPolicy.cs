namespace WinMon.Contracts.Security;

public static class SafetyPolicy
{
    public const string FirewallRulePrefix = "WinMon_Block_";

    public static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System",
        "Idle",
        "Registry",
        "smss",
        "csrss",
        "wininit",
        "services",
        "lsass",
        "winlogon",
        "fontdrvhost",
        "dwm",
        "Memory Compression",
        "Secure System",
        "WinMon.Supervisor"
    };

    public static readonly HashSet<string> ProtectedServiceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs",
        "DcomLaunch",
        "LSM",
        "SamSs",
        "EventLog",
        "WinDefend",
        "BFE",
        "MpsSvc",
        "PlugPlay",
        "Power",
        "ProfSvc"
    };

    public static bool IsProtectedProcess(int pid, string? name)
    {
        if (pid <= 4)
            return true;
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var normalized = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? name[..^4]
            : name;

        return ProtectedProcessNames.Contains(normalized);
    }

    public static bool IsProtectedService(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        return ProtectedServiceNames.Contains(name.Trim());
    }
}
