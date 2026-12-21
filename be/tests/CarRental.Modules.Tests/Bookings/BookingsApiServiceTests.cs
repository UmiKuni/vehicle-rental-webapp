using System.Reflection;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Availability.Contracts;
using CarRental.Modules.Bookings.Contracts.Dtos;
using CarRental.Modules.Bookings.Contracts.Enums;
using CarRental.Modules.Bookings.Contracts.Events;
using CarRental.Modules.Bookings.Data;
using CarRental.Modules.Bookings.Data.Repositories;
using CarRental.Modules.Bookings.Entities;
using CarRental.Modules.Bookings.Services;
using CarRental.Modules.Bookings.Validators;
using CarRental.Modules.Fleet.Contracts;
using CarRental.Modules.Fleet.Contracts.Dtos;
using CarRental.Modules.Pricing.Contracts;
using CarRental.Modules.Pricing.Contracts.Dtos;
using CarRental.Modules.Users.Contracts;
using CarRental.Modules.Users.Contracts.Dtos;
using CarRental.Modules.Users.Contracts.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace CarRental.Modules.Tests.Bookings;

public class BookingsApiServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BookingsErrors_ShouldHaveUniqueConformingCodesAndExpectedTypes()
    {
        var errorsType = typeof(Booking).Assembly.GetType("CarRental.Modules.Bookings.Errors.BookingsErrors");
        errorsType.Should().NotBeNull();

        var propertyErrors = errorsType!
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(Error))
            .Select(p => (Name: p.Name, Error: (Error)p.GetValue(null)!))
            .ToList();

        var methodErrors = errorsType
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.ReturnType == typeof(Error) && !m.IsSpecialName)
            .Select(m =>
            {
                var args = m.GetParameters().Select(p =>
                    p.ParameterType == typeof(string) ? (object)"Pending" :
                    p.ParameterType == typeof(BookingStatus) ? BookingStatus.Pending :
                    throw new NotSupportedException()).ToArray();
                return (Name: m.Name, Error: (Error)m.Invoke(null, args)!);
            })
            .ToList();

        var allErrors = propertyErrors.Concat(methodErrors).ToList();
        allErrors.Should().NotBeEmpty();

        foreach (var (name, error) in allErrors)
        {
            error.Code.Should().MatchRegex("^booking\\.[a-z_]+$", $"Error '{name}' must use booking.* snake_case naming.");
        }

        allErrors.Select(e => e.Error.Code).Should().OnlyHaveUniqueItems();
        allErrors.Select(e => e.Name).Should().NotContain(n =>
            n.Contains("Unauthorized5E2B0A") || n.Contains("UnauthorizedBDDFB3") || n.Contains("Unauthorized6779FC"));

        allErrors.Single(e => e.Name == "NotOwner").Error.Type.Should().Be(ErrorType.Forbidden);
        allErrors.Single(e => e.Name == "NotCustomer").Error.Type.Should().Be(ErrorType.Forbidden);
        allErrors.Single(e => e.Name == "NotParticipant").Error.Type.Should().Be(ErrorType.Forbidden);
        allErrors.Single(e => e.Name == "TripInProgress").Error.Type.Should().Be(ErrorType.Conflict);
        allErrors.Single(e => e.Name == "OverKmFeeRequiresCompleted").Error.Type.Should().Be(ErrorType.Conflict);
        allErrors.Single(e => e.Name == "VehicleNotPublished").Error.Type.Should().Be(ErrorType.Conflict);
        allErrors.Single(e => e.Name == "NotFound").Error.Type.Should().Be(ErrorType.NotFound);
        allErrors.Single(e => e.Name == "ReasonRequired").Error.Type.Should().Be(ErrorType.Validation);
        allErrors.Single(e => e.Name == "InvalidStatusFilter").Error.Type.Should().Be(ErrorType.Validation);
        allErrors.Single(e => e.Name == "CustomerNotEligible").Error.Type.Should().Be(ErrorType.Validation);
        allErrors.Single(e => e.Name == "InvalidState").Error.Type.Should().Be(ErrorType.Conflict);
        allErrors.Single(e => e.Name == "TerminalState").Error.Type.Should().Be(ErrorType.Conflict);
        allErrors.Single(e => e.Name == "ConcurrentModification").Error.Type.Should().Be(ErrorType.Conflict);
    }

    [Fact]
    public async Task CreateAsync_WhenValid_ShouldRequestBookingPlaceHoldSaveAndPublishEvent()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var start = Now.AddDays(2);
        var end = Now.AddDays(5);

        var quote = new QuoteDto(
            vehicleId,
            Money.Of(2_650_000),
            Money.Of(5_000_000),
            300,
            Money.Of(5_000),
            [
                new QuoteLineDto("BaseRate", "Rent (3 days)", Money.Of(2_550_000)),
                new QuoteLineDto("CleaningFee", "Cleaning fee", Money.Of(100_000)),
                new QuoteLineDto("Deposit", "Security deposit", Money.Of(5_000_000))
            ],
            new CancellationPolicyDto([
                new CancellationTierDto(48, 100m),
                new CancellationTierDto(24, 70m),
                new CancellationTierDto(0, 0m)
            ]));

        harness.PricingMock
            .Setup(x => x.GetQuoteAsync(vehicleId, It.IsAny<DateTimeRange>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(quote));

        var result = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, start, end, "123 Nguyen Hue, HCMC"));

        result.IsSuccess.Should().BeTrue();
        var dto = result.Value;
        dto.Status.Should().Be(nameof(BookingStatus.Pending));
        dto.CustomerId.Should().Be(customerId);
        dto.OwnerId.Should().Be(harness.OwnerId);
        dto.VehicleId.Should().Be(vehicleId);
        dto.VehiclePlate.Should().Be("51A-12345");
        dto.VehicleModel.Should().Be("Toyota Camry");
        dto.CustomerName.Should().Be("Nguyen Van A");
        dto.CustomerPhone.Should().Be("0901234567");
        dto.TotalRentAmount.Should().Be(2_650_000m);
        dto.SecurityDepositAmount.Should().Be(5_000_000m);
        dto.HoldExpiresAt.Should().Be(Now.AddHours(12));
        dto.LineItems.Should().Contain(l => l.Type == "Rent" && l.Amount == 2_550_000m);
        dto.LineItems.Should().Contain(l => l.Type == "CleaningFee" && l.Amount == 100_000m);
        dto.LineItems.Should().Contain(l => l.Type == "Deposit" && l.Amount == 5_000_000m);

        var storedBooking = harness.Bookings.Values.Single();
        storedBooking.PolicySnapshot.Should().NotBeNull();
        storedBooking.PolicySnapshot!.PolicyDetailsJson.Should().Contain("\"PenaltyPercent\":30");
        storedBooking.PolicySnapshot.PolicyDetailsJson.Should().Contain("\"PenaltyPercent\":0");

        harness.AvailabilityMock.Verify(
            x => x.PlaceHoldAsync(vehicleId, dto.Id, It.IsAny<DateTimeRange>(), TimeSpan.FromHours(12), It.IsAny<CancellationToken>()),
            Times.Once);
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.OutboxMock.Verify(
            x => x.PublishAsync(
                It.Is<BookingRequested>(e =>
                    e.BookingId == dto.Id
                    && e.CustomerId == customerId
                    && e.VehicleId == vehicleId
                    && e.Total.Amount == 2_650_000
                    && e.DepositAmount.Amount == 5_000_000),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CreateAsync_WhenCustomerNotEligibleOrVehicleNotPublished_ShouldFailWithoutPlacingHold()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        harness.UsersMock
            .Setup(x => x.GetBookingEligibilityAsync(customerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingEligibilityDto(false, "CCCD is not verified.")));

        var ineligibleResult = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC"));

        ineligibleResult.IsFailure.Should().BeTrue();
        ineligibleResult.Error.Code.Should().Be("booking.customer_not_eligible");
        ineligibleResult.Error.Type.Should().Be(ErrorType.Validation);

        harness.UsersMock
            .Setup(x => x.GetBookingEligibilityAsync(customerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingEligibilityDto(true, null)));
        harness.FleetMock
            .Setup(x => x.GetVehicleSummaryAsync(vehicleId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new VehicleSummaryDto(
                vehicleId, harness.OwnerId, "Draft", Guid.NewGuid(), "Toyota", Guid.NewGuid(), "Vios",
                "51A-99999", "Auto", 5, null, GeoPoint.Create(10.77, 106.7).Value, "HCMC")));

        var unpublishedResult = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC"));

        unpublishedResult.IsFailure.Should().BeTrue();
        unpublishedResult.Error.Code.Should().Be("booking.vehicle_not_published");
        unpublishedResult.Error.Type.Should().Be(ErrorType.Conflict);

        harness.AvailabilityMock.Verify(
            x => x.PlaceHoldAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeRange>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CreateAsync_WhenSaveChangesFails_ShouldReleaseHoldAsCompensation()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        harness.DbContextMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException("Simulated DB failure"));

        var act = () => harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC"));

        await act.Should().ThrowAsync<DbUpdateException>();
        harness.AvailabilityMock.Verify(
            x => x.ReleaseHoldAsync(vehicleId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ApproveAsync_And_RejectAsync_ShouldTransitionPublishAndReleaseHold()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(3), Now.AddDays(5), "HCMC"));
        created.IsSuccess.Should().BeTrue();

        var approveResult = await harness.Service.ApproveAsync(created.Value.Id, harness.OwnerId);
        approveResult.IsSuccess.Should().BeTrue();
        approveResult.Value.Status.Should().Be(nameof(BookingStatus.Confirmed));
        approveResult.Value.HoldExpiresAt.Should().Be(Now.AddHours(2));

        harness.OutboxMock.Verify(
            x => x.PublishAsync(
                It.Is<BookingConfirmed>(e =>
                    e.BookingId == created.Value.Id
                    && e.PayableAmount.Amount == 7_000_000
                    && e.DepositPortion.Amount == 5_000_000
                    && e.PaymentDeadline == Now.AddHours(2)),
                It.IsAny<CancellationToken>()),
            Times.Once);

        // Second booking for reject test
        var created2 = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(6), Now.AddDays(8), "HCMC"));
        created2.IsSuccess.Should().BeTrue();

        var emptyReasonReject = await harness.Service.RejectAsync(created2.Value.Id, harness.OwnerId, "   ");
        emptyReasonReject.IsFailure.Should().BeTrue();
        emptyReasonReject.Error.Code.Should().Be("booking.reason_required");

        var rejectResult = await harness.Service.RejectAsync(created2.Value.Id, harness.OwnerId, "Vehicle scheduled for service");
        rejectResult.IsSuccess.Should().BeTrue();
        rejectResult.Value.Status.Should().Be(nameof(BookingStatus.Rejected));

        harness.AvailabilityMock.Verify(
            x => x.ReleaseHoldAsync(vehicleId, created2.Value.Id, It.IsAny<CancellationToken>()),
            Times.Once);
        harness.OutboxMock.Verify(
            x => x.PublishAsync(
                It.Is<BookingRejected>(e =>
                    e.BookingId == created2.Value.Id
                    && e.OwnerId == harness.OwnerId
                    && e.Reason == "Vehicle scheduled for service"),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ApproveAsync_WhenSaveChangesFails_ShouldRestoreOriginalPendingHoldExpiry()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(3), Now.AddDays(5), "HCMC"));
        created.IsSuccess.Should().BeTrue();
        var originalHoldExpiry = Now.Add(Booking.PendingHoldDuration);

        harness.DbContextMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Concurrent edit during approve"));

        var approveResult = await harness.Service.ApproveAsync(created.Value.Id, harness.OwnerId);
        approveResult.IsFailure.Should().BeTrue();
        approveResult.Error.Code.Should().Be("booking.concurrent_modification");

        harness.AvailabilityMock.Verify(
            x => x.ExtendHoldAsync(vehicleId, created.Value.Id, Now.AddHours(2), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()),
            Times.Once);
        harness.AvailabilityMock.Verify(
            x => x.ExtendHoldAsync(vehicleId, created.Value.Id, originalHoldExpiry, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task MarkPaidAsync_WhenSaveFailsAndReloadedBookingIsCancelled_ShouldReleaseStrandedBookedSlot()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(3), Now.AddDays(5), "HCMC"));
        created.IsSuccess.Should().BeTrue();
        (await harness.Service.ApproveAsync(created.Value.Id, harness.OwnerId)).IsSuccess.Should().BeTrue();

        var cancelledInDb = harness.Bookings[created.Value.Id];
        cancelledInDb.Cancel(customerId, "Customer cancelled concurrently", Now).IsSuccess.Should().BeTrue();

        var staleConfirmed = Booking.Request(
            customerId,
            harness.OwnerId,
            vehicleId,
            DateTimeRange.Create(Now.AddDays(3), Now.AddDays(5)).Value,
            "HCMC",
            Money.Of(2_000_000),
            null,
            Money.Of(5_000_000),
            null,
            Now,
            bookingId: BookingId.From(created.Value.Id)).Value;
        staleConfirmed.Approve(harness.OwnerId, Now).IsSuccess.Should().BeTrue();

        var repoMock = new Mock<IBookingRepository>();
        repoMock.Setup(x => x.GetByIdAsync(It.IsAny<BookingId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(staleConfirmed);
        repoMock.Setup(x => x.GetByIdReadOnlyAsync(It.IsAny<BookingId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(cancelledInDb);

        var dbMock = new Mock<BookingDbContext>(new DbContextOptionsBuilder<BookingDbContext>().Options);
        dbMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Booking cancelled concurrently"));

        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(x => x.GetUtcNow()).Returns(Now);

        var service = new BookingApiService(
            dbMock.Object,
            repoMock.Object,
            harness.UsersMock.Object,
            harness.FleetMock.Object,
            harness.PricingMock.Object,
            harness.AvailabilityMock.Object,
            harness.OutboxMock.Object,
            clockMock.Object);

        var result = await service.MarkPaidAsync(staleConfirmed.Id.Value, paymentId, Now);
        result.IsFailure.Should().BeTrue();
        repoMock.Verify(x => x.ClearChangeTracker(), Times.Once);
        harness.AvailabilityMock.Verify(
            x => x.ReleaseHoldAsync(vehicleId, staleConfirmed.Id.Value, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CancelAsync_WhenPaidWithPolicy_ShouldCalculatePenaltyRefundReleaseHoldAndPublishEvent()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        // Start is 30 hours after Now -> matches 24h tier (RefundPercent = 70 => PenaltyPercent = 30)
        var start = Now.AddHours(30);
        var end = start.AddDays(2);

        harness.PricingMock
            .Setup(x => x.GetQuoteAsync(vehicleId, It.IsAny<DateTimeRange>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new QuoteDto(
                vehicleId,
                Money.Of(2_000_000),
                Money.Of(5_000_000),
                300,
                null,
                [
                    new QuoteLineDto("BaseRate", "Rent", Money.Of(2_000_000)),
                    new QuoteLineDto("Deposit", "Deposit", Money.Of(5_000_000))
                ],
                new CancellationPolicyDto([
                    new CancellationTierDto(48, 100m),
                    new CancellationTierDto(24, 70m),
                    new CancellationTierDto(0, 0m)
                ]))));

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, start, end, "HCMC"));
        created.IsSuccess.Should().BeTrue();

        (await harness.Service.ApproveAsync(created.Value.Id, harness.OwnerId)).IsSuccess.Should().BeTrue();
        (await harness.Service.MarkPaidAsync(created.Value.Id, Guid.NewGuid(), Now)).IsSuccess.Should().BeTrue();

        var cancelResult = await harness.Service.CancelAsync(created.Value.Id, customerId, "Change of plans");
        cancelResult.IsSuccess.Should().BeTrue();
        cancelResult.Value.Status.Should().Be(nameof(BookingStatus.Cancelled));
        cancelResult.Value.TotalPaid.Should().Be(7_000_000m);
        cancelResult.Value.PenaltyAmount.Should().Be(600_000m); // 30% of 2,000,000
        cancelResult.Value.RefundAmount.Should().Be(6_400_000m); // 1,400,000 + 5,000,000

        harness.AvailabilityMock.Verify(
            x => x.ReleaseHoldAsync(vehicleId, created.Value.Id, It.IsAny<CancellationToken>()),
            Times.Once);
        harness.OutboxMock.Verify(
            x => x.PublishAsync(
                It.Is<BookingCancelled>(e =>
                    e.BookingId == created.Value.Id
                    && e.PenaltyAmount.Amount == 600_000
                    && e.RefundableAmount.Amount == 6_400_000
                    && e.CancelledBy == "Customer"
                    && e.OwnerId == harness.OwnerId),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task OwnerCancelAsync_WhenPaid_ShouldRefund100PercentReleaseHoldAndPublishOwnerCancelledEvent()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var start = Now.AddDays(2);
        var end = start.AddDays(2);

        var created = (await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, start, end, "HCMC"))).Value;

        // Pending cannot be owner-cancelled (must use Reject)
        var pendingAttempt = await harness.Service.OwnerCancelAsync(created.Id, harness.OwnerId, "Unavailable");
        pendingAttempt.IsFailure.Should().BeTrue();
        pendingAttempt.Error.Code.Should().Be("booking.invalid_state");

        (await harness.Service.ApproveAsync(created.Id, harness.OwnerId)).IsSuccess.Should().BeTrue();
        (await harness.Service.MarkPaidAsync(created.Id, Guid.NewGuid(), Now.AddMinutes(5))).IsSuccess.Should().BeTrue();

        // Non-owner cannot cancel
        var nonOwnerAttempt = await harness.Service.OwnerCancelAsync(created.Id, customerId, "Not owner");
        nonOwnerAttempt.IsFailure.Should().BeTrue();
        nonOwnerAttempt.Error.Code.Should().Be("booking.not_owner");
        nonOwnerAttempt.Error.Type.Should().Be(ErrorType.Forbidden);

        var result = await harness.Service.OwnerCancelAsync(created.Id, harness.OwnerId, "Vehicle breakdown");
        result.IsSuccess.Should().BeTrue();
        result.Value.Status.Should().Be(nameof(BookingStatus.Cancelled));
        result.Value.TotalPaid.Should().Be(7_000_000m);
        result.Value.PenaltyAmount.Should().Be(0m);
        result.Value.RefundAmount.Should().Be(7_000_000m);
        result.Value.CancellationReason.Should().Be("Vehicle breakdown");

        harness.AvailabilityMock.Verify(
            x => x.ReleaseHoldAsync(vehicleId, created.Id, It.IsAny<CancellationToken>()),
            Times.Once);
        harness.OutboxMock.Verify(
            x => x.PublishAsync(
                It.Is<BookingCancelled>(e =>
                    e.BookingId == created.Id
                    && e.CustomerId == customerId
                    && e.OwnerId == harness.OwnerId
                    && e.CancelledBy == "Owner"
                    && e.PenaltyAmount.Amount == 0
                    && e.RefundableAmount.Amount == 7_000_000),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task MarkPaid_StartTrip_And_CompleteTrip_ShouldTransitionAndPublishEvents()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC"));
        var bookingId = created.Value.Id;

        (await harness.Service.ApproveAsync(bookingId, harness.OwnerId)).IsSuccess.Should().BeTrue();

        var paidAt = Now.AddMinutes(15);
        (await harness.Service.MarkPaidAsync(bookingId, Guid.NewGuid(), paidAt)).IsSuccess.Should().BeTrue();
        harness.AvailabilityMock.Verify(
            x => x.ConfirmHoldAsync(vehicleId, bookingId, It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()),
            Times.Once);
        harness.OutboxMock.Verify(
            x => x.PublishAsync(It.Is<BookingPaid>(e => e.BookingId == bookingId), It.IsAny<CancellationToken>()),
            Times.Once);

        (await harness.Service.StartTripAsync(bookingId, Now.AddDays(2))).IsSuccess.Should().BeTrue();
        harness.Bookings[bookingId].Status.Should().Be(BookingStatus.InProgress);

        (await harness.Service.CompleteTripAsync(bookingId, 150_000m, Now.AddDays(4))).IsSuccess.Should().BeTrue();
        harness.Bookings[bookingId].Status.Should().Be(BookingStatus.Completed);
        harness.Bookings[bookingId].LineItems.Should().Contain(l =>
            l.Type == BookingLineItemType.OverKmFee && l.Amount.Amount == 150_000);

        harness.OutboxMock.Verify(
            x => x.PublishAsync(It.Is<BookingCompleted>(e => e.BookingId == bookingId), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CompleteTripAsync_WithNegativeOverKmFee_ShouldFailWithoutSavingOrPublishing()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC"));
        var bookingId = created.Value.Id;

        (await harness.Service.ApproveAsync(bookingId, harness.OwnerId)).IsSuccess.Should().BeTrue();
        (await harness.Service.MarkPaidAsync(bookingId, Guid.NewGuid(), Now.AddMinutes(15))).IsSuccess.Should().BeTrue();
        (await harness.Service.StartTripAsync(bookingId, Now.AddDays(2))).IsSuccess.Should().BeTrue();

        var completeResult = await harness.Service.CompleteTripAsync(bookingId, -50_000m, Now.AddDays(4));

        completeResult.IsFailure.Should().BeTrue();
        completeResult.Error.Code.Should().Be("booking.invalid_fee");
        harness.Bookings[bookingId].Status.Should().Be(BookingStatus.InProgress);
        harness.OutboxMock.Verify(
            x => x.PublishAsync(It.IsAny<BookingCompleted>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ApproveAsync_AtTPlus11h_ShouldExtendHoldToTPlus13hAndAllowMarkPaidAtTPlus12h30m()
    {
        var currentTime = Now;
        var harness = CreateHarness();
        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(x => x.GetUtcNow()).Returns(() => currentTime);

        var repoMock = new Mock<IBookingRepository>();
        repoMock.Setup(x => x.Add(It.IsAny<Booking>())).Callback((Booking b) => harness.Bookings[b.Id.Value] = b);
        repoMock.Setup(x => x.GetByIdAsync(It.IsAny<BookingId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BookingId id, CancellationToken _) => harness.Bookings.GetValueOrDefault(id.Value));
        repoMock.Setup(x => x.GetByIdReadOnlyAsync(It.IsAny<BookingId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BookingId id, CancellationToken _) => harness.Bookings.GetValueOrDefault(id.Value));

        var service = new BookingApiService(
            harness.DbContextMock.Object,
            repoMock.Object,
            harness.UsersMock.Object,
            harness.FleetMock.Object,
            harness.PricingMock.Object,
            harness.AvailabilityMock.Object,
            harness.OutboxMock.Object,
            clockMock.Object);

        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var created = await service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(3), Now.AddDays(5), "HCMC"));
        created.IsSuccess.Should().BeTrue();
        var bookingId = created.Value.Id;

        // Owner approves at T+11h -> PaymentDeadline = T+13h
        currentTime = Now.AddHours(11);
        var approved = await service.ApproveAsync(bookingId, harness.OwnerId);
        approved.IsSuccess.Should().BeTrue();
        approved.Value.HoldExpiresAt.Should().Be(Now.AddHours(13));

        harness.AvailabilityMock.Verify(
            x => x.ExtendHoldAsync(vehicleId, bookingId, Now.AddHours(13), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()),
            Times.Once);

        var rentalDetails = await service.GetRentalDetailsAsync(bookingId);
        rentalDetails.IsSuccess.Should().BeTrue();
        rentalDetails.Value.PaymentDeadline.Should().Be(Now.AddHours(13));

        // Customer pays at T+12h30m -> MarkPaidAsync succeeds and confirms hold
        currentTime = Now.AddHours(12).AddMinutes(30);
        var markPaid = await service.MarkPaidAsync(bookingId, Guid.NewGuid(), currentTime);
        markPaid.IsSuccess.Should().BeTrue();
        harness.Bookings[bookingId].Status.Should().Be(BookingStatus.Paid);
        harness.AvailabilityMock.Verify(
            x => x.ConfirmHoldAsync(vehicleId, bookingId, It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ApproveAsync_After12hPendingHoldExpired_ShouldRejectWithHoldExpired()
    {
        var currentTime = Now;
        var harness = CreateHarness();
        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(x => x.GetUtcNow()).Returns(() => currentTime);

        var repoMock = new Mock<IBookingRepository>();
        repoMock.Setup(x => x.Add(It.IsAny<Booking>())).Callback((Booking b) => harness.Bookings[b.Id.Value] = b);
        repoMock.Setup(x => x.GetByIdAsync(It.IsAny<BookingId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BookingId id, CancellationToken _) => harness.Bookings.GetValueOrDefault(id.Value));
        repoMock.Setup(x => x.GetByIdReadOnlyAsync(It.IsAny<BookingId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BookingId id, CancellationToken _) => harness.Bookings.GetValueOrDefault(id.Value));

        var service = new BookingApiService(
            harness.DbContextMock.Object,
            repoMock.Object,
            harness.UsersMock.Object,
            harness.FleetMock.Object,
            harness.PricingMock.Object,
            harness.AvailabilityMock.Object,
            harness.OutboxMock.Object,
            clockMock.Object);

        var created = await service.CreateAsync(
            Guid.NewGuid(),
            new CreateBookingRequest(Guid.NewGuid(), Now.AddDays(3), Now.AddDays(5), "HCMC"));
        var bookingId = created.Value.Id;

        // T+12h01m before expiration job runs
        currentTime = Now.AddHours(12).AddMinutes(1);
        var approveResult = await service.ApproveAsync(bookingId, harness.OwnerId);

        approveResult.IsFailure.Should().BeTrue();
        approveResult.Error.Code.Should().Be("booking.hold_expired");
        harness.Bookings[bookingId].Status.Should().Be(BookingStatus.Pending);
        harness.AvailabilityMock.Verify(
            x => x.ExtendHoldAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ApproveAsync_WhenExtendHoldFails_ShouldAbortAndKeepBookingPending()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(3), Now.AddDays(5), "HCMC"));
        var bookingId = created.Value.Id;

        harness.DbContextMock.Invocations.Clear();
        harness.OutboxMock.Invocations.Clear();
        harness.AvailabilityMock
            .Setup(x => x.ExtendHoldAsync(vehicleId, bookingId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure(Error.NotFound("availability.hold_not_found_or_expired", "Hold expired.")));

        var approveResult = await harness.Service.ApproveAsync(bookingId, harness.OwnerId);

        approveResult.IsFailure.Should().BeTrue();
        approveResult.Error.Code.Should().Be("availability.hold_not_found_or_expired");
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.OutboxMock.Verify(x => x.PublishAsync(It.IsAny<BookingConfirmed>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MarkPaidAsync_WhenConfirmHoldFails_ShouldReturnFailureWithoutSavingPaidStatus()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(3), Now.AddDays(5), "HCMC"));
        var bookingId = created.Value.Id;

        (await harness.Service.ApproveAsync(bookingId, harness.OwnerId)).IsSuccess.Should().BeTrue();

        harness.DbContextMock.Invocations.Clear();
        harness.OutboxMock.Invocations.Clear();
        harness.AvailabilityMock
            .Setup(x => x.ConfirmHoldAsync(vehicleId, bookingId, It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure(Error.NotFound("availability.hold_not_found_or_expired", "Hold expired.")));

        var markPaidResult = await harness.Service.MarkPaidAsync(bookingId, Guid.NewGuid(), Now.AddMinutes(10));

        markPaidResult.IsFailure.Should().BeTrue();
        markPaidResult.Error.Code.Should().Be("availability.hold_not_found_or_expired");
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.OutboxMock.Verify(x => x.PublishAsync(It.IsAny<BookingPaid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetMyBookings_And_GetById_ShouldValidateFilterAndParticipantAccess()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC"));

        var invalidFilter = await harness.Service.GetMyBookingsAsync(customerId, "NotAStatus");
        invalidFilter.IsFailure.Should().BeTrue();
        invalidFilter.Error.Code.Should().Be("booking.invalid_status_filter");

        var myBookings = await harness.Service.GetMyBookingsAsync(customerId, "Pending", page: 1, pageSize: 10);
        myBookings.IsSuccess.Should().BeTrue();
        myBookings.Value.Items.Should().ContainSingle(b => b.Id == created.Value.Id);

        var strangerResult = await harness.Service.GetByIdAsync(created.Value.Id, Guid.NewGuid(), isAdmin: false);
        strangerResult.IsFailure.Should().BeTrue();
        strangerResult.Error.Code.Should().Be("booking.not_participant");
        strangerResult.Error.Type.Should().Be(ErrorType.Forbidden);

        var adminResult = await harness.Service.GetByIdAsync(created.Value.Id, Guid.NewGuid(), isAdmin: true);
        adminResult.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task ApproveAsync_And_CancelAsync_WhenConcurrencyConflict_ShouldReturnConcurrentModificationWithoutPublishingEvents()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC"));
        created.IsSuccess.Should().BeTrue();

        harness.DbContextMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException());

        var approveResult = await harness.Service.ApproveAsync(created.Value.Id, harness.OwnerId);
        approveResult.IsFailure.Should().BeTrue();
        approveResult.Error.Code.Should().Be("booking.concurrent_modification");
        approveResult.Error.Type.Should().Be(ErrorType.Conflict);

        var cancelResult = await harness.Service.CancelAsync(created.Value.Id, customerId, "Change of plans");
        cancelResult.IsFailure.Should().BeTrue();
        cancelResult.Error.Code.Should().Be("booking.concurrent_modification");
        cancelResult.Error.Type.Should().Be(ErrorType.Conflict);

        harness.OutboxMock.Verify(
            x => x.PublishAsync(It.IsAny<BookingConfirmed>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.OutboxMock.Verify(
            x => x.PublishAsync(It.IsAny<BookingCancelled>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CancelAsync_And_AdminCancelAsync_WhenReasonIsBlank_ShouldReturnReasonRequired()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC"));
        created.IsSuccess.Should().BeTrue();

        var cancelResult = await harness.Service.CancelAsync(created.Value.Id, customerId, "   ");
        cancelResult.IsFailure.Should().BeTrue();
        cancelResult.Error.Code.Should().Be("booking.reason_required");

        var adminCancelResult = await harness.Service.AdminCancelAsync(created.Value.Id, Guid.NewGuid(), "   ", "Customer");
        adminCancelResult.IsFailure.Should().BeTrue();
        adminCancelResult.Error.Code.Should().Be("booking.reason_required");
    }

    [Fact]
    public async Task AdminCancelAsync_ShouldApplyPenaltyPartyCalculationAndValidatePenaltyParty()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var adminId = Guid.NewGuid();

        // Start is 30 hours after Now -> matches 24h tier (PenaltyPercent = 30)
        var start = Now.AddHours(30);
        var end = start.AddDays(2);

        // 1. PenaltyParty = Customer -> applies cancellation policy split
        var booking1 = (await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, start, end, "HCMC"))).Value;
        (await harness.Service.ApproveAsync(booking1.Id, harness.OwnerId)).IsSuccess.Should().BeTrue();
        (await harness.Service.MarkPaidAsync(booking1.Id, Guid.NewGuid(), Now)).IsSuccess.Should().BeTrue();

        var invalidParty = await harness.Service.AdminCancelAsync(booking1.Id, adminId, "Policy breach", "InvalidParty");
        invalidParty.IsFailure.Should().BeTrue();
        invalidParty.Error.Code.Should().Be("booking.invalid_penalty_party");
        invalidParty.Error.Type.Should().Be(ErrorType.Validation);

        var customerFault = await harness.Service.AdminCancelAsync(booking1.Id, adminId, "Customer no-show", "Customer");
        customerFault.IsSuccess.Should().BeTrue();
        customerFault.Value.Status.Should().Be(nameof(BookingStatus.Cancelled));
        harness.OutboxMock.Verify(
            x => x.PublishAsync(
                It.Is<BookingCancelled>(e =>
                    e.BookingId == booking1.Id
                    && e.PenaltyAmount.Amount == 600_000
                    && e.RefundableAmount.Amount == 6_400_000
                    && e.CancelledBy == "Admin"
                    && e.OwnerId == harness.OwnerId),
                It.IsAny<CancellationToken>()),
            Times.Once);

        // 2. PenaltyParty = Owner -> zero penalty, full refund (rent + deposit = 7,000,000)
        var booking2 = (await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, start.AddDays(5), end.AddDays(5), "HCMC"))).Value;
        (await harness.Service.ApproveAsync(booking2.Id, harness.OwnerId)).IsSuccess.Should().BeTrue();
        (await harness.Service.MarkPaidAsync(booking2.Id, Guid.NewGuid(), Now)).IsSuccess.Should().BeTrue();

        var ownerFault = await harness.Service.AdminCancelAsync(booking2.Id, adminId, "Owner unavailable", "Owner");
        ownerFault.IsSuccess.Should().BeTrue();
        harness.OutboxMock.Verify(
            x => x.PublishAsync(
                It.Is<BookingCancelled>(e =>
                    e.BookingId == booking2.Id
                    && e.PenaltyAmount.Amount == 0
                    && e.RefundableAmount.Amount == 7_000_000
                    && e.CancelledBy == "Admin"
                    && e.OwnerId == harness.OwnerId),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public void RequestValidators_ShouldRejectInvalidInputsWithConformingErrorCodes()
    {
        var createValidator = new CreateBookingRequestValidator();
        var validCreate = createValidator.Validate(new CreateBookingRequest(
            Guid.NewGuid(), Now.AddDays(2), Now.AddDays(4), "123 Nguyen Hue, HCMC"));
        validCreate.IsValid.Should().BeTrue();

        var badVehicle = createValidator.Validate(new CreateBookingRequest(
            Guid.Empty, Now.AddDays(2), Now.AddDays(4), "HCMC"));
        badVehicle.IsValid.Should().BeFalse();
        badVehicle.Errors.Should().Contain(e => e.ErrorCode == "booking.invalid_vehicle");

        var badPeriod = createValidator.Validate(new CreateBookingRequest(
            Guid.NewGuid(), default, default, "HCMC"));
        badPeriod.IsValid.Should().BeFalse();
        badPeriod.Errors.Should().Contain(e => e.ErrorCode == "booking.invalid_period");

        var badDuration = createValidator.Validate(new CreateBookingRequest(
            Guid.NewGuid(), Now.AddDays(4), Now.AddDays(2), "HCMC"));
        badDuration.IsValid.Should().BeFalse();
        badDuration.Errors.Should().Contain(e => e.ErrorCode == "booking.invalid_duration");

        var badLocation = createValidator.Validate(new CreateBookingRequest(
            Guid.NewGuid(), Now.AddDays(2), Now.AddDays(4), "   "));
        badLocation.IsValid.Should().BeFalse();
        badLocation.Errors.Should().Contain(e => e.ErrorCode == "booking.invalid_location");

        var rejectValidator = new RejectBookingRequestValidator();
        rejectValidator.Validate(new RejectBookingRequest("Valid reason")).IsValid.Should().BeTrue();
        var badReject = rejectValidator.Validate(new RejectBookingRequest("   "));
        badReject.IsValid.Should().BeFalse();
        badReject.Errors.Should().Contain(e => e.ErrorCode == "booking.reason_required");

        var cancelValidator = new CancelBookingRequestValidator();
        cancelValidator.Validate(new CancelBookingRequest("Schedule changed")).IsValid.Should().BeTrue();
        var badCancel = cancelValidator.Validate(new CancelBookingRequest(""));
        badCancel.IsValid.Should().BeFalse();
        badCancel.Errors.Should().Contain(e => e.ErrorCode == "booking.reason_required");

        var adminCancelValidator = new AdminCancelBookingRequestValidator();
        adminCancelValidator.Validate(new AdminCancelBookingRequest("Policy violation", string.Empty)).IsValid.Should().BeTrue();
        adminCancelValidator.Validate(new AdminCancelBookingRequest("Policy violation", "Owner")).IsValid.Should().BeTrue();
        adminCancelValidator.Validate(new AdminCancelBookingRequest("Policy violation", "None")).IsValid.Should().BeTrue();
        var badPenaltyParty = adminCancelValidator.Validate(new AdminCancelBookingRequest("Policy violation", "Driver"));
        badPenaltyParty.IsValid.Should().BeFalse();
        badPenaltyParty.Errors.Should().Contain(e => e.ErrorCode == "booking.invalid_penalty_party");
        var badAdminCancel = adminCancelValidator.Validate(new AdminCancelBookingRequest("  ", "Owner"));
        badAdminCancel.IsValid.Should().BeFalse();
        badAdminCancel.Errors.Should().Contain(e => e.ErrorCode == "booking.reason_required");

        var badPurpose = createValidator.Validate(new CreateBookingRequest(
            Guid.NewGuid(), Now.AddDays(2), Now.AddDays(4), "HCMC", Purpose: "Racing"));
        badPurpose.IsValid.Should().BeFalse();
        badPurpose.Errors.Should().Contain(e => e.ErrorCode == "booking.invalid_rental_purpose");

        var otherWithoutNote = createValidator.Validate(new CreateBookingRequest(
            Guid.NewGuid(), Now.AddDays(2), Now.AddDays(4), "HCMC", Purpose: "Other", PurposeNote: "   "));
        otherWithoutNote.IsValid.Should().BeFalse();
        otherWithoutNote.Errors.Should().Contain(e => e.ErrorCode == "booking.purpose_note_required");

        var tooLongNote = createValidator.Validate(new CreateBookingRequest(
            Guid.NewGuid(), Now.AddDays(2), Now.AddDays(4), "HCMC", Purpose: "Business", PurposeNote: new string('x', Booking.MaxPurposeNoteLength + 1)));
        tooLongNote.IsValid.Should().BeFalse();
        tooLongNote.Errors.Should().Contain(e => e.ErrorCode == "booking.purpose_note_too_long");

        createValidator.Validate(new CreateBookingRequest(
            Guid.NewGuid(), Now.AddDays(2), Now.AddDays(4), "HCMC", Purpose: "Other", PurposeNote: "Company retreat"))
            .IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task CreateAsync_WithPurpose_ShouldPersistAndProjectAcrossDtos()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        var invalidPurpose = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC", Purpose: "Unknown"));
        invalidPurpose.IsFailure.Should().BeTrue();
        invalidPurpose.Error.Code.Should().Be("booking.invalid_rental_purpose");

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC", Purpose: "Other", PurposeNote: "  Airport pickup for VIP  "));
        created.IsSuccess.Should().BeTrue();
        created.Value.Purpose.Should().Be(nameof(RentalPurpose.Other));
        created.Value.PurposeNote.Should().Be("Airport pickup for VIP");

        var summaries = await harness.Service.GetMyBookingsAsync(customerId);
        summaries.IsSuccess.Should().BeTrue();
        summaries.Value.Items.Should().ContainSingle(s =>
            s.Id == created.Value.Id
            && s.Purpose == nameof(RentalPurpose.Other)
            && s.PurposeNote == "Airport pickup for VIP");

        var rentalDetails = await harness.Service.GetRentalDetailsAsync(created.Value.Id);
        rentalDetails.IsSuccess.Should().BeTrue();
        rentalDetails.Value.Purpose.Should().Be(nameof(RentalPurpose.Other));
        rentalDetails.Value.PurposeNote.Should().Be("Airport pickup for VIP");
        rentalDetails.Value.VehicleType.Should().Be("Car");
    }

    [Fact]
    public async Task CreateAsync_ShouldEnforceDriverLicenseCompatibilityByVehicleType()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var carId = Guid.NewGuid();
        var motorbikeId = Guid.NewGuid();

        harness.FleetMock.Setup(x => x.GetVehicleSummaryAsync(carId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new VehicleSummaryDto(
                carId, harness.OwnerId, "Published", Guid.NewGuid(), "Toyota", Guid.NewGuid(), "Camry",
                "51A-12345", "Auto", 5, null, GeoPoint.Create(10.7769, 106.7009).Value, "HCMC", "Car")));

        harness.FleetMock.Setup(x => x.GetVehicleSummaryAsync(motorbikeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new VehicleSummaryDto(
                motorbikeId, harness.OwnerId, "Published", Guid.NewGuid(), "Honda", Guid.NewGuid(), "Vision",
                "59P1-12345", "Auto", 2, null, GeoPoint.Create(10.7769, 106.7009).Value, "HCMC", "Motorbike")));

        // A1-only customer: blocked from Car, allowed for Motorbike
        harness.UsersMock.Setup(x => x.GetBookingEligibilityAsync(customerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingEligibilityDto(true, null, [LicenseClass.A1])));

        var carWithA1 = await harness.Service.CreateAsync(
            customerId, new CreateBookingRequest(carId, Now.AddDays(2), Now.AddDays(4), "HCMC"));
        carWithA1.IsFailure.Should().BeTrue();
        carWithA1.Error.Code.Should().Be("booking.incompatible_driver_license");
        carWithA1.Error.Type.Should().Be(ErrorType.Validation);

        harness.AvailabilityMock.Verify(
            x => x.PlaceHoldAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeRange>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()),
            Times.Never);

        var bikeWithA1 = await harness.Service.CreateAsync(
            customerId, new CreateBookingRequest(motorbikeId, Now.AddDays(2), Now.AddDays(4), "HCMC"));
        bikeWithA1.IsSuccess.Should().BeTrue();
        bikeWithA1.Value.VehicleType.Should().Be("Motorbike");

        var myBookings = await harness.Service.GetMyBookingsAsync(customerId);
        myBookings.Value.Items.Should().ContainSingle(b => b.Id == bikeWithA1.Value.Id && b.VehicleType == "Motorbike");

        var rentalDetails = await harness.Service.GetRentalDetailsAsync(bikeWithA1.Value.Id);
        rentalDetails.Value.VehicleType.Should().Be("Motorbike");

        // B2-only customer: blocked from Motorbike, allowed for Car
        harness.UsersMock.Setup(x => x.GetBookingEligibilityAsync(customerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingEligibilityDto(true, null, [LicenseClass.B2])));

        var bikeWithB2 = await harness.Service.CreateAsync(
            customerId, new CreateBookingRequest(motorbikeId, Now.AddDays(5), Now.AddDays(7), "HCMC"));
        bikeWithB2.IsFailure.Should().BeTrue();
        bikeWithB2.Error.Code.Should().Be("booking.incompatible_driver_license");

        var carWithB2 = await harness.Service.CreateAsync(
            customerId, new CreateBookingRequest(carId, Now.AddDays(5), Now.AddDays(7), "HCMC"));
        carWithB2.IsSuccess.Should().BeTrue();
        carWithB2.Value.VehicleType.Should().Be("Car");

        // IDP customer: allowed for both Car and Motorbike
        harness.UsersMock.Setup(x => x.GetBookingEligibilityAsync(customerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingEligibilityDto(true, null, [LicenseClass.IDP])));

        var bikeWithIdp = await harness.Service.CreateAsync(
            customerId, new CreateBookingRequest(motorbikeId, Now.AddDays(8), Now.AddDays(10), "HCMC"));
        bikeWithIdp.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CreateAsync_ShouldSnapshotKmLimitAndOverKmFeeAndExposeInRentalDetails()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();

        harness.PricingMock
            .Setup(x => x.GetQuoteAsync(vehicleId, It.IsAny<DateTimeRange>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new QuoteDto(
                vehicleId,
                Money.Of(2_000_000),
                Money.Of(5_000_000),
                220,
                Money.Of(6_500),
                [new QuoteLineDto("BaseRate", "Rent", Money.Of(2_000_000))],
                null)));

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(2), Now.AddDays(4), "HCMC"));
        created.IsSuccess.Should().BeTrue();

        var details = await harness.Service.GetRentalDetailsAsync(created.Value.Id);
        details.IsSuccess.Should().BeTrue();
        details.Value.KmLimitPerDay.Should().Be(220);
        details.Value.OverKmFeePerKm.Should().Be(6_500m);
    }

    [Fact]
    public async Task CreateAndCancel_WithUsdCurrency_ShouldPreserveCurrency()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        harness.PricingMock
            .Setup(x => x.GetQuoteAsync(vehicleId, It.IsAny<DateTimeRange>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new QuoteDto(
                vehicleId,
                new Money(100, "USD"),
                new Money(250, "USD"),
                200,
                null,
                [new QuoteLineDto("BaseRate", "Rent", new Money(100, "USD"))],
                null)));

        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(3), Now.AddDays(5), "HCMC"));
        created.IsSuccess.Should().BeTrue();
        harness.Bookings[created.Value.Id].LineItems.Should().OnlyContain(l => l.Amount.Currency == "USD");

        (await harness.Service.ApproveAsync(created.Value.Id, harness.OwnerId)).IsSuccess.Should().BeTrue();
        (await harness.Service.MarkPaidAsync(created.Value.Id, Guid.NewGuid(), Now.AddMinutes(5))).IsSuccess.Should().BeTrue();
        var cancelled = await harness.Service.CancelAsync(created.Value.Id, customerId, "Change plans");
        cancelled.IsSuccess.Should().BeTrue();
        cancelled.Value.PenaltyAmount.Should().Be(0m);
        cancelled.Value.RefundAmount.Should().Be(350m);
    }

    [Fact]
    public async Task CancelAsync_WithNullPolicySnapshot_ShouldUseStandardFallback()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        harness.PricingMock
            .Setup(x => x.GetQuoteAsync(vehicleId, It.IsAny<DateTimeRange>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new QuoteDto(
                vehicleId,
                Money.Of(2_000_000),
                Money.Of(5_000_000),
                200,
                null,
                [new QuoteLineDto("BaseRate", "Rent", Money.Of(2_000_000))],
                null)));

        // Start is 30h away => standard fallback is 50% penalty on rent (1,000,000)
        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddHours(30), Now.AddHours(54), "HCMC"));
        (await harness.Service.ApproveAsync(created.Value.Id, harness.OwnerId)).IsSuccess.Should().BeTrue();
        (await harness.Service.MarkPaidAsync(created.Value.Id, Guid.NewGuid(), Now.AddMinutes(5))).IsSuccess.Should().BeTrue();

        var cancelled = await harness.Service.CancelAsync(created.Value.Id, customerId, "No policy test");
        cancelled.IsSuccess.Should().BeTrue();
        cancelled.Value.PenaltyAmount.Should().Be(1_000_000m);
        cancelled.Value.RefundAmount.Should().Be(6_000_000m);
    }

    [Fact]
    public async Task AdminCancelAsync_ShouldReturnBreakdownAndPublishPenaltyParty()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var created = await harness.Service.CreateAsync(
            customerId,
            new CreateBookingRequest(vehicleId, Now.AddDays(3), Now.AddDays(5), "HCMC"));
        (await harness.Service.ApproveAsync(created.Value.Id, harness.OwnerId)).IsSuccess.Should().BeTrue();
        (await harness.Service.MarkPaidAsync(created.Value.Id, Guid.NewGuid(), Now.AddMinutes(5))).IsSuccess.Should().BeTrue();

        var result = await harness.Service.AdminCancelAsync(created.Value.Id, Guid.NewGuid(), "Dispute", "Owner");
        result.IsSuccess.Should().BeTrue();
        result.Value.Status.Should().Be(nameof(BookingStatus.Cancelled));
        result.Value.TotalPaid.Should().Be(7_000_000m);
        harness.OutboxMock.Verify(
            x => x.PublishAsync(
                It.Is<BookingCancelled>(e => e.CancelledBy == "Admin" && e.PenaltyParty == "Owner"),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public void RequestValidators_ShouldRejectPickupLocationOver500AndReasonOver450()
    {
        var createValidator = new CreateBookingRequestValidator();
        var longLocation = createValidator.Validate(new CreateBookingRequest(
            Guid.NewGuid(), Now.AddDays(1), Now.AddDays(2), new string('a', 501)));
        longLocation.IsValid.Should().BeFalse();

        var cancelValidator = new CancelBookingRequestValidator();
        cancelValidator.Validate(new CancelBookingRequest(new string('r', 451))).IsValid.Should().BeFalse();

        var rejectValidator = new RejectBookingRequestValidator();
        rejectValidator.Validate(new RejectBookingRequest(new string('r', 451))).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task GetMyBookingsAsync_ShouldBatchVehicleSummaries()
    {
        var harness = CreateHarness();
        var customerId = Guid.NewGuid();
        var v1 = Guid.NewGuid();
        var v2 = Guid.NewGuid();
        harness.FleetMock
            .Setup(x => x.GetVehicleSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                Result.Success<IReadOnlyDictionary<Guid, VehicleSummaryDto>>(ids.ToDictionary(
                    id => id,
                    id => new VehicleSummaryDto(
                        id, harness.OwnerId, "Published", Guid.NewGuid(), "Toyota",
                        Guid.NewGuid(), "Vios", "51A-99999", "Auto", 5, null,
                        GeoPoint.Create(10.7769, 106.7009).Value, "HCMC"))));

        await harness.Service.CreateAsync(customerId, new CreateBookingRequest(v1, Now.AddDays(2), Now.AddDays(3), "HCMC"));
        await harness.Service.CreateAsync(customerId, new CreateBookingRequest(v2, Now.AddDays(4), Now.AddDays(5), "HCMC"));
        harness.FleetMock.Invocations.Clear();

        var page = await harness.Service.GetMyBookingsAsync(customerId, null, page: 1, pageSize: 10);
        page.IsSuccess.Should().BeTrue();
        page.Value.Items.Should().HaveCount(2);
        harness.FleetMock.Verify(
            x => x.GetVehicleSummariesAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2), It.IsAny<CancellationToken>()),
            Times.Once);
        harness.FleetMock.Verify(
            x => x.GetVehicleSummaryAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task RejectCancelAndOwnerCancel_AfterHoldExpired_ShouldReturnHoldExpired()
    {
        var currentTime = Now;
        var harness = CreateHarness();
        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(x => x.GetUtcNow()).Returns(() => currentTime);
        var repoMock = new Mock<IBookingRepository>();
        repoMock.Setup(x => x.Add(It.IsAny<Booking>())).Callback((Booking b) => harness.Bookings[b.Id.Value] = b);
        repoMock.Setup(x => x.GetByIdAsync(It.IsAny<BookingId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BookingId id, CancellationToken _) => harness.Bookings.GetValueOrDefault(id.Value));
        repoMock.Setup(x => x.GetByIdReadOnlyAsync(It.IsAny<BookingId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BookingId id, CancellationToken _) => harness.Bookings.GetValueOrDefault(id.Value));

        var service = new BookingApiService(
            harness.DbContextMock.Object, repoMock.Object, harness.UsersMock.Object, harness.FleetMock.Object,
            harness.PricingMock.Object, harness.AvailabilityMock.Object, harness.OutboxMock.Object, clockMock.Object);

        var pending = (await service.CreateAsync(Guid.NewGuid(), new CreateBookingRequest(Guid.NewGuid(), Now.AddDays(3), Now.AddDays(5), "HCMC"))).Value;
        currentTime = Now.AddHours(13);

        var rejectRes = await service.RejectAsync(pending.Id, harness.OwnerId, "Too late");
        rejectRes.IsFailure.Should().BeTrue();
        rejectRes.Error.Code.Should().Be("booking.hold_expired");

        var customerCancel = await service.CancelAsync(pending.Id, harness.Bookings[pending.Id].CustomerId, "Too late");
        customerCancel.IsFailure.Should().BeTrue();
        customerCancel.Error.Code.Should().Be("booking.hold_expired");

        currentTime = Now;
        var confirmed = (await service.CreateAsync(Guid.NewGuid(), new CreateBookingRequest(Guid.NewGuid(), Now.AddDays(6), Now.AddDays(8), "HCMC"))).Value;
        (await service.ApproveAsync(confirmed.Id, harness.OwnerId)).IsSuccess.Should().BeTrue();
        currentTime = Now.AddHours(3);

        var ownerCancel = await service.OwnerCancelAsync(confirmed.Id, harness.OwnerId, "Too late");
        ownerCancel.IsFailure.Should().BeTrue();
        ownerCancel.Error.Code.Should().Be("booking.hold_expired");
    }

    private static (
        BookingApiService Service,
        Guid OwnerId,
        Dictionary<Guid, Booking> Bookings,
        Mock<BookingDbContext> DbContextMock,
        Mock<IUsersApi> UsersMock,
        Mock<IFleetApi> FleetMock,
        Mock<IPricingApi> PricingMock,
        Mock<IAvailabilityApi> AvailabilityMock,
        Mock<IEventOutbox> OutboxMock) CreateHarness()
    {
        var ownerId = Guid.NewGuid();
        var bookings = new Dictionary<Guid, Booking>();

        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(x => x.GetUtcNow()).Returns(Now);

        var dbContextMock = new Mock<BookingDbContext>(new DbContextOptionsBuilder<BookingDbContext>().Options);
        dbContextMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var repoMock = new Mock<IBookingRepository>();
        repoMock.Setup(x => x.Add(It.IsAny<Booking>()))
            .Callback((Booking b) => bookings[b.Id.Value] = b);
        repoMock.Setup(x => x.GetByIdAsync(It.IsAny<BookingId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BookingId id, CancellationToken _) => bookings.GetValueOrDefault(id.Value));
        repoMock.Setup(x => x.GetByIdReadOnlyAsync(It.IsAny<BookingId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BookingId id, CancellationToken _) => bookings.GetValueOrDefault(id.Value));
        repoMock.Setup(x => x.GetPagedByCustomerAsync(
                It.IsAny<Guid>(), It.IsAny<BookingStatus?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid customerId, BookingStatus? status, int page, int pageSize, CancellationToken _) =>
            {
                var filtered = bookings.Values
                    .Where(b => b.CustomerId == customerId && (!status.HasValue || b.Status == status.Value))
                    .OrderByDescending(b => b.CreatedAt)
                    .ToList();
                var paged = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
                return ((IReadOnlyList<Booking>)paged, filtered.Count);
            });
        repoMock.Setup(x => x.GetPagedByOwnerAsync(
                It.IsAny<Guid>(), It.IsAny<BookingStatus?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid oId, BookingStatus? status, int page, int pageSize, CancellationToken _) =>
            {
                var filtered = bookings.Values
                    .Where(b => b.OwnerId == oId && (!status.HasValue || b.Status == status.Value))
                    .OrderByDescending(b => b.CreatedAt)
                    .ToList();
                var paged = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
                return ((IReadOnlyList<Booking>)paged, filtered.Count);
            });

        var usersMock = new Mock<IUsersApi>();
        usersMock.Setup(x => x.GetBookingEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingEligibilityDto(true, null)));
        usersMock.Setup(x => x.GetContactAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid userId, CancellationToken _) => Result.Success(
                new UserContactDto(userId, "customer@example.com", "0901234567", "Nguyen Van A")));

        var fleetMock = new Mock<IFleetApi>();
        fleetMock.Setup(x => x.GetVehicleSummaryAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid vehicleId, CancellationToken _) => Result.Success(
                new VehicleSummaryDto(
                    vehicleId,
                    ownerId,
                    "Published",
                    Guid.NewGuid(),
                    "Toyota",
                    Guid.NewGuid(),
                    "Camry",
                    "51A-12345",
                    "Auto",
                    5,
                    null,
                    GeoPoint.Create(10.7769, 106.7009).Value,
                    "Ho Chi Minh City")));

        var pricingMock = new Mock<IPricingApi>();
        pricingMock.Setup(x => x.GetQuoteAsync(It.IsAny<Guid>(), It.IsAny<DateTimeRange>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid vehicleId, DateTimeRange _, CancellationToken _) => Result.Success(
                new QuoteDto(
                    vehicleId,
                    Money.Of(2_000_000),
                    Money.Of(5_000_000),
                    300,
                    null,
                    [
                        new QuoteLineDto("BaseRate", "Rent", Money.Of(2_000_000)),
                        new QuoteLineDto("Deposit", "Deposit", Money.Of(5_000_000))
                    ],
                    new CancellationPolicyDto([
                        new CancellationTierDto(48, 100m),
                        new CancellationTierDto(24, 70m),
                        new CancellationTierDto(0, 0m)
                    ]))));

        var availabilityMock = new Mock<IAvailabilityApi>();
        availabilityMock.Setup(x => x.PlaceHoldAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeRange>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        availabilityMock.Setup(x => x.ExtendHoldAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        availabilityMock.Setup(x => x.ExtendHoldAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        availabilityMock.Setup(x => x.ConfirmHoldAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        availabilityMock.Setup(x => x.ConfirmHoldAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        availabilityMock.Setup(x => x.ReleaseHoldAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var outboxMock = new Mock<IEventOutbox>();
        outboxMock.Setup(x => x.PublishAsync(It.IsAny<IIntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = new BookingApiService(
            dbContextMock.Object,
            repoMock.Object,
            usersMock.Object,
            fleetMock.Object,
            pricingMock.Object,
            availabilityMock.Object,
            outboxMock.Object,
            clockMock.Object);

        return (service, ownerId, bookings, dbContextMock, usersMock, fleetMock, pricingMock, availabilityMock, outboxMock);
    }
}
