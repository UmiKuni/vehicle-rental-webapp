using CarRental.BuildingBlocks.Domain;

namespace CarRental.Modules.Handover.Entities;

internal class HandoverContext : Entity<Guid>
{
    public Guid BookingId { get; private set; }
    public Guid VehicleId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid OwnerId { get; private set; }
    public DateTimeOffset StartTime { get; private set; }
    public DateTimeOffset EndTime { get; private set; }
    public int? KmLimitPerDay { get; private set; }
    public decimal? OverKmFeePerKm { get; private set; }
    public bool IsActive { get; private set; }

    private HandoverContext() { }

    public HandoverContext(
        Guid bookingId,
        Guid vehicleId,
        Guid customerId,
        Guid ownerId,
        DateTimeOffset startTime,
        DateTimeOffset endTime,
        int? kmLimitPerDay = null,
        decimal? overKmFeePerKm = null)
    {
        Id = bookingId;
        BookingId = bookingId;
        VehicleId = vehicleId;
        CustomerId = customerId;
        OwnerId = ownerId;
        StartTime = startTime;
        EndTime = endTime;
        KmLimitPerDay = kmLimitPerDay;
        OverKmFeePerKm = overKmFeePerKm;
        IsActive = true;
    }

    public void SetOverKmPricingSnapshot(int? kmLimitPerDay, decimal? overKmFeePerKm)
    {
        KmLimitPerDay = kmLimitPerDay;
        OverKmFeePerKm = overKmFeePerKm;
    }

    public void Deactivate()
    {
        IsActive = false;
    }

    public int GetBillableDays() =>
        Math.Max(1, (int)Math.Ceiling((EndTime - StartTime).TotalDays));
}
