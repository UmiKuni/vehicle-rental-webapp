using CarRental.Modules.Availability.Contracts;
using CarRental.Modules.Availability.Contracts.Enums;
using CarRental.Modules.Availability.Data.Repositories;
using CarRental.Modules.Bookings.Contracts.Events;
using CarRental.Modules.Handover.Contracts.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine.Attributes;

namespace CarRental.Modules.Availability.EventHandlers;

[WolverineHandler]
[StickyHandler("availability-events")]
public sealed class AvailabilityEventHandlers
{
    public Task Handle(BookingCancelled message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IVehicleCalendarRepository>(),
            services.GetRequiredService<IAvailabilityApi>(),
            ct);

    public Task Handle(BookingRejected message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IVehicleCalendarRepository>(),
            services.GetRequiredService<IAvailabilityApi>(),
            ct);

    public Task Handle(BookingExpired message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IVehicleCalendarRepository>(),
            services.GetRequiredService<IAvailabilityApi>(),
            ct);

    public Task Handle(VehicleReturnedLate message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IVehicleCalendarRepository>(),
            services.GetRequiredService<ILogger<AvailabilityEventHandlers>>(),
            ct);

    internal async Task Handle(
        VehicleReturnedLate message,
        IVehicleCalendarRepository repository,
        ILogger<AvailabilityEventHandlers> logger,
        CancellationToken ct)
    {
        if (message.VehicleId == Guid.Empty)
            return;

        var calendar = await repository.GetByVehicleIdAsync(message.VehicleId, ct);
        if (calendar is null)
            return;

        var conflictingEntries = calendar.Entries
            .Where(e => e.BookingId != message.BookingId
                        && e.Type is CalendarEntryType.Booked or CalendarEntryType.Hold
                        && e.IsActive(message.ActualReturnTime)
                        && e.TimeRange.Start < message.ActualReturnTime
                        && e.TimeRange.End > message.ScheduledEndTime)
            .ToList();

        if (conflictingEntries.Count > 0)
        {
            logger.LogWarning(
                "Late return on Booking {BookingId} (Vehicle {VehicleId}, {LateHours}h late) conflicts with {ConflictCount} upcoming reservation(s).",
                message.BookingId,
                message.VehicleId,
                message.LateHours,
                conflictingEntries.Count);
        }
    }

    internal Task Handle(
        BookingCancelled message,
        IVehicleCalendarRepository repository,
        IAvailabilityApi availabilityApi,
        CancellationToken ct) =>
        ReleaseAsync(message.BookingId, repository, availabilityApi, ct);

    internal Task Handle(
        BookingRejected message,
        IVehicleCalendarRepository repository,
        IAvailabilityApi availabilityApi,
        CancellationToken ct) =>
        ReleaseAsync(message.BookingId, repository, availabilityApi, ct);

    internal Task Handle(
        BookingExpired message,
        IVehicleCalendarRepository repository,
        IAvailabilityApi availabilityApi,
        CancellationToken ct) =>
        ReleaseAsync(message.BookingId, repository, availabilityApi, ct);

    private static async Task ReleaseAsync(
        Guid bookingId,
        IVehicleCalendarRepository repository,
        IAvailabilityApi availabilityApi,
        CancellationToken ct)
    {
        if (bookingId == Guid.Empty)
            return;

        var vehicleId = await repository.GetVehicleIdByBookingIdAsync(bookingId, ct);
        if (!vehicleId.HasValue)
            return;

        var result = await availabilityApi.ReleaseHoldAsync(vehicleId.Value, bookingId, ct);
        if (result.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to release availability hold for Booking {bookingId} on Vehicle {vehicleId.Value}: {result.Error.Code} - {result.Error.Message}");
        }
    }
}
