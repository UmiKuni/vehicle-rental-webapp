using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Handover.Contracts.Events;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Services;

namespace CarRental.Modules.Notifications.EventHandlers;

public sealed class HandoverConfirmedConsumer(
    NotificationDeliveryService notifications,
    IBookingApi bookings)
{
    public async Task Consume(HandoverConfirmed @event, CancellationToken cancellationToken = default)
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

        var subject = $"{@event.Type} handover confirmed";
        var content = $"{@event.Type} handover for booking {@event.BookingId} was confirmed.";
        foreach (var userId in new[] { booking.Value.CustomerId, booking.Value.OwnerId }.Where(id => id != Guid.Empty).Distinct())
        {
            await notifications.CreateAndDeliverAsync(
                userId,
                NotificationType.InApp,
                content,
                $"inapp:handover-confirmed:{@event.EventId}:{userId}",
                @event.OccurredAt,
                cancellationToken,
                subject);
            await notifications.DeliverExternalAsync(
                userId,
                NotificationType.Email,
                content,
                $"handover-confirmed:{@event.EventId}:{userId}",
                @event.OccurredAt,
                cancellationToken,
                subject);
        }
    }
}
