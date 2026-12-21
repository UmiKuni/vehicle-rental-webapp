using CarRental.Modules.Payments.Contracts.Events;
using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Services;
using Wolverine.Attributes;

namespace CarRental.Modules.Notifications.EventHandlers;

/// <summary>
/// Wolverine consumer for <see cref="PaymentSucceeded"/>.
/// </summary>
[StickyHandler("notifications-events")]
public sealed class PaymentSucceededConsumer(
    NotificationDeliveryService notifications,
    IBookingApi bookings)
{
    public async Task Consume(PaymentSucceeded @event, CancellationToken cancellationToken = default)
    {
        var booking = await bookings.GetByIdAsync(@event.BookingId, Guid.Empty, true, cancellationToken);
        if (booking.IsFailure)
        {
            if (booking.Error.Code == "booking.not_found")
                return;
            throw new InvalidOperationException(booking.Error.Message);
        }

        await notifications.CreateAndDeliverAsync(
            booking.Value.CustomerId,
            NotificationType.Email,
            $"Payment succeeded for booking {@event.BookingId}: {@event.Amount}.",
            $"payment-succeeded:{@event.EventId}:{booking.Value.CustomerId}",
            @event.OccurredAt,
            cancellationToken);
        await notifications.CreateAndDeliverAsync(
            booking.Value.CustomerId,
            NotificationType.InApp,
            $"Payment succeeded for booking {@event.BookingId}: {@event.Amount}.",
            $"inapp:payment-succeeded:{@event.EventId}:{booking.Value.CustomerId}",
            @event.OccurredAt,
            cancellationToken);
        await notifications.CreateAndDeliverAsync(
            booking.Value.OwnerId,
            NotificationType.InApp,
            $"Payment secured for booking {@event.BookingId}.",
            $"inapp:payment-succeeded:{@event.EventId}:{booking.Value.OwnerId}",
            @event.OccurredAt,
            cancellationToken);
    }
}

