using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CarRental.IntegrationTests.Fixtures;
using CarRental.Modules.Users.Contracts.Dtos;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.IntegrationTests.Infrastructure;

public class RateLimitingIntegrationTests : IntegrationTestBase
{
    public RateLimitingIntegrationTests(CarRentalApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task AuthLogin_ExceedingPermitLimit_ShouldReturn429WithRetryAfterAndErrorCode()
    {
        using var rateLimitedFactory = Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:Enabled"] = "true",
                    ["RateLimiting:AuthLogin:PermitLimit"] = "2",
                    ["RateLimiting:AuthLogin:WindowSeconds"] = "60"
                });
            });
        });

        using var client = rateLimitedFactory.CreateClient();
        var payload = new LoginUserDto("rate_limit_user@example.com", "WrongPassword123!");

        var first = await client.PostAsJsonAsync("/api/users/login", payload);
        first.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        first.Headers.GetValues("X-RateLimit-Limit").Should().ContainSingle("2");
        first.Headers.GetValues("X-RateLimit-Remaining").Should().ContainSingle("1");

        var second = await client.PostAsJsonAsync("/api/users/login", payload);
        second.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        second.Headers.GetValues("X-RateLimit-Limit").Should().ContainSingle("2");
        second.Headers.GetValues("X-RateLimit-Remaining").Should().ContainSingle("0");

        var third = await client.PostAsJsonAsync("/api/users/login", payload);
        third.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        third.Headers.TryGetValues("Retry-After", out var retryAfterValues).Should().BeTrue();
        int.Parse(retryAfterValues!.Single()).Should().BeGreaterThan(0);

        using var body = JsonDocument.Parse(await third.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be("rate_limit.exceeded");
    }

    [Fact]
    public async Task AuthLogin_SpoofedXForwardedForHeader_ShouldNotBypassRateLimitAndReturnProblemJson()
    {
        using var rateLimitedFactory = Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:Enabled"] = "true",
                    ["RateLimiting:AuthLogin:PermitLimit"] = "2",
                    ["RateLimiting:AuthLogin:WindowSeconds"] = "60"
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IStartupFilter>(new RemoteIpStartupFilter(IPAddress.Parse("203.0.113.50")));
            });
        });

        using var client = rateLimitedFactory.CreateClient();
        var payload = new LoginUserDto("spoofed_xff_user@example.com", "WrongPassword123!");

        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/users/login")
        {
            Content = JsonContent.Create(payload)
        };
        req1.Headers.Add("X-Forwarded-For", "198.51.100.1");
        var first = await client.SendAsync(req1);
        first.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/users/login")
        {
            Content = JsonContent.Create(payload)
        };
        req2.Headers.Add("X-Forwarded-For", "198.51.100.2");
        var second = await client.SendAsync(req2);
        second.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var req3 = new HttpRequestMessage(HttpMethod.Post, "/api/users/login")
        {
            Content = JsonContent.Create(payload)
        };
        req3.Headers.Add("X-Forwarded-For", "198.51.100.3");
        var third = await client.SendAsync(req3);
        third.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        third.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        using var body = JsonDocument.Parse(await third.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be("rate_limit.exceeded");
    }

    [Fact]
    public async Task AuthLogin_TrustedProxyWithSpoofedLeftmostXForwardedFor_ShouldHonorOnlyRightmostHop()
    {
        using var rateLimitedFactory = Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:Enabled"] = "true",
                    ["RateLimiting:AuthLogin:PermitLimit"] = "2",
                    ["RateLimiting:AuthLogin:WindowSeconds"] = "60"
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IStartupFilter>(new RemoteIpStartupFilter(IPAddress.Parse("10.0.0.5")));
            });
        });

        using var client = rateLimitedFactory.CreateClient();
        var payload = new LoginUserDto("trusted_proxy_xff_user@example.com", "WrongPassword123!");

        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/users/login")
        {
            Content = JsonContent.Create(payload)
        };
        req1.Headers.Add("X-Forwarded-For", "198.51.100.1, 203.0.113.77");
        var first = await client.SendAsync(req1);
        first.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/users/login")
        {
            Content = JsonContent.Create(payload)
        };
        req2.Headers.Add("X-Forwarded-For", "198.51.100.2, 203.0.113.77");
        var second = await client.SendAsync(req2);
        second.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var req3 = new HttpRequestMessage(HttpMethod.Post, "/api/users/login")
        {
            Content = JsonContent.Create(payload)
        };
        req3.Headers.Add("X-Forwarded-For", "198.51.100.3, 203.0.113.77");
        var third = await client.SendAsync(req3);
        third.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        third.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        using var body = JsonDocument.Parse(await third.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be("rate_limit.exceeded");
    }

    [Fact]
    public async Task HealthEndpoints_LiveAndReady_ShouldReturn200Ok()
    {
        using var client = Factory.CreateClient();

        (await client.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class RemoteIpStartupFilter(IPAddress remoteIp) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, middlewareNext) =>
            {
                context.Connection.RemoteIpAddress = remoteIp;
                return middlewareNext(context);
            });
            next(app);
        };
    }
}
