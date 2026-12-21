using System.Collections.Concurrent;

namespace CarRental.Api.Infrastructure.RateLimiting;

internal sealed class InMemoryRateLimiter : IRateLimiter
{
    internal const int MaxBuckets = 10_000;
    private const int SweepInterval = 256;

    private sealed class BucketState
    {
        public int Count;
        public DateTimeOffset WindowExpiresAt;
        public readonly object Sync = new();
    }

    private readonly ConcurrentDictionary<string, BucketState> _buckets = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;
    private readonly int _maxBuckets;
    private int _checkCounter;
    private int _sweeping;

    public InMemoryRateLimiter(TimeProvider? clock = null, int maxBuckets = MaxBuckets)
    {
        _clock = clock ?? TimeProvider.System;
        _maxBuckets = Math.Max(1, maxBuckets);
    }

    public int BucketCount => _buckets.Count;

    public Task<RateLimitDecision> CheckAsync(
        string policyName,
        string partitionKey,
        int permitLimit,
        TimeSpan window,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policyName);
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ct.ThrowIfCancellationRequested();

        if (permitLimit <= 0 || window <= TimeSpan.Zero)
            return Task.FromResult(new RateLimitDecision(true, Math.Max(0, permitLimit), Math.Max(0, permitLimit), 0));

        var now = _clock.GetUtcNow();
        var count = Interlocked.Increment(ref _checkCounter);
        if ((count & (SweepInterval - 1)) == 0 || _buckets.Count >= _maxBuckets)
        {
            EvictExpiredOrExcess(now);
        }

        var key = $"rl:{policyName}:{partitionKey}";
        var bucket = _buckets.GetOrAdd(key, _ => new BucketState());

        lock (bucket.Sync)
        {
            if (now >= bucket.WindowExpiresAt)
            {
                bucket.Count = 1;
                bucket.WindowExpiresAt = now.Add(window);
            }
            else
            {
                bucket.Count++;
            }

            var isAllowed = bucket.Count <= permitLimit;
            var remaining = Math.Max(0, permitLimit - Math.Min(bucket.Count, permitLimit));
            var retryAfter = Math.Max(1, (int)Math.Ceiling((bucket.WindowExpiresAt - now).TotalSeconds));

            return Task.FromResult(new RateLimitDecision(isAllowed, permitLimit, remaining, retryAfter));
        }
    }

    public void Clear() => _buckets.Clear();

    private void EvictExpiredOrExcess(DateTimeOffset now)
    {
        if (Interlocked.CompareExchange(ref _sweeping, 1, 0) != 0)
            return;

        try
        {
            foreach (var entry in _buckets)
            {
                DateTimeOffset expiresAt;
                lock (entry.Value.Sync)
                {
                    expiresAt = entry.Value.WindowExpiresAt;
                }

                if (expiresAt <= now)
                {
                    _buckets.TryRemove(entry.Key, out _);
                }
            }

            var currentCount = _buckets.Count;
            if (currentCount < _maxBuckets)
                return;

            var targetCount = Math.Max(1, _maxBuckets * 3 / 4);
            var toRemove = currentCount - targetCount;
            if (toRemove <= 0)
                return;

            var candidates = _buckets
                .Select(kv =>
                {
                    lock (kv.Value.Sync)
                    {
                        return (kv.Key, kv.Value.WindowExpiresAt);
                    }
                })
                .OrderBy(item => item.WindowExpiresAt)
                .Take(toRemove)
                .ToList();

            foreach (var candidate in candidates)
            {
                _buckets.TryRemove(candidate.Key, out _);
            }
        }
        finally
        {
            Volatile.Write(ref _sweeping, 0);
        }
    }
}
