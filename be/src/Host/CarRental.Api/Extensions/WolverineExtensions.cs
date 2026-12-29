using CarRental.BuildingBlocks.Messaging;
using CarRental.Modules.Audit.EventHandlers;
using CarRental.Modules.Availability.EventHandlers;
using CarRental.Modules.Fleet.Contracts.Events;
using CarRental.Modules.Payments.EventHandlers;
using CarRental.Modules.Pricing.Contracts.Events;
using CarRental.Modules.Reporting.EventHandlers;
using CarRental.Modules.Reviews.Contracts.Events;
using CarRental.Modules.Reviews.EventHandlers;
using CarRental.Modules.Search.EventHandlers;
using CarRental.Modules.Support.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.Runtime;

namespace CarRental.Api.Extensions;

public static class WolverineExtensions
{
    public const string WolverineSchema = "wolverine";

    /// <summary>
    /// Configures Wolverine as an in-process bus with a PostgreSQL-backed transactional outbox/inbox.
    /// </summary>
    public static IHostApplicationBuilder AddMessaging(this WebApplicationBuilder builder)
    {
        var usePostgresPersistence = builder.Configuration
            .GetValue("Wolverine:UsePostgresPersistence", !builder.Environment.IsEnvironment("Testing"));
        var useDurableLocalQueues = usePostgresPersistence && builder.Configuration
            .GetValue("Wolverine:UseDurableLocalQueues", !builder.Environment.IsEnvironment("Testing"));

        string? connectionString = null;
        if (usePostgresPersistence)
        {
            connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");
        }

        builder.Host.UseWolverine(opts =>
        {
            opts.ServiceName = "CarRental.Api";

            if (usePostgresPersistence)
            {
                // Durable outbox/inbox storage in PostgreSQL
                opts.PersistMessagesWithPostgresql(connectionString!, WolverineSchema);

                // Enable EF Core transactional outbox/middleware backed by the PostgreSQL envelope tables
                opts.UseEntityFrameworkCoreTransactions();

                if (useDurableLocalQueues)
                {
                    opts.Policies.UseDurableLocalQueues();
                }

                // Multi-DbContext modular monolith: handlers transitively inject cross-module APIs
                // (multiple DbContexts), so implicit AutoApplyTransactions() fails startup with
                // ambiguous DbContext detection. Transactions + outbox enrollment are applied
                // explicitly via ITransactionalOutbox (DbContextOutbox).

                // Create outbox/inbox tables automatically
                opts.AutoBuildMessageStorageOnStartup = true;
            }

            opts.MultipleHandlerBehavior = MultipleHandlerBehavior.Separated;

            // Discover handlers in all module assemblies (CarRental.Modules.*)
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()
                         .Where(a => a.GetName().Name?.StartsWith("CarRental.Modules.") == true))
            {
                opts.Discovery.IncludeAssembly(assembly);
            }
            opts.Discovery.IncludeType<AuditCommandHandlers>();
            opts.Discovery.IncludeType<SearchEventHandlers>();
            opts.Discovery.IncludeType<AvailabilityEventHandlers>();
            opts.Discovery.IncludeType<PaymentsEventHandlers>();
            opts.Discovery.IncludeType<BookingRequestedConsumer>();
            opts.Discovery.IncludeType<BookingCancelledConsumer>();
            opts.Discovery.IncludeType<PaymentSucceededConsumer>();
            opts.Discovery.IncludeType<PaymentRefundedConsumer>();
            opts.Discovery.IncludeType<ReportingBookingLifecycleHandlers>();
            opts.Discovery.IncludeType<BookingCompletedHandler>();
            opts.LocalQueue("search-events").MaximumParallelMessages(1);
            opts.PublishMessage<VehiclePublished>().ToLocalQueue("search-events");
            opts.PublishMessage<VehicleUnpublished>().ToLocalQueue("search-events");
            opts.PublishMessage<PricingUpdated>().ToLocalQueue("search-events");
            opts.PublishMessage<RatingSummaryUpdated>().ToLocalQueue("search-events");
            opts.LocalQueue("availability-events");
            opts.LocalQueue("payments-events");
            opts.LocalQueue("reporting-events").MaximumParallelMessages(1);
            opts.LocalQueue("notifications-events");
            opts.LocalQueue("support-events");
            opts.LocalQueue("audit-events");
            opts.PublishMessage<TicketMessageAdded>().ToLocalQueue("support-events");

            // Retry policy for transient failures (ScheduleRetry re-enqueues to the sticky destination queue
            // and avoids blocking sequential local queues during backoff)
            opts.OnException<Exception>()
                .ScheduleRetry(
                    TimeSpan.FromMilliseconds(200),
                    TimeSpan.FromSeconds(1),
                    TimeSpan.FromSeconds(5));
        });

