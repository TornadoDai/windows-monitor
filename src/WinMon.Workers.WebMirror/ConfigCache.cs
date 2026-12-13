using WinMon.Contracts.Config;

namespace WinMon.Workers.WebMirror;

internal sealed class ConfigCache
{
    public static readonly TimeSpan DefaultCheckInterval = TimeSpan.FromSeconds(2);

    private readonly string _configPath;
    private readonly TimeSpan _checkInterval;
    private readonly Func<string, AppConfig> _loader;
    private readonly Func<string, DateTime> _getLastWriteTimeUtc;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly object _gate = new();

    private AppConfig? _cached;
    private DateTime _cachedWriteTimeUtc = DateTime.MinValue;
    private DateTimeOffset _lastCheckedUtc = DateTimeOffset.MinValue;

    public ConfigCache(
        string? configPath = null,
        TimeSpan? checkInterval = null,
        Func<string, AppConfig>? loader = null,
        Func<string, DateTime>? getLastWriteTimeUtc = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        _configPath = configPath ?? ConfigStore.GetConfigPath();
        _checkInterval = checkInterval ?? DefaultCheckInterval;
        if (_checkInterval < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(checkInterval));
        }

        _loader = loader ?? (p => ConfigStore.LoadOrCreate(p));
        _getLastWriteTimeUtc = getLastWriteTimeUtc ?? SafeGetLastWriteTimeUtc;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public AppConfig GetCurrent()
    {
        lock (_gate)
        {
            var now = _utcNow();
            if (_cached is null)
            {
                return ReloadLocked(now);
            }

            if (now - _lastCheckedUtc < _checkInterval)
            {
                return _cached;
            }

            _lastCheckedUtc = now;
            var currentWriteTime = _getLastWriteTimeUtc(_configPath);
            if (currentWriteTime != _cachedWriteTimeUtc)
            {
                return ReloadLocked(now);
            }

            return _cached;
        }
    }

    public AppConfig ForceReload()
    {
        lock (_gate)
        {
            return ReloadLocked(_utcNow());
        }
    }

    private AppConfig ReloadLocked(DateTimeOffset now)
    {
        var loaded = _loader(_configPath);
        _cached = loaded;
        _cachedWriteTimeUtc = _getLastWriteTimeUtc(_configPath);
        _lastCheckedUtc = now;
        return loaded;
    }

    private static DateTime SafeGetLastWriteTimeUtc(string path)
    {
        try
        {
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        }
        catch
        {
            return DateTime.MinValue;
        }
    }
}
