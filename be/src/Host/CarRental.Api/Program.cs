using CarRental.Api.Extensions;
using CarRental.Api.Infrastructure.ExceptionHandling;
using CarRental.Api.Infrastructure.HealthChecks;
using CarRental.Api.Infrastructure.OpenApi;
using CarRental.Api.Infrastructure.RateLimiting;
using CarRental.Api.Infrastructure.Redis;
using CarRental.Api.Infrastructure.Storage;
using CarRental.Modules.Audit;
using CarRental.Modules.Audit.Endpoints;
using CarRental.Modules.Availability;
using CarRental.Modules.Availability.Endpoints;
using CarRental.Modules.Bookings;
using CarRental.Modules.Bookings.Endpoints;
using CarRental.Modules.Fleet;
using CarRental.Modules.Fleet.Endpoints;
using CarRental.Modules.Handover;
using CarRental.Modules.Handover.Endpoints;
using CarRental.Modules.Notifications;
using CarRental.Modules.Notifications.Endpoints;
using CarRental.Modules.Notifications.Hubs;
using CarRental.Modules.Payments;
using CarRental.Modules.Payments.Endpoints;
using CarRental.Modules.Pricing;
using CarRental.Modules.Pricing.Endpoints;
using CarRental.Modules.Reporting;
using CarRental.Modules.Reporting.Endpoints;
using CarRental.Modules.Reviews;
using CarRental.Modules.Reviews.Endpoints;
using CarRental.Modules.Search;
using CarRental.Modules.Search.Endpoints;
using CarRental.Modules.Support;
using CarRental.Modules.Support.Endpoints;
using CarRental.Modules.Support.Hubs;
using CarRental.Modules.Users;
using CarRental.Modules.Users.Endpoints;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Scalar.AspNetCore;
using StackExchange.Redis;
using System.Net;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

var defaultConnection = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(defaultConnection))
{
    throw new InvalidOperationException(
        "ConnectionStrings:DefaultConnection must be configured.");
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddImageStorage(builder.Configuration, builder.Environment);
builder.Services.AddRedisInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddDistributedRateLimiting(builder.Configuration, builder.Environment);

// Register modular monolith modules
builder.Services
    .AddUsersModule(builder.Configuration)
    .AddFleetModule(builder.Configuration)
    .AddPricingModule(builder.Configuration)
    .AddAvailabilityModule(builder.Configuration)
    .AddBookingsModule(builder.Configuration)
    .AddPaymentsModule(builder.Configuration)
    .AddHandoverModule(builder.Configuration)
    .AddReviewsModule(builder.Configuration)
    .AddSupportModule(builder.Configuration)
    .AddSearchModule(builder.Configuration)
    .AddNotificationsModule(builder.Configuration)
    .AddAuditModule(builder.Configuration)
    .AddReportingModule(builder.Configuration);

// Messaging: Wolverine with PostgreSQL transactional outbox.
// Register modules first so their handler assemblies are loaded for discovery.
builder.AddMessaging();

builder.Services.AddUsersAuthentication(builder.Configuration);

// Wire SignalR Redis backplane when Redis is configured (multi-replica fanout).
var redisOptions = builder.Configuration.GetSection(RedisOptions.SectionName).Get<RedisOptions>() ?? new RedisOptions();
var redisConnectionString = builder.Configuration.GetConnectionString("Redis");
if (!builder.Environment.IsEnvironment("Testing")
    && redisOptions.Enabled
    && !string.IsNullOrWhiteSpace(redisConnectionString))
{
    var backplaneChannelPrefix = RedisCacheService.NormalizePrefix(redisOptions.KeyPrefix) + "signalr";
    builder.Services.AddSignalR()
        .AddStackExchangeRedis(redisConnectionString, options =>
        {
            options.Configuration.ChannelPrefix = RedisChannel.Literal(backplaneChannelPrefix);
            options.Configuration.AbortOnConnectFail = false;
        });
}

// Add services to the container.
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.Configure<RouteHandlerOptions>(options =>
{
    options.ThrowOnBadRequest = true;
});

builder.Services.AddCarRentalOpenApi();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse("10.0.0.0"), 8));
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse("100.64.0.0"), 10));
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse("172.16.0.0"), 12));
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse("192.168.0.0"), 16));
});

// Health checks for Azure Container Apps probes (/health/live, /health/ready, and /health alias).
builder.Services.AddHealthChecks()
    .AddCheck<PostgresHealthCheck>("postgres", tags: ["ready"])
    .AddCheck<RedisHealthCheck>("redis", tags: ["ready"]);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;

    var knownProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
    foreach (var proxy in knownProxies)
    {
        if (IPAddress.TryParse(proxy, out var ip))
        {
            options.KnownProxies.Add(ip);
        }
    }

    var knownNetworks = builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
    foreach (var network in knownNetworks)
    {
        if (Microsoft.AspNetCore.HttpOverrides.IPNetwork.TryParse(network, out var parsedNetwork))
        {
            options.KnownNetworks.Add(parsedNetwork);
        }
    }
});

var app = builder.Build();

app.UseForwardedHeaders();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
if (app.Environment.IsDevelopment() && allowedOrigins.Length == 0)
{
    app.UseCors();
}
else
{
    app.UseCors(policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
}

app.UseMiddleware<ApiExceptionHandlingMiddleware>();
app.UseMiddleware<RateLimitingMiddleware>(RateLimitingPhase.PreAuth);
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<RateLimitingMiddleware>(RateLimitingPhase.PostAuth);

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment() ||
    app.Environment.IsEnvironment("Testing") ||
    app.Environment.IsStaging())
{
    await app.ApplyMigrationsAsync();

    if (app.Environment.IsDevelopment())
    {
        await app.SeedAsync();

        app.MapOpenApi();
        app.MapScalarApiReference(options =>
        {
            options
                .WithTitle("CarRental API")
                .WithPreferredScheme("Bearer")
                .WithHttpBearerAuthentication(bearer =>
                {
                    bearer.Token = string.Empty;
                });
        }); //http://localhost:8080/scalar/v1
    }
}

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).AllowAnonymous();

app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).AllowAnonymous();

// Map Module Endpoints
app.MapPricingEndpoints();
app.MapUsersEndpoints();
app.MapFleetEndpoints();
app.MapSearchEndpoints();
app.MapAvailabilityEndpoints();
app.MapBookingsEndpoints();
app.MapPaymentsEndpoints();
app.MapHandoverEndpoints();
app.MapReviewsEndpoints();
app.MapSupportEndpoints();
app.MapReportingEndpoints();
app.MapAuditEndpoints();
app.MapNotificationsEndpoints();
app.MapHub<NotificationsHub>("/hubs/notifications");
app.MapHub<SupportHub>(SupportHub.Route);

app.Run();

public partial class Program
{
}
