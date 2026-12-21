using CarRental.Modules.Bookings.Contracts.Events;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Services;
using Wolverine.Attributes;

namespace CarRental.Modules.Notifications.EventHandlers;

/// <summary>
/// Wolverine consumer for <see cref="BookingCancelled"/>.
/// </summary>
[StickyHandler("notifications-events")]
public sealed class BookingCancelledConsumer(NotificationDeliveryService notifications)
{
    public async Task Consume(BookingCancelled @event, CancellationToken cancellationToken = default)
    {
        await notifications.CreateAndDeliverAsync(
            @event.CustomerId,
            NotificationType.InApp,
            $"Booking cancelled: {@event.Reason}. Refundable amount: {@event.RefundableAmount}.",
            $"inapp:booking-cancelled:{@event.EventId}:{@event.CustomerId}",
            @event.OccurredAt,
            cancellationToken);
        if (@event.OwnerId != Guid.Empty)
        {
            await notifications.CreateAndDeliverAsync(
                @event.OwnerId,
                NotificationType.InApp,
                $"Booking {@event.BookingId} was cancelled by {@event.CancelledBy}: {@event.Reason}.",
                $"inapp:booking-cancelled:{@event.EventId}:{@event.OwnerId}",
                @event.OccurredAt,
                cancellationToken);
            await notifications.DeliverExternalAsync(
                @event.OwnerId,
                NotificationType.Email,
                $"Booking {@event.BookingId} was cancelled by {@event.CancelledBy}: {@event.Reason}.",
                $"booking-cancelled:{@event.EventId}:{@event.OwnerId}",
                @event.OccurredAt,
                cancellationToken);
        }
        await notifications.DeliverExternalAsync(
            @event.CustomerId,
            NotificationType.Email,
            $"Booking cancelled: {@event.Reason}. Refundable amount: {@event.RefundableAmount}.",
            $"booking-cancelled:{@event.EventId}:{@event.CustomerId}",
            @event.OccurredAt,
            cancellationToken);
    }
}

