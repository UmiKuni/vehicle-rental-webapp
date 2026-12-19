using CarRental.BuildingBlocks.Auth;
using CarRental.BuildingBlocks.Redis;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CarRental.Api.Infrastructure.Redis;

public static class RedisServiceCollectionExtensions
{
    public static IServiceCollection AddRedisInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddOptions<RedisOptions>()
            .BindConfiguration(RedisOptions.SectionName)
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<RedisOptions>, RedisOptionsValidator>();

        var options = configuration.GetSection(RedisOptions.SectionName).Get<RedisOptions>() ?? new RedisOptions();
        var redisConnectionString = configuration.GetConnectionString("Redis");

        if (!environment.IsEnvironment("Testing")
            && options.Enabled
            && !string.IsNullOrWhiteSpace(redisConnectionString))
        {
            var configOptions = ConfigurationOptions.Parse(redisConnectionString);
            configOptions.AbortOnConnectFail = false;
            configOptions.ConnectTimeout = options.ConnectTimeoutMs;
            configOptions.SyncTimeout = options.OperationTimeoutMs;
            configOptions.AsyncTimeout = options.OperationTimeoutMs;
            configOptions.KeepAlive = options.KeepAliveSeconds;
            configOptions.BacklogPolicy = BacklogPolicy.FailFast;
            configOptions.ReconnectRetryPolicy = new ExponentialRetry(
                options.ReconnectDeltaBackOffMs,
                options.ReconnectMaxBackOffMs);

            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(configOptions));
            services.AddSingleton(sp => new RedisCircuitBreaker(
                sp.GetRequiredService<IOptions<RedisOptions>>(),
                sp.GetRequiredService<ILogger<RedisCircuitBreaker>>(),
                sp.GetService<TimeProvider>(),
                sp.GetRequiredService<IConnectionMultiplexer>()));
            services.AddSingleton<ICacheService, RedisCacheService>();
            services.AddSingleton<IDistributedLockProvider, RedisDistributedLockProvider>();
            services.AddSingleton<ITokenRevocationStore, RedisTokenRevocationStore>();
        }
        else if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException(
                "Redis configuration (ConnectionStrings:Redis with Redis:Enabled=true) is required outside Development/Testing.");
        }
        else
        {
            services.TryAddSingleton<ICacheService>(sp =>
            {
                if (!environment.IsEnvironment("Testing"))
                {
                    var logger = sp.GetService<ILoggerFactory>()?.CreateLogger(typeof(RedisServiceCollectionExtensions).FullName!);
                    logger?.LogWarning("Redis is disabled or not configured; falling back to process-local InMemory cache/lock/revocation stores for {Environment}.", environment.EnvironmentName);
                }

                return new InMemoryCacheService(sp.GetService<TimeProvider>());
            });
            services.TryAddSingleton<IDistributedLockProvider, InMemoryDistributedLockProvider>();
            services.TryAddSingleton<ITokenRevocationStore>(sp =>
                new InMemoryTokenRevocationStore(sp.GetService<TimeProvider>()));
        }

        return services;
    }
}

