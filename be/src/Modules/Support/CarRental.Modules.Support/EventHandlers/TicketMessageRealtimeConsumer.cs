using CarRental.Modules.Support.Contracts.Events;
using CarRental.Modules.Support.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace CarRental.Modules.Support.EventHandlers;

public sealed class TicketMessageRealtimeConsumer(IHubContext<SupportHub> hubContext)
{
    public async Task Consume(TicketMessageAdded @event, CancellationToken cancellationToken = default)
    {
        var payload = new { ticketId = @event.TicketId };
        var recipients = new HashSet<Guid> { @event.ReporterId };
        if (@event.CounterpartyId is { } counterpartyId)
            recipients.Add(counterpartyId);

        foreach (var recipientId in recipients)
        {
            await hubContext.Clients
                .Group(SupportHub.UserGroup(recipientId))
                .SendAsync("SupportTicketUpdated", payload, cancellationToken);
        }

        await hubContext.Clients
            .Group(SupportHub.AdminGroup)
            .SendAsync("SupportTicketUpdated", payload, cancellationToken);
    }
}
