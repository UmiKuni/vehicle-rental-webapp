using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Services;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Contracts.Events;
using Wolverine.Attributes;

namespace CarRental.Modules.Notifications.EventHandlers;

/// <summary>
/// Wolverine consumer for <see cref="LatePaymentReceivedForExpiredBooking"/>.
/// </summary>
[StickyHandler("notifications-events")]
public sealed class LatePaymentReceivedConsumer(
    NotificationDeliveryService notifications,
    IBookingApi bookings)
{
    public async Task Consume(LatePaymentReceivedForExpiredBooking @event, CancellationToken cancellationToken = default)
    {
        var customerId = @event.CustomerId;
        if (customerId == Guid.Empty)
        {
            var booking = await bookings.GetByIdAsync(@event.BookingId, Guid.Empty, true, cancellationToken);
            if (booking.IsFailure)
            {
                if (booking.Error.Code == "booking.not_found")
                    return;
                throw new InvalidOperationException(booking.Error.Message);
            }

            customerId = booking.Value.CustomerId;
        }

        var message = @event.Method == PaymentMethod.Transfer
            ? $"Your bank transfer payment of {@event.Amount} for booking {@event.BookingId} arrived after the payment window expired, so the booking could not be confirmed. Our support team will process your full refund within 24 hours (Transaction: {@event.GatewayTransactionId})."
            : $"Your payment of {@event.Amount} for booking {@event.BookingId} arrived after the payment window expired, so the booking could not be confirmed. A full refund will be issued automatically within the next 24 hours (Transaction: {@event.GatewayTransactionId}).";

        await notifications.CreateAndDeliverAsync(
            customerId,
            NotificationType.Email,
            message,
            $"late-payment:{@event.EventId}:{customerId}",
            @event.OccurredAt,
            cancellationToken);

        await notifications.CreateAndDeliverAsync(
            customerId,
            NotificationType.InApp,
            message,
            $"inapp:late-payment:{@event.EventId}:{customerId}",
            @event.OccurredAt,
            cancellationToken);
    }
}
