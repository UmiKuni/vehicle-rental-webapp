using CarRental.BuildingBlocks.Messaging;

namespace CarRental.Modules.Support.Contracts.Events;

public sealed record TicketMessageAdded : IIntegrationEvent
{
    public Guid EventId { get; }
    public DateTimeOffset OccurredAt { get; }
    public Guid TicketId { get; }
    public Guid ReporterId { get; }
    public Guid? CounterpartyId { get; }

    public TicketMessageAdded(
        Guid eventId,
        DateTimeOffset occurredAt,
        Guid ticketId,
        Guid reporterId,
        Guid? counterpartyId)
    {
        EventId = eventId;
        OccurredAt = occurredAt;
        TicketId = ticketId;
        ReporterId = reporterId;
        CounterpartyId = counterpartyId;
    }
}
