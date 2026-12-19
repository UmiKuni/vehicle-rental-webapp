using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.Modules.Pricing.Contracts.Events;
using CarRental.Modules.Pricing.Data;
using CarRental.Modules.Pricing.Entities;
using CarRental.Modules.Search.Data;
using DotNet.Testcontainers.Builders;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace CarRental.IntegrationTests.Infrastructure;

public sealed class DurableOutboxFixture : IAsyncLifetime
{
    private const string TestJwtSigningKey = "integration-testing-super-secret-signing-key-32-chars-long";

    private readonly PostgreSqlContainer _dbContainer = new PostgreSqlBuilder()
        .WithImage("postgis/postgis:16-3.4-alpine")
        .WithDatabase("carrental_outbox_tests")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilPortIsAvailable(5432))
        .Build();

    public string ConnectionString => _dbContainer.GetConnectionString();
    public WebApplicationFactory<Program> Factory { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        await _dbContainer.StartAsync();
        Factory = new DurableOutboxFactory(_dbContainer.GetConnectionString());
        // Trigger host startup so EF migrations and Wolverine envelope tables are built.
        using var client = Factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
            await Factory.DisposeAsync();

        await _dbContainer.DisposeAsync();
    }

    private sealed class DurableOutboxFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.AddConsole();
            });
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.UseSetting("Wolverine:UsePostgresPersistence", "true");
            builder.UseSetting("Wolverine:UseDurableLocalQueues", "true");
            builder.UseSetting("Authentication:Jwt:SigningKey", TestJwtSigningKey);
            builder.UseSetting("Authentication:Jwt:Issuer", "CarRental.Api");
            builder.UseSetting("Authentication:Jwt:Audience", "CarRental.Client");
            builder.UseSetting("Authentication:Jwt:AccessTokenMinutes", "60");
            builder.UseSetting("Authentication:Jwt:RefreshTokenDays", "30");

            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString,
                    ["Wolverine:UsePostgresPersistence"] = "true",
                    ["Wolverine:UseDurableLocalQueues"] = "true",
                    ["Authentication:Jwt:SigningKey"] = TestJwtSigningKey,
                    ["Authentication:Jwt:Issuer"] = "CarRental.Api",
                    ["Authentication:Jwt:Audience"] = "CarRental.Client",
                    ["Authentication:Jwt:AccessTokenMinutes"] = "60",
                    ["Authentication:Jwt:RefreshTokenDays"] = "30"
                });
            });
        }
    }
}

