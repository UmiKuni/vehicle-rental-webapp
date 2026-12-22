using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Availability.Contracts;
using CarRental.Modules.Availability.Data.Repositories;
using CarRental.Modules.Availability.EventHandlers;
using CarRental.Modules.Bookings.Contracts.Events;
using FluentAssertions;
using Moq;
using Xunit;

namespace CarRental.Modules.Tests.Availability;

public class AvailabilityEventHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AvailabilityEventHandlers_ShouldDelegateReleaseToAvailabilityApiOnCancelledRejectedAndExpired()
    {
        var handler = new AvailabilityEventHandlers();
        var vehicleId = Guid.NewGuid();
        var cancelledBookingId = Guid.NewGuid();
        var rejectedBookingId = Guid.NewGuid();
        var expiredBookingId = Guid.NewGuid();

        var repoMock = new Mock<IVehicleCalendarRepository>();
        repoMock.Setup(x => x.GetVehicleIdByBookingIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(vehicleId);

        var apiMock = new Mock<IAvailabilityApi>();
        apiMock.Setup(x => x.ReleaseHoldAsync(vehicleId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        await handler.Handle(
            new BookingCancelled(Guid.NewGuid(), Now, cancelledBookingId, Guid.NewGuid(), new Money(0, "VND"), new Money(500_000, "VND"), "Customer cancelled"),
            repoMock.Object,
            apiMock.Object,
            CancellationToken.None);

        await handler.Handle(
            new BookingRejected(Guid.NewGuid(), Now, rejectedBookingId, Guid.NewGuid(), "Owner declined"),
            repoMock.Object,
            apiMock.Object,
            CancellationToken.None);

        await handler.Handle(
            new BookingExpired(Guid.NewGuid(), Now, expiredBookingId, "Payment timeout"),
            repoMock.Object,
            apiMock.Object,
            CancellationToken.None);

        apiMock.Verify(x => x.ReleaseHoldAsync(vehicleId, cancelledBookingId, It.IsAny<CancellationToken>()), Times.Once);
        apiMock.Verify(x => x.ReleaseHoldAsync(vehicleId, rejectedBookingId, It.IsAny<CancellationToken>()), Times.Once);
        apiMock.Verify(x => x.ReleaseHoldAsync(vehicleId, expiredBookingId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AvailabilityEventHandlers_WhenReleaseHoldFails_ShouldThrowForWolverineRetry()
    {
        var handler = new AvailabilityEventHandlers();
        var vehicleId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();

        var repoMock = new Mock<IVehicleCalendarRepository>();
        repoMock.Setup(x => x.GetVehicleIdByBookingIdAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(vehicleId);

        var apiMock = new Mock<IAvailabilityApi>();
        apiMock.Setup(x => x.ReleaseHoldAsync(vehicleId, bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure(Error.Conflict("availability.concurrent_operation", "Busy")));

        var act = () => handler.Handle(
            new BookingCancelled(Guid.NewGuid(), Now, bookingId, Guid.NewGuid(), Money.Zero(), Money.Zero(), "Cancel"),
            repoMock.Object,
            apiMock.Object,
            CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*availability.concurrent_operation*");
    }
}
