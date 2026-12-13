namespace WinMon.Workers.WebMirror;

internal sealed class AuthRateLimiter
{
    public const int DefaultMaxFailedAttempts = 10;
    public const int DefaultWindowSeconds = 60;
    public const int DefaultMaxTrackedIps = 1024;

    private sealed class IpBucket
    {
        public Queue<DateTimeOffset> Failures { get; } = new();
        public DateTimeOffset LastSeenUtc { get; set; }
    }

    private readonly int _maxFailedAttempts;
    private readonly TimeSpan _window;
    private readonly int _maxTrackedIps;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly object _gate = new();
    private readonly Dictionary<string, IpBucket> _buckets = new(StringComparer.Ordinal);

    public AuthRateLimiter(
        int maxFailedAttempts = DefaultMaxFailedAttempts,
        TimeSpan? window = null,
        int maxTrackedIps = DefaultMaxTrackedIps,
        Func<DateTimeOffset>? utcNow = null)
    {
        if (maxFailedAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFailedAttempts));
        }

        if (maxTrackedIps <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxTrackedIps));
        }

        var resolvedWindow = window ?? TimeSpan.FromSeconds(DefaultWindowSeconds);
        if (resolvedWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window));
        }

        _maxFailedAttempts = maxFailedAttempts;
        _window = resolvedWindow;
        _maxTrackedIps = maxTrackedIps;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public int TrackedIpCount
    {
        get
        {
            lock (_gate)
            {
                return _buckets.Count;
            }
        }
    }

    public bool IsBlocked(string? ipKey, out int retryAfterSeconds)
    {
        var key = NormalizeKey(ipKey);
        var now = _utcNow();

        lock (_gate)
        {
            if (!_buckets.TryGetValue(key, out var bucket))
            {
                retryAfterSeconds = 0;
                return false;
            }

            PruneExpired(bucket, now);
            if (bucket.Failures.Count == 0)
            {
                _buckets.Remove(key);
                retryAfterSeconds = 0;
                return false;
            }

            if (bucket.Failures.Count >= _maxFailedAttempts)
            {
                retryAfterSeconds = ComputeRetryAfterSeconds(bucket.Failures.Peek(), now);
                return true;
            }

            retryAfterSeconds = 0;
            return false;
        }
    }

    public bool RecordFailure(string? ipKey, out int retryAfterSeconds)
    {
        var key = NormalizeKey(ipKey);
        var now = _utcNow();

        lock (_gate)
        {
            if (!_buckets.TryGetValue(key, out var bucket))
            {
                EnsureCapacityLocked(now);
                bucket = new IpBucket { LastSeenUtc = now };
                _buckets[key] = bucket;
            }

            PruneExpired(bucket, now);
            bucket.LastSeenUtc = now;

            if (bucket.Failures.Count < _maxFailedAttempts)
            {
                bucket.Failures.Enqueue(now);
            }

            if (bucket.Failures.Count >= _maxFailedAttempts)
            {
                retryAfterSeconds = ComputeRetryAfterSeconds(bucket.Failures.Peek(), now);
                return true;
            }

            retryAfterSeconds = 0;
            return false;
        }
    }

    public void RecordSuccess(string? ipKey)
    {
        var key = NormalizeKey(ipKey);
        lock (_gate)
        {
            _buckets.Remove(key);
        }
    }

    private void PruneExpired(IpBucket bucket, DateTimeOffset now)
    {
        var cutoff = now - _window;
        while (bucket.Failures.Count > 0 && bucket.Failures.Peek() <= cutoff)
        {
            bucket.Failures.Dequeue();
        }
    }

    private int ComputeRetryAfterSeconds(DateTimeOffset oldestFailureUtc, DateTimeOffset now)
    {
        var remaining = (oldestFailureUtc + _window) - now;
        return Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
    }

    private void EnsureCapacityLocked(DateTimeOffset now)
    {
        if (_buckets.Count < _maxTrackedIps)
        {
            return;
        }

        // First evict all fully expired IP entries.
        List<string>? expired = null;
        foreach (var kv in _buckets)
        {
            PruneExpired(kv.Value, now);
            if (kv.Value.Failures.Count == 0)
            {
                expired ??= new List<string>();
                expired.Add(kv.Key);
            }
        }

        if (expired is not null)
        {
            foreach (var key in expired)
            {
                _buckets.Remove(key);
            }
        }

        // If still at capacity, evict the least-recently-active IP to keep memory strictly bounded.
        while (_buckets.Count >= _maxTrackedIps)
        {
            string? oldestKey = null;
            var oldestTime = DateTimeOffset.MaxValue;
            foreach (var kv in _buckets)
            {
                if (kv.Value.LastSeenUtc < oldestTime)
                {
                    oldestTime = kv.Value.LastSeenUtc;
                    oldestKey = kv.Key;
                }
            }

            if (oldestKey is null)
            {
                break;
            }

            _buckets.Remove(oldestKey);
        }
    }

    private static string NormalizeKey(string? ipKey)
        => string.IsNullOrWhiteSpace(ipKey) ? "unknown" : ipKey.Trim();
}
