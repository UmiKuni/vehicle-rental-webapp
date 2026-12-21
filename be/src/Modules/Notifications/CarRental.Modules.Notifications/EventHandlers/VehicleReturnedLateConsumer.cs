using CarRental.Modules.Handover.Contracts.Events;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Services;
using Wolverine.Attributes;

namespace CarRental.Modules.Notifications.EventHandlers;

/// <summary>
/// Wolverine consumer for <see cref="VehicleReturnedLate"/>.
/// </summary>
[StickyHandler("notifications-events")]
public sealed class VehicleReturnedLateConsumer(NotificationDeliveryService notifications)
{
    public async Task Consume(VehicleReturnedLate @event, CancellationToken cancellationToken = default)
    {
        var customerMessage =
            $"Your rental booking {@event.BookingId} was returned {@event.LateHours} hour(s) late. " +
            $"A late return surcharge of {@event.LateReturnFee:0} VND has been applied.";
        var ownerMessage =
            $"Vehicle returned {@event.LateHours} hour(s) late for booking {@event.BookingId}. " +
            $"Late return surcharge: {@event.LateReturnFee:0} VND.";

        await notifications.CreateAndDeliverAsync(
            @event.CustomerId,
            NotificationType.InApp,
            customerMessage,
            $"inapp:vehicle-returned-late:{@event.EventId}:{@event.CustomerId}",
            @event.OccurredAt,
            cancellationToken);
        await notifications.CreateAndDeliverAsync(
            @event.OwnerId,
            NotificationType.InApp,
            ownerMessage,
            $"inapp:vehicle-returned-late:{@event.EventId}:{@event.OwnerId}",
            @event.OccurredAt,
            cancellationToken);
    }
}
