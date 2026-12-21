using System.Collections.Concurrent;
using System.Globalization;
using CarRental.BuildingBlocks.Auth;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CarRental.Api.Infrastructure.Redis;

internal sealed class RedisTokenRevocationStore : ITokenRevocationStore
{
    private const int MaxLocalEntries = 10_000;
    private static readonly TimeSpan LocalReadCacheTtl = TimeSpan.FromMinutes(5);
    private const long UnixSecondsThreshold = 10_000_000_000L;

    private readonly IDatabase _database;
    private readonly string _prefix;
    private readonly RedisCircuitBreaker _circuitBreaker;
    private readonly ILogger<RedisTokenRevocationStore> _logger;
    private readonly TimeProvider _clock;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _localRevokedJtis = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, (DateTimeOffset ValidAfter, DateTimeOffset CacheExpiresAt)> _localValidAfter = new();

    public RedisTokenRevocationStore(
        IConnectionMultiplexer multiplexer,
        IOptions<RedisOptions> options,
        RedisCircuitBreaker circuitBreaker,
        ILogger<RedisTokenRevocationStore> logger,
        TimeProvider? clock = null)
    {
        _database = multiplexer.GetDatabase();
        _prefix = RedisCacheService.NormalizePrefix(options.Value.KeyPrefix);
        _circuitBreaker = circuitBreaker;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
    }

    public Task RevokeJtiAsync(string jti, TimeSpan ttl, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jti);
        ct.ThrowIfCancellationRequested();

        if (ttl <= TimeSpan.Zero)
            return Task.CompletedTask;

        RememberLocalJti(jti, _clock.GetUtcNow().Add(ttl));

        return _circuitBreaker.ExecuteAsync(
            () => _database.StringSetAsync(BuildJtiKey(jti), "1", ttl).WaitAsync(ct),
            ex => _logger.LogWarning(ex, "Redis JTI revocation failed for {Jti}; retained in local fallback cache.", jti));
    }

    public async Task<bool> IsJtiRevokedAsync(string jti, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jti);
        ct.ThrowIfCancellationRequested();

        var redisFailed = false;
        var result = await _circuitBreaker.ExecuteAsync(
            () => _database.KeyExistsAsync(BuildJtiKey(jti)).WaitAsync(ct),
            () =>
            {
                redisFailed = true;
                return false;
            },
            ex =>
            {
                redisFailed = true;
                _logger.LogWarning(ex, "Redis JTI revocation check failed for {Jti}; consulting local fallback cache.", jti);
            });

        if (result)
        {
            RememberLocalJti(jti, _clock.GetUtcNow().Add(LocalReadCacheTtl));
            return true;
        }

        if (redisFailed)
            return IsLocallyRevoked(jti);

        return false;
    }

    public Task SetTokensValidAfterAsync(
        Guid userId,
        DateTimeOffset validAfter,
        TimeSpan ttl,
        CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("User ID cannot be empty.", nameof(userId));

        ct.ThrowIfCancellationRequested();

        if (ttl <= TimeSpan.Zero)
            return Task.CompletedTask;

        RememberLocalValidAfter(userId, validAfter, _clock.GetUtcNow().Add(ttl));

        var epochMilliseconds = validAfter.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        return _circuitBreaker.ExecuteAsync(
            () => _database.StringSetAsync(BuildValidAfterKey(userId), epochMilliseconds, ttl).WaitAsync(ct),
            ex => _logger.LogWarning(ex, "Redis tokens_valid_after update failed for user {UserId}; retained in local fallback cache.", userId));
    }

    public async Task<DateTimeOffset?> GetTokensValidAfterAsync(Guid userId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var redisFailed = false;
        var value = await _circuitBreaker.ExecuteAsync(
            () => _database.StringGetAsync(BuildValidAfterKey(userId)).WaitAsync(ct),
            () =>
            {
                redisFailed = true;
                return RedisValue.Null;
            },
            ex =>
            {
                redisFailed = true;
                _logger.LogWarning(ex, "Redis tokens_valid_after check failed for user {UserId}; consulting local fallback cache.", userId);
            });

        if (value.HasValue && long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawEpoch))
        {
            var validAfter = rawEpoch < UnixSecondsThreshold
                ? DateTimeOffset.FromUnixTimeSeconds(rawEpoch)
                : DateTimeOffset.FromUnixTimeMilliseconds(rawEpoch);

            RememberLocalValidAfter(userId, validAfter, _clock.GetUtcNow().Add(LocalReadCacheTtl));
            return validAfter;
        }

        if (redisFailed)
            return GetLocalValidAfter(userId);

        return null;
    }

    private void RememberLocalJti(string jti, DateTimeOffset expiresAt)
    {
        if (_localRevokedJtis.Count >= MaxLocalEntries)
        {
            var now = _clock.GetUtcNow();
            foreach (var pair in _localRevokedJtis)
            {
                if (pair.Value <= now)
                    _localRevokedJtis.TryRemove(pair);
            }

            if (_localRevokedJtis.Count >= MaxLocalEntries)
                return;
        }

        _localRevokedJtis[jti] = expiresAt;
    }

    private bool IsLocallyRevoked(string jti)
    {
        if (!_localRevokedJtis.TryGetValue(jti, out var expiresAt))
            return false;

        if (expiresAt <= _clock.GetUtcNow())
        {
            _localRevokedJtis.TryRemove(new KeyValuePair<string, DateTimeOffset>(jti, expiresAt));
            return false;
        }

        return true;
    }

    private void RememberLocalValidAfter(Guid userId, DateTimeOffset validAfter, DateTimeOffset cacheExpiresAt)
    {
        if (_localValidAfter.Count >= MaxLocalEntries)
        {
            var now = _clock.GetUtcNow();
            foreach (var pair in _localValidAfter)
            {
                if (pair.Value.CacheExpiresAt <= now)
                    _localValidAfter.TryRemove(pair);
            }

            if (_localValidAfter.Count >= MaxLocalEntries)
                return;
        }

        _localValidAfter.AddOrUpdate(
            userId,
            (validAfter, cacheExpiresAt),
            (_, existing) => validAfter >= existing.ValidAfter
                ? (validAfter, cacheExpiresAt > existing.CacheExpiresAt ? cacheExpiresAt : existing.CacheExpiresAt)
                : existing);
    }

    private DateTimeOffset? GetLocalValidAfter(Guid userId)
    {
        if (!_localValidAfter.TryGetValue(userId, out var entry))
            return null;

        if (entry.CacheExpiresAt <= _clock.GetUtcNow())
        {
            _localValidAfter.TryRemove(new KeyValuePair<Guid, (DateTimeOffset, DateTimeOffset)>(userId, entry));
            return null;
        }

        return entry.ValidAfter;
    }

    private string BuildJtiKey(string jti) => $"{_prefix}revoked:jti:{jti}";

    private string BuildValidAfterKey(Guid userId) => $"{_prefix}user:tokens_valid_after:{userId:N}";
}

