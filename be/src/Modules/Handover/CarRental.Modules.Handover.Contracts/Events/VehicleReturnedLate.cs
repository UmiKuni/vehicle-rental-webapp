using CarRental.BuildingBlocks.Messaging;

namespace CarRental.Modules.Handover.Contracts.Events;

public sealed record VehicleReturnedLate : IIntegrationEvent
{
    public Guid EventId { get; }
    public DateTimeOffset OccurredAt { get; }
    public Guid BookingId { get; }
    public Guid VehicleId { get; }
    public Guid CustomerId { get; }
    public Guid OwnerId { get; }
    public DateTimeOffset ScheduledEndTime { get; }
    public DateTimeOffset ActualReturnTime { get; }
    public int LateHours { get; }
    public decimal LateReturnFee { get; }

    public VehicleReturnedLate(
        Guid eventId,
        DateTimeOffset occurredAt,
        Guid bookingId,
        Guid vehicleId,
        Guid customerId,
        Guid ownerId,
        DateTimeOffset scheduledEndTime,
        DateTimeOffset actualReturnTime,
        int lateHours,
        decimal lateReturnFee)
    {
        EventId = eventId;
        OccurredAt = occurredAt;
        BookingId = bookingId;
        VehicleId = vehicleId;
        CustomerId = customerId;
        OwnerId = ownerId;
        ScheduledEndTime = scheduledEndTime;
        ActualReturnTime = actualReturnTime;
        LateHours = lateHours;
        LateReturnFee = lateReturnFee;
    }
}
