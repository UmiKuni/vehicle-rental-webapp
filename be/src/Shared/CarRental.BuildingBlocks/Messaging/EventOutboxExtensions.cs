using Microsoft.EntityFrameworkCore;

namespace CarRental.BuildingBlocks.Messaging;

/// <summary>
/// Convenience helpers for saving EF Core changes atomically with outgoing integration events
/// when backed by <see cref="ITransactionalOutbox"/>, with a safe fallback for plain
/// <see cref="IEventOutbox"/> implementations (such as unit test mocks).
/// </summary>
public static class EventOutboxExtensions
{
    public static async Task SaveChangesAndPublishAsync<TEvent>(
        this IEventOutbox outbox,
        DbContext dbContext,
        TEvent integrationEvent,
        CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(integrationEvent);

        if (outbox is ITransactionalOutbox transactionalOutbox)
        {
            await transactionalOutbox.SaveChangesAndPublishAsync(dbContext, [integrationEvent], cancellationToken);
            return;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await outbox.PublishAsync(integrationEvent, cancellationToken);
    }

    public static async Task SaveChangesAndPublishRangeAsync(
        this IEventOutbox outbox,
        DbContext dbContext,
        IReadOnlyCollection<IIntegrationEvent> integrationEvents,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(integrationEvents);

        if (outbox is ITransactionalOutbox transactionalOutbox)
        {
            await transactionalOutbox.SaveChangesAndPublishAsync(dbContext, integrationEvents, cancellationToken);
            return;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        if (integrationEvents.Count > 0)
        {
            await outbox.PublishRangeAsync(integrationEvents, cancellationToken);
        }
    }
}