        builder.Services.AddSingleton(new WolverineOutboxOptions(usePostgresPersistence));
        builder.Services.AddScoped<WolverineEventOutbox>();
        builder.Services.AddScoped<IEventOutbox>(sp => sp.GetRequiredService<WolverineEventOutbox>());
        builder.Services.AddScoped<ITransactionalOutbox>(sp => sp.GetRequiredService<WolverineEventOutbox>());

        return builder;
    }
}

internal sealed record WolverineOutboxOptions(bool UsePostgresPersistence);

/// <summary>
/// <see cref="ITransactionalOutbox"/> implementation backed by Wolverine's message bus
/// and <see cref="DbContextOutbox"/> for atomic PostgreSQL persistence.
/// </summary>
internal sealed class WolverineEventOutbox(
    IMessageBus bus,
    IWolverineRuntime runtime,
    WolverineOutboxOptions options,
    ILogger<WolverineEventOutbox> logger) : ITransactionalOutbox
{
    public async Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        cancellationToken.ThrowIfCancellationRequested();
        await bus.PublishAsync(integrationEvent);
    }

    public async Task PublishRangeAsync(IEnumerable<IIntegrationEvent> integrationEvents, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(integrationEvents);
        foreach (var integrationEvent in integrationEvents)
        {
            ArgumentNullException.ThrowIfNull(integrationEvent);
            cancellationToken.ThrowIfCancellationRequested();
            await bus.PublishAsync(integrationEvent);
        }
    }

    public async Task SaveChangesAndPublishAsync(
        DbContext dbContext,
        IReadOnlyCollection<IIntegrationEvent> integrationEvents,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(integrationEvents);
        cancellationToken.ThrowIfCancellationRequested();

        if (!options.UsePostgresPersistence)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            if (dbContext.Database.CurrentTransaction is { } currentTx)
            {
                await currentTx.CommitAsync(cancellationToken);
            }

            foreach (var integrationEvent in integrationEvents)
            {
                ArgumentNullException.ThrowIfNull(integrationEvent);
                cancellationToken.ThrowIfCancellationRequested();
                await bus.PublishAsync(integrationEvent);
            }

            return;
        }

        if (integrationEvents.Count == 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            if (dbContext.Database.CurrentTransaction is { } currentTx)
            {
                await currentTx.CommitAsync(cancellationToken);
            }

            return;
        }

        // Fresh DbContextOutbox per call avoids MultiFlushMode.OnlyOnce issues in loops
        // and prevents buffered envelopes from leaking across retries after a failed save.
        var hadExistingTransaction = dbContext.Database.CurrentTransaction is not null;
        var outbox = new DbContextOutbox(runtime);
        outbox.Enroll(dbContext);

        try
        {
            foreach (var integrationEvent in integrationEvents)
            {
                ArgumentNullException.ThrowIfNull(integrationEvent);
                cancellationToken.ThrowIfCancellationRequested();
                await outbox.PublishAsync(integrationEvent);
            }

            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        }
        catch
        {
            if (!hadExistingTransaction && dbContext.Database.CurrentTransaction is not null)
            {
                try
                {
                    await dbContext.Database.RollbackTransactionAsync(CancellationToken.None);
                }
                catch (Exception rollbackEx)
                {
                    logger.LogWarning(rollbackEx, "Failed to roll back transaction after outbox save failure on {DbContextType}.", dbContext.GetType().Name);
                }
            }

            throw;
        }
    }
}
