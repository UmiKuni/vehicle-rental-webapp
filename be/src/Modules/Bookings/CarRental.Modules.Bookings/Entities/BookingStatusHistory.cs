using CarRental.BuildingBlocks.Domain;
using CarRental.Modules.Bookings.Contracts.Enums;

namespace CarRental.Modules.Bookings.Entities;

internal class BookingStatusHistory : Entity<Guid>
{
    public BookingId BookingId { get; private set; }
    public BookingStatus Status { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }
    public string? Reason { get; private set; }

    private BookingStatusHistory() { }

    public BookingStatusHistory(Guid id, BookingId bookingId, BookingStatus status, DateTimeOffset changedAt, string? reason)
    {
        Id = id;
        BookingId = bookingId;
        Status = status;
        ChangedAt = changedAt;
        Reason = reason is { Length: > 500 } ? reason[..500] : reason;
    }
}
