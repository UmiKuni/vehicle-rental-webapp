using CarRental.Api.Infrastructure.Redis;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace CarRental.Api.Infrastructure.HealthChecks;

internal sealed class RedisHealthCheck(IServiceProvider serviceProvider) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var multiplexer = serviceProvider.GetService<IConnectionMultiplexer>();
        if (multiplexer is null)
            return HealthCheckResult.Healthy("Redis is disabled in this environment.");

        var circuitBreaker = serviceProvider.GetService<RedisCircuitBreaker>();
        if (circuitBreaker is not null && circuitBreaker.State == RedisCircuitState.Open)
            return HealthCheckResult.Degraded("Redis circuit breaker is open.");

        try
        {
            await multiplexer.GetDatabase().PingAsync().WaitAsync(cancellationToken);
            return HealthCheckResult.Healthy("Redis is reachable.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("Redis health check failed.", ex);
        }
    }
}
