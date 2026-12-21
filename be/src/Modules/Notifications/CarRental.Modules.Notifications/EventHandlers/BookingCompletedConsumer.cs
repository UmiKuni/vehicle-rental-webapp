using CarRental.Modules.Bookings.Contracts.Events;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Services;

namespace CarRental.Modules.Notifications.EventHandlers;

public sealed class BookingCompletedConsumer(NotificationDeliveryService notifications)
{
    public async Task Consume(BookingCompleted @event, CancellationToken cancellationToken = default)
    {
        var subject = "Your rental booking is complete";
        var content = $"Booking {@event.BookingId} has been completed.";
        foreach (var userId in new[] { @event.CustomerId, @event.OwnerId }.Where(id => id != Guid.Empty).Distinct())
        {
            await notifications.CreateAndDeliverAsync(
                userId,
                NotificationType.InApp,
                content,
                $"inapp:booking-completed:{@event.EventId}:{userId}",
                @event.OccurredAt,
                cancellationToken,
                subject);
            await notifications.DeliverExternalAsync(
                userId,
                NotificationType.Email,
                content,
                $"booking-completed:{@event.EventId}:{userId}",
                @event.OccurredAt,
                cancellationToken,
                subject);
        }
    }
}
