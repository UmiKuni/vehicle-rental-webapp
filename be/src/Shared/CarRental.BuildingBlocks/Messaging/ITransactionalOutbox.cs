using Microsoft.EntityFrameworkCore;

namespace CarRental.BuildingBlocks.Messaging;

/// <summary>
/// Extends <see cref="IEventOutbox"/> with atomic persistence of EF Core changes
/// and outgoing integration events in the same database transaction.
/// </summary>
public interface ITransactionalOutbox : IEventOutbox
{
    /// <summary>
    /// Enlists outgoing integration events in the same database transaction as
    /// <paramref name="dbContext"/>, saves pending changes, commits the transaction,
    /// and flushes the persisted messages.
    /// </summary>
    Task SaveChangesAndPublishAsync(
        DbContext dbContext,
        IReadOnlyCollection<IIntegrationEvent> integrationEvents,
        CancellationToken cancellationToken = default);
}
