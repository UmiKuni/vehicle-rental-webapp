using System.Net;
using System.Reflection;
using CarRental.Api.Infrastructure.RateLimiting;
using CarRental.Api.Infrastructure.Redis;
using CarRental.Api.Infrastructure.Storage;
using CarRental.BuildingBlocks.Redis;
using CarRental.BuildingBlocks.Storage;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CarRental.IntegrationTests.Infrastructure;

public sealed class HostInfrastructureP1Tests
{
    [Fact]
    public async Task RateLimitingMiddleware_ShouldIgnoreSpoofedXForwardedFor_AndReturnProblemJson()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
        var limiter = new InMemoryRateLimiter(clock);
        var options = new StaticOptionsMonitor<RateLimitingOptions>(new RateLimitingOptions
        {
            Enabled = true,
            AuthLogin = new RateLimitPolicyOptions { PermitLimit = 1, WindowSeconds = 60 }
        });

        var middleware = new RateLimitingMiddleware(_ => Task.CompletedTask, limiter, options);

        var first = CreateLoginContext("203.0.113.10", "198.51.100.1");
        await middleware.InvokeAsync(first);
        first.Response.StatusCode.Should().Be(StatusCodes.Status200OK);

        // Changing X-Forwarded-For must NOT bypass the rate limit.
        var second = CreateLoginContext("203.0.113.10", "198.51.100.2");
        await middleware.InvokeAsync(second);
        second.Response.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
        second.Response.ContentType.Should().StartWith("application/problem+json");
    }

    [Fact]
    public async Task InMemoryRateLimiter_ShouldEvictExpiredAndExcessBuckets()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
        var limiter = new InMemoryRateLimiter(clock, maxBuckets: 10);

        for (var i = 0; i < 10; i++)
        {
            await limiter.CheckAsync("auth-login", $"ip:{i}", 5, TimeSpan.FromSeconds(10));
        }

        limiter.BucketCount.Should().Be(10);

        // Advance past expiration -> expired entries evicted on capacity trigger.
        clock.Advance(TimeSpan.FromSeconds(15));
        await limiter.CheckAsync("auth-login", "ip:new-1", 5, TimeSpan.FromSeconds(60));
        limiter.BucketCount.Should().Be(1);

        // Fill with unexpired entries beyond maxBuckets -> bounded eviction kicks in.
        for (var i = 0; i < 20; i++)
        {
            await limiter.CheckAsync("auth-login", $"active:{i}", 5, TimeSpan.FromSeconds(60));
        }

        limiter.BucketCount.Should().BeLessThanOrEqualTo(10);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void AddImageStorage_WithoutCloudinaryOutsideDevAndTesting_ShouldThrow(string envName)
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        var act = () => services.AddImageStorage(config, new FakeHostEnvironment(envName));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Cloudinary*");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void AddRedisInfrastructure_WithoutRedisOutsideDevAndTesting_ShouldThrow(string envName)
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        var act = () => services.AddRedisInfrastructure(config, new FakeHostEnvironment(envName));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Redis*");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void AddDistributedRateLimiting_WithoutRedisOutsideDevAndTesting_ShouldThrow(string envName)
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        var act = () => services.AddDistributedRateLimiting(config, new FakeHostEnvironment(envName));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*rate limiting*");
    }

    [Fact]
    public void InfrastructureRegistrations_InDevelopmentWithoutExternalConfig_ShouldFallbackToInMemory()
    {
        var config = new ConfigurationBuilder().Build();
        var env = new FakeHostEnvironment(Environments.Development);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton(TimeProvider.System);

        services.AddImageStorage(config, env);
        services.AddRedisInfrastructure(config, env);
        services.AddDistributedRateLimiting(config, env);

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IImageStorage>().Should().BeOfType<InMemoryImageStorage>();
        provider.GetRequiredService<ICacheService>().Should().BeOfType<InMemoryCacheService>();
        provider.GetRequiredService<IDistributedLockProvider>().Should().BeOfType<InMemoryDistributedLockProvider>();
        provider.GetRequiredService<IRateLimiter>().Should().BeOfType<InMemoryRateLimiter>();
    }

    [Fact]
    public async Task RedisTokenRevocationStore_WhenCircuitOpen_ShouldServeLocalFallbackAndPreserveMillisecondPrecision()
    {
        var now = new DateTimeOffset(2026, 12, 19, 10, 0, 0, 456, TimeSpan.Zero);
        var clock = new ManualTimeProvider(now);
        var db = ThrowingRedisDatabaseProxy.Create();
        var mux = RedisMultiplexerProxy.Create(db);

        var redisOpts = Options.Create(new RedisOptions { CircuitBreakerFailureThreshold = 1, CircuitBreakerBreakDurationSeconds = 30 });
        using var breaker = new RedisCircuitBreaker(redisOpts, NullLogger<RedisCircuitBreaker>.Instance, clock);
        var store = new RedisTokenRevocationStore(mux, redisOpts, breaker, NullLogger<RedisTokenRevocationStore>.Instance, clock);

        var userId = Guid.NewGuid();
        var jti = Guid.NewGuid().ToString("N");
        await store.RevokeJtiAsync(jti, TimeSpan.FromMinutes(10));
        await store.SetTokensValidAfterAsync(userId, now, TimeSpan.FromMinutes(10));

        breaker.State.Should().Be(RedisCircuitState.Open);
        (await store.IsJtiRevokedAsync(jti)).Should().BeTrue();
        (await store.GetTokensValidAfterAsync(userId)).Should().Be(DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds()));
    }

    [Fact]
    public async Task RedisDistributedLockProvider_WhenCircuitOpenAndFailOpenFalse_ShouldReturnNull()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
        var db = ThrowingRedisDatabaseProxy.Create();
        var mux = RedisMultiplexerProxy.Create(db);

        var redisOpts = Options.Create(new RedisOptions { CircuitBreakerFailureThreshold = 1, CircuitBreakerBreakDurationSeconds = 30 });
        using var breaker = new RedisCircuitBreaker(redisOpts, NullLogger<RedisCircuitBreaker>.Instance, clock);
        breaker.RecordFailure(new RedisException("down"));
        breaker.State.Should().Be(RedisCircuitState.Open);

        var provider = new RedisDistributedLockProvider(mux, redisOpts, breaker, NullLogger<RedisDistributedLockProvider>.Instance, clock);

        var failClosedHandle = await provider.TryAcquireAsync("lock:job:test", TimeSpan.FromSeconds(10), TimeSpan.Zero, failOpen: false);
        failClosedHandle.Should().BeNull();

        await using var failOpenHandle = await provider.TryAcquireAsync("lock:job:test", TimeSpan.FromSeconds(10), TimeSpan.Zero, failOpen: true);
        failOpenHandle.Should().NotBeNull();
    }

    [Fact]
    public async Task RateLimitingMiddleware_PreAuthAndPostAuthPhases_ShouldApplyNewPolicies()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
        var limiter = new InMemoryRateLimiter(clock);
        var options = new StaticOptionsMonitor<RateLimitingOptions>(new RateLimitingOptions
        {
            Enabled = true,
            AuthVerifyEmail = new RateLimitPolicyOptions { PermitLimit = 1, WindowSeconds = 60 },
            PaymentsWebhook = new RateLimitPolicyOptions { PermitLimit = 1, WindowSeconds = 60 }
        });

        var preAuth = new RateLimitingMiddleware(_ => Task.CompletedTask, limiter, options, RateLimitingPhase.PreAuth);
        var postAuth = new RateLimitingMiddleware(_ => Task.CompletedTask, limiter, options, RateLimitingPhase.PostAuth);

        var verify1 = CreateRequestContext(HttpMethods.Post, "/api/users/verify-email", "203.0.113.20");
        await preAuth.InvokeAsync(verify1);
        await postAuth.InvokeAsync(verify1);
        verify1.Response.StatusCode.Should().Be(StatusCodes.Status200OK);

        var verify2 = CreateRequestContext(HttpMethods.Post, "/api/users/verify-email", "203.0.113.20");
        await preAuth.InvokeAsync(verify2);
        verify2.Response.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);

        var webhook1 = CreateRequestContext(HttpMethods.Get, "/api/payments/webhooks/vnpay", "203.0.113.21");
        await preAuth.InvokeAsync(webhook1);
        await postAuth.InvokeAsync(webhook1);
        webhook1.Response.StatusCode.Should().Be(StatusCodes.Status200OK);

        var webhook2 = CreateRequestContext(HttpMethods.Get, "/api/payments/webhooks/vnpay", "203.0.113.21");
        await preAuth.InvokeAsync(webhook2);
        webhook2.Response.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
    }

    private static DefaultHttpContext CreateRequestContext(string method, string path, string remoteIp)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static DefaultHttpContext CreateLoginContext(string remoteIp, string spoofedForwardedFor)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/api/users/login";
        context.Request.Headers["X-Forwarded-For"] = spoofedForwardedFor;
        context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        context.Response.Body = new MemoryStream();
        return context;
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "CarRental.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    public class ThrowingRedisDatabaseProxy : DispatchProxy
    {
        public static IDatabase Create() => DispatchProxy.Create<IDatabase, ThrowingRedisDatabaseProxy>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
                return null;

            var ex = new RedisException("down");
            if (targetMethod.ReturnType.IsGenericType && targetMethod.ReturnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var resultType = targetMethod.ReturnType.GetGenericArguments()[0];
                var fromException = typeof(Task).GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .First(m => m.Name == nameof(Task.FromException) && m.IsGenericMethod)
                    .MakeGenericMethod(resultType);
                return fromException.Invoke(null, [ex]);
            }

            if (targetMethod.ReturnType == typeof(Task))
                return Task.FromException(ex);

            throw ex;
        }
    }

    public class RedisMultiplexerProxy : DispatchProxy
    {
        private IDatabase _db = default!;

        public static IConnectionMultiplexer Create(IDatabase db)
        {
            var proxy = DispatchProxy.Create<IConnectionMultiplexer, RedisMultiplexerProxy>();
            ((RedisMultiplexerProxy)(object)proxy)._db = db;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(IConnectionMultiplexer.GetDatabase) ? _db : null;
    }
}
