using Microsoft.Extensions.Options;

namespace CarRental.Api.Infrastructure.Redis;

public sealed class RedisOptions
{
    public const string SectionName = "Redis";

    public bool Enabled { get; set; } = true;

    public string KeyPrefix { get; set; } = "carrental:";

    public int DefaultLockTtlSeconds { get; set; } = 10;

    public int DefaultLockWaitMs { get; set; } = 3000;

    public int ConnectTimeoutMs { get; set; } = 5000;

    public int OperationTimeoutMs { get; set; } = 2500;

    public int KeepAliveSeconds { get; set; } = 60;

    public int ReconnectDeltaBackOffMs { get; set; } = 1000;

    public int ReconnectMaxBackOffMs { get; set; } = 15000;

    public int CircuitBreakerFailureThreshold { get; set; } = 3;

    public int CircuitBreakerBreakDurationSeconds { get; set; } = 15;
}

internal sealed class RedisOptionsValidator : IValidateOptions<RedisOptions>
{
    public ValidateOptionsResult Validate(string? name, RedisOptions options)
    {
        if (options.DefaultLockTtlSeconds <= 0)
            return ValidateOptionsResult.Fail("Redis:DefaultLockTtlSeconds must be greater than zero.");

        if (options.DefaultLockWaitMs < 0)
            return ValidateOptionsResult.Fail("Redis:DefaultLockWaitMs must be zero or greater.");

        if (options.ConnectTimeoutMs <= 0)
            return ValidateOptionsResult.Fail("Redis:ConnectTimeoutMs must be greater than zero.");

        if (options.OperationTimeoutMs <= 0)
            return ValidateOptionsResult.Fail("Redis:OperationTimeoutMs must be greater than zero.");

        if (options.KeepAliveSeconds <= 0)
            return ValidateOptionsResult.Fail("Redis:KeepAliveSeconds must be greater than zero.");

        if (options.ReconnectDeltaBackOffMs <= 0)
            return ValidateOptionsResult.Fail("Redis:ReconnectDeltaBackOffMs must be greater than zero.");

        if (options.ReconnectMaxBackOffMs < options.ReconnectDeltaBackOffMs)
            return ValidateOptionsResult.Fail("Redis:ReconnectMaxBackOffMs must be greater than or equal to Redis:ReconnectDeltaBackOffMs.");

        if (options.CircuitBreakerFailureThreshold <= 0)
            return ValidateOptionsResult.Fail("Redis:CircuitBreakerFailureThreshold must be greater than zero.");

        if (options.CircuitBreakerBreakDurationSeconds <= 0)
            return ValidateOptionsResult.Fail("Redis:CircuitBreakerBreakDurationSeconds must be greater than zero.");

        return ValidateOptionsResult.Success;
    }
}

