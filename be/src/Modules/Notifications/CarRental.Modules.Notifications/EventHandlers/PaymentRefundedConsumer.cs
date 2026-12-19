using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Services;
using CarRental.Modules.Payments.Contracts.Events;
using Wolverine.Attributes;

namespace CarRental.Modules.Notifications.EventHandlers;

/// <summary>
/// Wolverine consumer for <see cref="PaymentRefunded"/>.
/// </summary>
[StickyHandler("notifications-events")]
public sealed class PaymentRefundedConsumer(
    NotificationDeliveryService notifications,
    IBookingApi bookings)
{
    public async Task Consume(PaymentRefunded @event, CancellationToken cancellationToken = default)
    {
        var booking = await bookings.GetByIdAsync(@event.BookingId, Guid.Empty, true, cancellationToken);
        if (booking.IsFailure)
        {
            if (booking.Error.Code == "booking.not_found")
                return;
            throw new InvalidOperationException(booking.Error.Message);
        }

        var customerId = booking.Value.CustomerId;
        var refundLabel = @event.IsFullRefund ? "A full refund" : "A refund";
        var content = $"{refundLabel} of {@event.RefundedAmount} has been issued for booking {@event.BookingId} ({@event.Reason}).";

        await notifications.CreateAndDeliverAsync(
            customerId,
            NotificationType.Email,
            content,
            $"payment-refunded:{@event.EventId}:{customerId}",
            @event.OccurredAt,
            cancellationToken);

        await notifications.CreateAndDeliverAsync(
            customerId,
            NotificationType.InApp,
            content,
            $"inapp:payment-refunded:{@event.EventId}:{customerId}",
            @event.OccurredAt,
            cancellationToken);
    }
}
