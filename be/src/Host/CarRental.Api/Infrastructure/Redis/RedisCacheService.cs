using System.Text.Json;
using CarRental.BuildingBlocks.Redis;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CarRental.Api.Infrastructure.Redis;

internal sealed class RedisCacheService : ICacheService
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly IDatabase _database;
    private readonly string _prefix;
    private readonly RedisCircuitBreaker _circuitBreaker;
    private readonly ILogger<RedisCacheService> _logger;

    public RedisCacheService(
        IConnectionMultiplexer multiplexer,
        IOptions<RedisOptions> options,
        RedisCircuitBreaker circuitBreaker,
        ILogger<RedisCacheService> logger)
    {
        _database = multiplexer.GetDatabase();
        _prefix = NormalizePrefix(options.Value.KeyPrefix);
        _circuitBreaker = circuitBreaker;
        _logger = logger;
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var (_, value) = await TryGetAsync<T>(key, ct);
        return value;
    }

    private async Task<(bool Found, T? Value)> TryGetAsync<T>(string key, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ct.ThrowIfCancellationRequested();

        var redisKey = BuildCacheKey(key);
        var value = await _circuitBreaker.ExecuteAsync(
            () => _database.StringGetAsync(redisKey).WaitAsync(ct),
            () => RedisValue.Null,
            ex => _logger.LogWarning(ex, "Redis cache read failed for key {CacheKey}; treating as cache miss.", key));

        if (!value.HasValue)
            return (false, default);

        try
        {
            var deserialized = JsonSerializer.Deserialize<T>(value.ToString(), SerializerOptions);
            return (true, deserialized);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to deserialize cached value for key {CacheKey}; removing corrupt entry.", key);
            await RemoveAsync(key, ct);
            return (false, default);
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ct.ThrowIfCancellationRequested();

        if (ttl <= TimeSpan.Zero)
            return;

        var payload = JsonSerializer.Serialize(value, SerializerOptions);
        await _circuitBreaker.ExecuteAsync(
            () => _database.StringSetAsync(BuildCacheKey(key), payload, ttl).WaitAsync(ct),
            ex => _logger.LogWarning(ex, "Redis cache write failed for key {CacheKey}; skipping cache population.", key));
    }

    public async Task<T> GetOrSetAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan ttl,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(factory);

        var (found, cached) = await TryGetAsync<T>(key, ct);
        if (found)
            return cached!;

        var created = await factory(ct);
        if (created is not null)
            await SetAsync(key, created, ttl, ct);

        return created;
    }

    public async Task RemoveAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ct.ThrowIfCancellationRequested();

        await _circuitBreaker.ExecuteAsync(
            () => _database.KeyDeleteAsync(BuildCacheKey(key)).WaitAsync(ct),
            ex => _logger.LogWarning(ex, "Redis cache delete failed for key {CacheKey}.", key));
    }

    public async Task<long> GetVersionAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ct.ThrowIfCancellationRequested();

        var value = await _circuitBreaker.ExecuteAsync(
            () => _database.StringGetAsync(BuildVersionKey(key)).WaitAsync(ct),
            () => RedisValue.Null,
            ex => _logger.LogWarning(ex, "Redis version read failed for key {VersionKey}; defaulting to 0.", key));

        return value.HasValue && long.TryParse(value.ToString(), out var version) ? version : 0L;
    }

    public Task<long> IncrementVersionAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ct.ThrowIfCancellationRequested();

        return _circuitBreaker.ExecuteAsync(
            () => _database.StringIncrementAsync(BuildVersionKey(key)).WaitAsync(ct),
            () => 0L,
            ex => _logger.LogWarning(ex, "Redis version increment failed for key {VersionKey}; returning 0.", key));
    }

    private string BuildCacheKey(string key) => $"{_prefix}cache:{key}";

    private string BuildVersionKey(string key) => $"{_prefix}ver:{key}";

    internal static string NormalizePrefix(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
            return string.Empty;

        var trimmed = prefix.Trim();
        return trimmed.EndsWith(':') ? trimmed : $"{trimmed}:";
    }
}

