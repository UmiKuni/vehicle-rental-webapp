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
            services.AddSingleton<IConnectionMultiplexer>(sp =>
            {
                var opts = sp.GetRequiredService<IOptions<RedisOptions>>().Value;
                var configOptions = ConfigurationOptions.Parse(redisConnectionString);
                configOptions.AbortOnConnectFail = false;
                configOptions.ConnectTimeout = opts.ConnectTimeoutMs;
                configOptions.SyncTimeout = opts.OperationTimeoutMs;
                configOptions.AsyncTimeout = opts.OperationTimeoutMs;
                configOptions.KeepAlive = opts.KeepAliveSeconds;
                configOptions.BacklogPolicy = BacklogPolicy.FailFast;
                configOptions.ReconnectRetryPolicy = new ExponentialRetry(
                    opts.ReconnectDeltaBackOffMs,
                    opts.ReconnectMaxBackOffMs);

                return ConnectionMultiplexer.Connect(configOptions);
            });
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
            services.TryAddSingleton<IDistributedLockProvider>(sp =>
                new InMemoryDistributedLockProvider(sp.GetService<TimeProvider>()));
            services.TryAddSingleton<ITokenRevocationStore>(sp =>
                new InMemoryTokenRevocationStore(sp.GetService<TimeProvider>()));
        }

        return services;
    }
}

