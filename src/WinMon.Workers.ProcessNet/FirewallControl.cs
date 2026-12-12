using System.Security.Cryptography;
using System.Text;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Security;

namespace WinMon.Workers.ProcessNet;

internal static class FirewallControl
{
    private const int NET_FW_RULE_DIR_OUT = 2;
    private const int NET_FW_ACTION_BLOCK = 0;
    private const int NET_FW_IP_PROTOCOL_ANY = 256;
    private const int NET_FW_PROFILE2_ALL = int.MaxValue;

    public static List<FirewallBlockedAppDto> GetBlockedApps()
    {
        var list = new List<FirewallBlockedAppDto>();
        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (policyType is null) return list;

            dynamic policy = Activator.CreateInstance(policyType)!;
            foreach (dynamic rule in policy.Rules)
            {
                string name = rule.Name ?? string.Empty;
                if (!name.StartsWith(SafetyPolicy.FirewallRulePrefix, StringComparison.Ordinal))
                    continue;

                string app = rule.ApplicationName ?? string.Empty;
                bool enabled = rule.Enabled;
                list.Add(new FirewallBlockedAppDto(name, app, enabled));
            }
        }
        catch
        {
            // Ignore when firewall service unavailable
        }
        return list;
    }

    public static bool SetAppBlock(string exePath, bool block, out string ruleName, out string error)
    {
        error = string.Empty;
        ruleName = BuildRuleName(exePath);

        if (string.IsNullOrWhiteSpace(exePath))
        {
            error = "可执行文件路径无效";
            return false;
        }

        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            var ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule");
            if (policyType is null || ruleType is null)
            {
                error = "Windows 防火墙 COM 接口不可用";
                return false;
            }

            dynamic policy = Activator.CreateInstance(policyType)!;
            dynamic rules = policy.Rules;

            // Remove existing rules matching this name or exePath with our prefix
            var toRemove = new List<string>();
            foreach (dynamic r in rules)
            {
                string existingName = r.Name ?? string.Empty;
                if (!existingName.StartsWith(SafetyPolicy.FirewallRulePrefix, StringComparison.Ordinal))
                    continue;

                string existingApp = r.ApplicationName ?? string.Empty;
                if (string.Equals(existingName, ruleName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(existingApp, exePath, StringComparison.OrdinalIgnoreCase))
                {
                    toRemove.Add(existingName);
                }
            }

            foreach (var name in toRemove)
            {
                rules.Remove(name);
            }

            if (block)
            {
                dynamic newRule = Activator.CreateInstance(ruleType)!;
                newRule.Name = ruleName;
                newRule.Description = "Windows Monitor Application Network Block";
                newRule.ApplicationName = exePath;
                newRule.Direction = NET_FW_RULE_DIR_OUT;
                newRule.Action = NET_FW_ACTION_BLOCK;
                newRule.Protocol = NET_FW_IP_PROTOCOL_ANY;
                newRule.Profiles = NET_FW_PROFILE2_ALL;
                newRule.Enabled = true;
                rules.Add(newRule);
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string BuildRuleName(string exePath)
    {
        var fileName = Path.GetFileNameWithoutExtension(exePath);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(exePath.ToLowerInvariant())))[..8];
        return $"{SafetyPolicy.FirewallRulePrefix}{fileName}_{hash}";
    }
}
