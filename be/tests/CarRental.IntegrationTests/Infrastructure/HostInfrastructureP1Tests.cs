using System.Net;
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
using Microsoft.Extensions.Options;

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
}
