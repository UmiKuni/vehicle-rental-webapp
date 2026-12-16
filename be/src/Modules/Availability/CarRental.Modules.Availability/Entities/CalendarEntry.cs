using System.Linq.Expressions;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.Modules.Availability.Contracts.Enums;

namespace CarRental.Modules.Availability.Entities;

internal class CalendarEntry : Entity<Guid>
{
    public Guid VehicleId { get; private set; }
    public CalendarEntryType Type { get; private set; }
    public DateTimeRange TimeRange { get; private set; } = null!;
    public DateTimeOffset? ExpiresAt { get; private set; }
    public Guid? BookingId { get; private set; }
    public string? Reason { get; private set; }

    private CalendarEntry() { }

    public CalendarEntry(
        Guid id,
        Guid vehicleId,
        CalendarEntryType type,
        DateTimeRange timeRange,
        DateTimeOffset? expiresAt,
        Guid? bookingId,
        string? reason = null)
    {
        Id = id;
        VehicleId = vehicleId;
        Type = type;
        TimeRange = timeRange;
        ExpiresAt = expiresAt;
        BookingId = bookingId;
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    }

    public static Expression<Func<CalendarEntry, bool>> IsActiveAtExpression(DateTimeOffset now) =>
        e => e.Type != CalendarEntryType.Hold || (e.ExpiresAt.HasValue && e.ExpiresAt.Value > now);

    public static Expression<Func<CalendarEntry, bool>> OverlapsExpression(DateTimeRange range)
    {
        var start = range.Start;
        var end = range.End;
        return e => e.TimeRange.Start < end && e.TimeRange.End > start;
    }

    public bool IsActive(DateTimeOffset now)
    {
        if (Type == CalendarEntryType.Hold)
        {
            return ExpiresAt.HasValue && ExpiresAt.Value > now;
        }

        return true;
    }

    internal void ExtendExpiry(DateTimeOffset newExpiresAt)
    {
        ExpiresAt = newExpiresAt;
    }

    internal void Confirm()
    {
        Type = CalendarEntryType.Booked;
        ExpiresAt = null;
    }
}