public sealed class TransactionalOutboxIntegrationTests(DurableOutboxFixture fixture)
    : IClassFixture<DurableOutboxFixture>
{
    private WebApplicationFactory<Program> Factory => fixture.Factory;

    [Fact]
    public async Task DiRegistration_AndEnvelopeSchema_AreConfigured()
    {
        using var scope = Factory.Services.CreateScope();
        var eventOutbox = scope.ServiceProvider.GetRequiredService<IEventOutbox>();
        var transactionalOutbox = scope.ServiceProvider.GetRequiredService<ITransactionalOutbox>();

        eventOutbox.Should().BeSameAs(transactionalOutbox);

        await using var conn = new NpgsqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'wolverine' AND table_name = 'wolverine_outgoing_envelopes');",
            conn);
        var exists = (bool)(await cmd.ExecuteScalarAsync())!;
        exists.Should().BeTrue();
    }

    [Fact]
    public async Task SaveChangesAndPublishAsync_WhenDbSaveFails_RollsBackOutboxEnvelopeAndDomainRow()
    {
        var vehicleId = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;

        // First insert succeeds so the second insert with the same vehicle_id violates the unique index.
        using (var seedScope = Factory.Services.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<PricingDbContext>();
            var existing = PricingPlan.Create(
                vehicleId,
                Money.Of(500_000),
                Money.Of(600_000),
                Money.Of(2_000_000),
                250,
                now).Value;
            seedDb.PricingPlans.Add(existing);
            await seedDb.SaveChangesAsync();
        }

        var failingEventId = Guid.CreateVersion7();
        var failingVehicleEvent = new PricingUpdated(failingEventId, now, vehicleId, 999_999m);

        using (var failScope = Factory.Services.CreateScope())
        {
            var pricingDb = failScope.ServiceProvider.GetRequiredService<PricingDbContext>();
            var outbox = failScope.ServiceProvider.GetRequiredService<ITransactionalOutbox>();

            var duplicate = PricingPlan.Create(
                vehicleId,
                Money.Of(999_999),
                Money.Of(999_999),
                Money.Of(2_000_000),
                250,
                now).Value;
            pricingDb.PricingPlans.Add(duplicate);

            var act = () => outbox.SaveChangesAndPublishAsync(pricingDb, [failingVehicleEvent]);
            await act.Should().ThrowAsync<DbUpdateException>();
            pricingDb.Database.CurrentTransaction.Should().BeNull("failed outbox call must roll back the transaction it started");
        }

        (await HasOutgoingEnvelopeContainingAsync(failingEventId)).Should().BeFalse();

        // Ensure the rolled-back PricingUpdated event was never dispatched to Search.
        await Task.Delay(1500);
        using (var verifyScope = Factory.Services.CreateScope())
        {
            var searchDb = verifyScope.ServiceProvider.GetRequiredService<SearchDbContext>();
            var doc = await searchDb.VehicleSearchDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == vehicleId);
            doc.Should().BeNull();
        }
    }

    [Fact]
    public async Task SaveChangesAndPublishAsync_AfterFailureInSameScope_DoesNotLeakEnvelopesOrFailMultiFlush()
    {
        var collisionVehicleId = Guid.CreateVersion7();
        var successVehicleId = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;

        using (var seedScope = Factory.Services.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<PricingDbContext>();
            seedDb.PricingPlans.Add(PricingPlan.Create(
                collisionVehicleId,
                Money.Of(400_000),
                Money.Of(500_000),
                Money.Of(2_000_000),
                200,
                now).Value);
            await seedDb.SaveChangesAsync();
        }

        using var scope = Factory.Services.CreateScope();
        var pricingDb = scope.ServiceProvider.GetRequiredService<PricingDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<ITransactionalOutbox>();

        // 1. Failing call in scope
        pricingDb.PricingPlans.Add(PricingPlan.Create(
            collisionVehicleId,
            Money.Of(888_000),
            Money.Of(888_000),
            Money.Of(2_000_000),
            200,
            now).Value);

        var failedEvent = new PricingUpdated(Guid.CreateVersion7(), now, collisionVehicleId, 888_000m);
        await Assert.ThrowsAsync<DbUpdateException>(() => outbox.SaveChangesAndPublishAsync(pricingDb, [failedEvent]));

        // 2. Clear tracker and run a succeeding call in the exact same DI scope
        pricingDb.ChangeTracker.Clear();

        pricingDb.PricingPlans.Add(PricingPlan.Create(
            successVehicleId,
            Money.Of(650_000),
            Money.Of(750_000),
            Money.Of(3_000_000),
            250,
            now).Value);

        var succeededEvent = new PricingUpdated(Guid.CreateVersion7(), now, successVehicleId, 650_000m);
        await outbox.SaveChangesAndPublishAsync(pricingDb, [succeededEvent]);

        // 3. Second succeeding call in the same DI scope (must not hit MultiFlushMode.OnlyOnce)
        var secondVehicleId = Guid.CreateVersion7();
        pricingDb.PricingPlans.Add(PricingPlan.Create(
            secondVehicleId,
            Money.Of(720_000),
            Money.Of(820_000),
            Money.Of(3_000_000),
            250,
            now).Value);

        var secondEvent = new PricingUpdated(Guid.CreateVersion7(), now, secondVehicleId, 720_000m);
        await outbox.SaveChangesAndPublishAsync(pricingDb, [secondEvent]);

        // Verify Search processed both succeeding events and never processed the failed one.
        await PollUntilAsync(async () =>
        {
            using var verifyScope = Factory.Services.CreateScope();
            var searchDb = verifyScope.ServiceProvider.GetRequiredService<SearchDbContext>();
            var first = await searchDb.VehicleSearchDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == successVehicleId);
            var second = await searchDb.VehicleSearchDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == secondVehicleId);
            return first?.PriceFrom == 650_000m && second?.PriceFrom == 720_000m;
        }, TimeSpan.FromSeconds(15), "Search projection should process both committed PricingUpdated events.");

        using (var verifyScope = Factory.Services.CreateScope())
        {
            var searchDb = verifyScope.ServiceProvider.GetRequiredService<SearchDbContext>();
            var leaked = await searchDb.VehicleSearchDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == collisionVehicleId);
            leaked.Should().BeNull("failed call's buffered envelope must never leak into subsequent saves");
        }
    }

    [Fact]
    public async Task SaveChangesAndPublishRangeAsync_WithPreExistingTransaction_CommitsAndDispatches()
    {
        var vehicleId = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;

        using (var scope = Factory.Services.CreateScope())
        {
            var pricingDb = scope.ServiceProvider.GetRequiredService<PricingDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<IEventOutbox>();

            await using var transaction = await pricingDb.Database.BeginTransactionAsync();

            var plan = PricingPlan.Create(
                vehicleId,
                Money.Of(550_000),
                Money.Of(700_000),
                Money.Of(2_500_000),
                300,
                now).Value;
            pricingDb.PricingPlans.Add(plan);
            pricingDb.PricingPlanVersions.Add(plan.CreateVersionSnapshot(now));

            var events = plan.DomainEvents.OfType<IIntegrationEvent>().ToList();
            plan.ClearDomainEvents();

            await outbox.SaveChangesAndPublishRangeAsync(pricingDb, events);
            if (pricingDb.Database.CurrentTransaction is not null)
                await transaction.CommitAsync();
        }

        using (var verifyScope = Factory.Services.CreateScope())
        {
            var pricingDb = verifyScope.ServiceProvider.GetRequiredService<PricingDbContext>();
            var saved = await pricingDb.PricingPlans.AsNoTracking().SingleOrDefaultAsync(p => p.VehicleId == vehicleId);
            saved.Should().NotBeNull();
            saved!.WeekdayRate.Amount.Should().Be(550_000L);
        }

        await PollUntilAsync(async () =>
        {
            using var verifyScope = Factory.Services.CreateScope();
            var searchDb = verifyScope.ServiceProvider.GetRequiredService<SearchDbContext>();
            var doc = await searchDb.VehicleSearchDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == vehicleId);
            return doc?.PriceFrom == 550_000m;
        }, TimeSpan.FromSeconds(15), "Search projection should receive PricingUpdated committed inside a pre-existing transaction.");
    }

    [Fact]
    public async Task Outbox_WithCanceledToken_ThrowsOperationCanceledWithoutSaving()
    {
        var vehicleId = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var eventOutbox = scope.ServiceProvider.GetRequiredService<IEventOutbox>();
            var transactionalOutbox = scope.ServiceProvider.GetRequiredService<ITransactionalOutbox>();
            var pricingDb = scope.ServiceProvider.GetRequiredService<PricingDbContext>();

            var evt = new PricingUpdated(Guid.CreateVersion7(), now, vehicleId, 500_000m);

            await Assert.ThrowsAsync<OperationCanceledException>(() => eventOutbox.PublishAsync(evt, cts.Token));
            await Assert.ThrowsAsync<OperationCanceledException>(() => eventOutbox.PublishRangeAsync([evt], cts.Token));

            pricingDb.PricingPlans.Add(PricingPlan.Create(
                vehicleId,
                Money.Of(500_000),
                Money.Of(600_000),
                Money.Of(2_000_000),
                250,
                now).Value);

            await Assert.ThrowsAsync<OperationCanceledException>(() => transactionalOutbox.SaveChangesAndPublishAsync(pricingDb, [evt], cts.Token));
        }

        using (var verifyScope = Factory.Services.CreateScope())
        {
            var pricingDb = verifyScope.ServiceProvider.GetRequiredService<PricingDbContext>();
            var exists = await pricingDb.PricingPlans.AsNoTracking().AnyAsync(p => p.VehicleId == vehicleId);
            exists.Should().BeFalse();
        }
    }

    private async Task<bool> HasOutgoingEnvelopeContainingAsync(Guid eventId)
    {
        await using var conn = new NpgsqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM wolverine.wolverine_outgoing_envelopes WHERE convert_from(body, 'UTF8') LIKE @pattern);",
            conn);
        cmd.Parameters.AddWithValue("pattern", $"%{eventId:D}%");
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task PollUntilAsync(Func<Task<bool>> condition, TimeSpan timeout, string message)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await condition())
                return;

            await Task.Delay(200);
        }

        Assert.Fail(message);
    }
}
