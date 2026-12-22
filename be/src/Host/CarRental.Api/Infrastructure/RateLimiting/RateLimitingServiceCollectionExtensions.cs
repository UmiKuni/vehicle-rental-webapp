using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CarRental.Api.Infrastructure.RateLimiting;

public static class RateLimitingServiceCollectionExtensions
{
    public static IServiceCollection AddDistributedRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment? environment = null)
    {
        services.AddOptions<RateLimitingOptions>()
            .BindConfiguration(RateLimitingOptions.SectionName)
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<RateLimitingOptions>, RateLimitingOptionsValidator>();

        var hasRedis = services.Any(d => d.ServiceType == typeof(IConnectionMultiplexer));
        if (hasRedis)
        {
            services.AddSingleton<IRateLimiter, RedisRateLimiter>();
        }
        else if (environment is not null && !environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException(
                "Redis-backed distributed rate limiting is required outside Development/Testing.");
        }
        else
        {
            services.TryAddSingleton<IRateLimiter>(sp =>
            {
                if (environment is not null && !environment.IsEnvironment("Testing"))
                {
                    var logger = sp.GetService<ILoggerFactory>()?.CreateLogger(typeof(RateLimitingServiceCollectionExtensions).FullName!);
                    logger?.LogWarning("Redis is not configured; falling back to process-local InMemoryRateLimiter for {Environment}.", environment.EnvironmentName);
                }

                return new InMemoryRateLimiter(sp.GetService<TimeProvider>());
            });
        }

        return services;
    }
}
