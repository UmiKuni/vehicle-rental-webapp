using CarRental.Modules.Availability.Contracts;
using CarRental.Modules.Availability.Data.Repositories;
using CarRental.Modules.Bookings.Contracts.Events;
using Microsoft.Extensions.DependencyInjection;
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
