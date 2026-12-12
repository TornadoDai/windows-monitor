using System.Text.Json;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;

namespace WinMon.Contracts.Audit;

public sealed record AuditEntryDto(
    long TimestampUtcMs,
    string Actor,
    string ActionType,
    string Target,
    string Detail,
    string Result);

public static class AuditTrail
{
    private static readonly object LocalGate = new();

    public static string GetAuditLogPath(string? overrideDir = null)
    {
        var dir = overrideDir ?? ConfigStore.GetConfigDirectory();
        return Path.Combine(dir, "audit_logs.jsonl");
    }

    public static void Record(
        string actor,
        string actionType,
        string target,
        string detail,
        string result,
        string? overrideDir = null)
    {
        var entry = new AuditEntryDto(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            actor,
            actionType,
            target,
            detail,
            result);

        var path = GetAuditLogPath(overrideDir);
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var line = JsonSerializer.Serialize(entry, WinMonJsonContext.Default.AuditEntryDto) + Environment.NewLine;

        lock (LocalGate)
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    using var sw = new StreamWriter(fs);
                    sw.Write(line);
                    return;
                }
                catch (IOException) when (attempt < 4)
                {
                    Thread.Sleep(25);
                }
            }
        }
    }

    public static IReadOnlyList<AuditEntryDto> ReadRecent(int limit = 200, string? overrideDir = null)
    {
        var path = GetAuditLogPath(overrideDir);
        if (!File.Exists(path))
        {
            return [];
        }

        var list = new List<AuditEntryDto>();
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs);
            string? line;
            while ((line = sr.ReadLine()) is not null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var item = JsonSerializer.Deserialize(line, WinMonJsonContext.Default.AuditEntryDto);
                    if (item is not null)
                    {
                        list.Add(item);
                    }
                }
                catch
                {
                    // Skip malformed line
                }
            }
        }
        catch
        {
            return list;
        }

        list.Reverse();
        if (list.Count > limit)
        {
            list.RemoveRange(limit, list.Count - limit);
        }
        return list;
    }
}
