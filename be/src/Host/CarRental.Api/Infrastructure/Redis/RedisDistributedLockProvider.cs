using CarRental.BuildingBlocks.Redis;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CarRental.Api.Infrastructure.Redis;

internal sealed class RedisDistributedLockProvider : IDistributedLockProvider
{
    private const string ReleaseScript =
        "if redis.call(\"get\", KEYS[1]) == ARGV[1] then return redis.call(\"del\", KEYS[1]) else return 0 end";

    private readonly IDatabase _database;
    private readonly string _prefix;
    private readonly RedisCircuitBreaker _circuitBreaker;
    private readonly ILogger<RedisDistributedLockProvider> _logger;
    private readonly TimeProvider _clock;

    public RedisDistributedLockProvider(
        IConnectionMultiplexer multiplexer,
        IOptions<RedisOptions> options,
        RedisCircuitBreaker circuitBreaker,
        ILogger<RedisDistributedLockProvider> logger,
        TimeProvider? clock = null)
    {
        _database = multiplexer.GetDatabase();
        _prefix = RedisCacheService.NormalizePrefix(options.Value.KeyPrefix);
        _circuitBreaker = circuitBreaker;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
    }

    public Task<IDistributedLockHandle?> TryAcquireAsync(
        string key,
        TimeSpan ttl,
        TimeSpan waitTimeout,
        CancellationToken ct = default) =>
        TryAcquireAsync(key, ttl, waitTimeout, failOpen: true, ct);

    public async Task<IDistributedLockHandle?> TryAcquireAsync(
        string key,
        TimeSpan ttl,
        TimeSpan waitTimeout,
        bool failOpen,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (ttl <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(ttl), "Lock TTL must be positive.");

        var normalizedKey = key.StartsWith("lock:", StringComparison.OrdinalIgnoreCase)
            ? key["lock:".Length..]
            : key;
        var fullKey = $"{_prefix}lock:{normalizedKey}";
        var token = Guid.NewGuid().ToString("N");
        var deadline = waitTimeout > TimeSpan.Zero
            ? _clock.GetUtcNow().Add(waitTimeout)
            : DateTimeOffset.MinValue;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            if (!_circuitBreaker.TryEnter(out var isHalfOpenProbe, out var epoch))
                return failOpen ? new NoOpLockHandle(key) : null;

            var settled = false;
            try
            {
                var acquired = await _database.StringSetAsync(fullKey, token, ttl, When.NotExists).WaitAsync(ct);
                _circuitBreaker.RecordSuccess(epoch);
                settled = true;

                if (acquired)
                    return new RedisLockHandle(key, fullKey, token, _database, _circuitBreaker, _logger);
            }
            catch (Exception ex) when (ex is RedisException or RedisTimeoutException)
            {
                _circuitBreaker.RecordFailure(ex, epoch);
                settled = true;

                if (!failOpen)
                {
                    _logger.LogWarning(ex, "Redis lock acquisition failed for key {LockKey}; failing closed and skipping protected work.", key);
                    return null;
                }

                // Fail open so authoritative PostgreSQL constraints/OCC continue serving requests.
                _logger.LogWarning(ex, "Redis lock acquisition failed for key {LockKey}; failing open to database concurrency controls.", key);
                return new NoOpLockHandle(key);
            }
            finally
            {
                if (!settled)
                    _circuitBreaker.RecordCancellation(isHalfOpenProbe, epoch);
            }

            if (waitTimeout <= TimeSpan.Zero || _clock.GetUtcNow() >= deadline)
                return null;

            var delayMs = Random.Shared.Next(40, 91);
            await Task.Delay(delayMs, ct);
        }
    }

    private sealed class RedisLockHandle(
        string key,
        string fullKey,
        string token,
        IDatabase database,
        RedisCircuitBreaker circuitBreaker,
        ILogger logger) : IDistributedLockHandle
    {
        private int _disposed;

        public string Key { get; } = key;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            await circuitBreaker.ExecuteAsync(
                () => database.ScriptEvaluateAsync(
                    ReleaseScript,
                    new RedisKey[] { fullKey },
                    new RedisValue[] { token }),
                ex => logger.LogWarning(ex, "Redis lock release failed for key {LockKey}; lock will expire via TTL.", Key));
        }
    }

    private sealed class NoOpLockHandle(string key) : IDistributedLockHandle
    {
        public string Key { get; } = key;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

