using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Services;
using CarRental.Modules.Support.Contracts.Events;

namespace CarRental.Modules.Notifications.EventHandlers;

public sealed class TicketOpenedConsumer(
    NotificationDeliveryService notifications,
    IBookingApi bookings)
{
    public async Task Consume(TicketOpened @event, CancellationToken cancellationToken = default)
    {
        var booking = await bookings.GetByIdAsync(
            @event.BookingId,
            Guid.Empty,
            isAdmin: true,
            cancellationToken);
        if (booking.IsFailure)
        {
            if (booking.Error.Code == "booking.not_found")
                return;
            throw new InvalidOperationException(booking.Error.Message);
        }

        var counterpartyId = @event.ReporterId == booking.Value.CustomerId
            ? booking.Value.OwnerId
            : booking.Value.CustomerId;
        if (counterpartyId == Guid.Empty)
            return;

        var subject = "A support ticket was opened";
        var content = $"A support ticket was opened for booking {@event.BookingId}.";
        await notifications.CreateAndDeliverAsync(
            counterpartyId,
            NotificationType.InApp,
            content,
            $"inapp:ticket-opened:{@event.EventId}:{counterpartyId}",
            @event.OccurredAt,
            cancellationToken,
            subject);
        await notifications.DeliverExternalAsync(
            counterpartyId,
            NotificationType.Email,
            content,
            $"ticket-opened:{@event.EventId}:{counterpartyId}",
            @event.OccurredAt,
            cancellationToken,
            subject);
    }
}
