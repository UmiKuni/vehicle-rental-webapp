using System.Reflection;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Availability.Contracts.Dtos;
using CarRental.Modules.Availability.Contracts.Enums;
using CarRental.Modules.Availability.Data;
using CarRental.Modules.Availability.Data.Repositories;
using CarRental.Modules.Availability.Entities;
using CarRental.Modules.Availability.Services;
using CarRental.Modules.Availability.Validators;
using CarRental.Modules.Fleet.Contracts;
using CarRental.Modules.Fleet.Contracts.Dtos;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Npgsql;
using Xunit;

namespace CarRental.Modules.Tests.Availability;

public class AvailabilityApiServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AvailabilityErrors_ShouldHaveUniqueConformingCodesAndExpectedTypes()
    {
        var errorsType = typeof(VehicleCalendar).Assembly.GetType("CarRental.Modules.Availability.Errors.AvailabilityErrors");
        errorsType.Should().NotBeNull();

        var fieldErrors = errorsType!
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(Error))
            .Select(f => (Name: f.Name, Error: (Error)f.GetValue(null)!));

        var propertyErrors = errorsType
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(Error))
            .Select(p => (Name: p.Name, Error: (Error)p.GetValue(null)!));

        var allErrors = fieldErrors.Concat(propertyErrors).ToList();
        allErrors.Should().NotBeEmpty();

        foreach (var (name, error) in allErrors)
        {
            error.Code.Should().MatchRegex("^availability\\.[a-z_]+$", $"Error '{name}' must use availability.* snake_case naming.");
        }

        allErrors.Select(e => e.Error.Code).Should().OnlyHaveUniqueItems();
        allErrors.Select(e => e.Name).Should().NotContain(n => n.Contains("SlotUnavailable3493D3") || n.Contains("SlotUnavailableEA8C70"));

        var slotUnavailable = allErrors.Single(e => e.Name == "SlotUnavailable").Error;
        slotUnavailable.Code.Should().Be("availability.slot_unavailable");
        slotUnavailable.Type.Should().Be(ErrorType.Conflict);

        var notCalendarOwner = allErrors.Single(e => e.Name == "NotCalendarOwner").Error;
        notCalendarOwner.Code.Should().Be("availability.not_calendar_owner");
        notCalendarOwner.Type.Should().Be(ErrorType.Forbidden);

        var invalidVehicle = allErrors.Single(e => e.Name == "InvalidVehicle").Error;
        invalidVehicle.Code.Should().Be("availability.invalid_vehicle");
        invalidVehicle.Type.Should().Be(ErrorType.Validation);
    }

    [Fact]
    public async Task CheckAvailabilityAsync_ShouldReflectActiveEntriesAndIgnoreExpiredHolds()
    {
        var harness = CreateHarness(Guid.NewGuid());
        var vehicleId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;

        var emptyCheck = await harness.Service.CheckAvailabilityAsync(vehicleId, range);
        emptyCheck.IsSuccess.Should().BeTrue();
        emptyCheck.Value.Should().BeTrue();

        var holdResult = await harness.Service.PlaceHoldAsync(vehicleId, bookingId, range, TimeSpan.FromHours(1));
        holdResult.IsSuccess.Should().BeTrue();

        var busyCheck = await harness.Service.CheckAvailabilityAsync(vehicleId, range);
        busyCheck.IsSuccess.Should().BeTrue();
        busyCheck.Value.Should().BeFalse();

        // Advance past 1h hold expiry
        harness.AdvanceTime(TimeSpan.FromHours(2));
        var expiredCheck = await harness.Service.CheckAvailabilityAsync(vehicleId, range);
        expiredCheck.IsSuccess.Should().BeTrue();
        expiredCheck.Value.Should().BeTrue();
    }

    [Fact]
    public async Task CheckVehicleAvailabilityAsync_ShouldReturnBusyPeriodsWhenOverlapping()
    {
        var ownerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var harness = CreateHarness(ownerId);

        var range1 = DateTimeRange.Create(Now.AddDays(1), Now.AddDays(3)).Value;
        var range2 = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;

        var availableResult = await harness.Service.CheckVehicleAvailabilityAsync(vehicleId, range2);
        availableResult.IsSuccess.Should().BeTrue();
        availableResult.Value.IsAvailable.Should().BeTrue();
        availableResult.Value.BusyPeriods.Should().BeEmpty();
        availableResult.Value.ConflictReason.Should().BeNull();

        await harness.Service.BlockAsync(vehicleId, ownerId, range1, "Maintenance", CalendarEntryType.Maintenance);

        var unavailableResult = await harness.Service.CheckVehicleAvailabilityAsync(vehicleId, range2);
        unavailableResult.IsSuccess.Should().BeTrue();
        unavailableResult.Value.IsAvailable.Should().BeFalse();
        unavailableResult.Value.ConflictReason.Should().NotBeNullOrWhiteSpace();
        unavailableResult.Value.BusyPeriods.Should().ContainSingle(p => p.Start == range1.Start && p.End == range1.End);
    }

    [Fact]
    public async Task GetCalendarAsync_ShouldFilterExpiredAndOutOfRangeAndOrderAscending()
    {
        var ownerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var harness = CreateHarness(ownerId);

        // Place short hold (1h TTL) that will expire, plus two blocks in different order
        await harness.Service.PlaceHoldAsync(vehicleId, Guid.NewGuid(), DateTimeRange.Create(Now.AddDays(2), Now.AddDays(3)).Value, TimeSpan.FromHours(1));
        await harness.Service.BlockAsync(vehicleId, ownerId, DateTimeRange.Create(Now.AddDays(10), Now.AddDays(12)).Value, "Later");
        await harness.Service.BlockAsync(vehicleId, ownerId, DateTimeRange.Create(Now.AddDays(4), Now.AddDays(6)).Value, "Earlier");

        // Advance time so the 1h hold expires (blocks are still in the future at Now+2h)
        harness.AdvanceTime(TimeSpan.FromHours(2));

        var invalidRange = await harness.Service.GetCalendarAsync(vehicleId, Now.AddDays(5), Now.AddDays(4));
        invalidRange.IsFailure.Should().BeTrue();
        invalidRange.Error.Code.Should().Be("availability.invalid_range");

        var tooLargeRange = await harness.Service.GetCalendarAsync(vehicleId, Now, Now.AddDays(181));
        tooLargeRange.IsFailure.Should().BeTrue();
        tooLargeRange.Error.Code.Should().Be("availability.range_too_large");

        // Anonymous caller sees redacted private fields.
        var publicFiltered = await harness.Service.GetCalendarAsync(vehicleId, Now.AddDays(1), Now.AddDays(8));
        publicFiltered.IsSuccess.Should().BeTrue();
        publicFiltered.Value.Should().HaveCount(1);
        publicFiltered.Value[0].StartTime.Should().Be(Now.AddDays(4));
        publicFiltered.Value[0].Note.Should().BeNull();
        publicFiltered.Value[0].BookingId.Should().BeNull();
        publicFiltered.Value[0].ExpiresAt.Should().BeNull();

        // Owner caller sees full private fields.
        var ownerFiltered = await harness.Service.GetCalendarAsync(vehicleId, Now.AddDays(1), Now.AddDays(8), ownerId, isAdmin: false);
        ownerFiltered.IsSuccess.Should().BeTrue();
        ownerFiltered.Value.Should().HaveCount(1);
        ownerFiltered.Value[0].StartTime.Should().Be(Now.AddDays(4));
        ownerFiltered.Value[0].Note.Should().Be("Earlier");

        var allActive = await harness.Service.GetCalendarAsync(vehicleId, from: null, to: null, callerId: ownerId, isAdmin: false);
        allActive.IsSuccess.Should().BeTrue();
        allActive.Value.Should().HaveCount(2);
        allActive.Value[0].StartTime.Should().Be(Now.AddDays(4));
        allActive.Value[0].Note.Should().Be("Earlier");
        allActive.Value[1].StartTime.Should().Be(Now.AddDays(10));
        allActive.Value[1].Note.Should().Be("Later");
    }

    [Fact]
    public async Task HoldLifecycle_PlaceConfirmAndRelease_ShouldWorkAndHandleErrors()
    {
        var harness = CreateHarness(Guid.NewGuid());
        var vehicleId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;

        // Confirm on missing calendar fails with HoldNotFoundOrExpired
        var confirmMissing = await harness.Service.ConfirmHoldAsync(vehicleId, bookingId);
        confirmMissing.IsFailure.Should().BeTrue();
        confirmMissing.Error.Code.Should().Be("availability.hold_not_found_or_expired");
        confirmMissing.Error.Type.Should().Be(ErrorType.NotFound);

        // Release on missing calendar is idempotent success
        var releaseMissing = await harness.Service.ReleaseHoldAsync(vehicleId, bookingId);
        releaseMissing.IsSuccess.Should().BeTrue();

        // Place hold creates calendar and saves
        var placeResult = await harness.Service.PlaceHoldAsync(vehicleId, bookingId, range, TimeSpan.FromHours(2));
        placeResult.IsSuccess.Should().BeTrue();
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        // Overlapping hold returns Conflict
        var overlappingPlace = await harness.Service.PlaceHoldAsync(vehicleId, Guid.NewGuid(), range, TimeSpan.FromHours(2));
        overlappingPlace.IsFailure.Should().BeTrue();
        overlappingPlace.Error.Code.Should().Be("availability.slot_unavailable");
        overlappingPlace.Error.Type.Should().Be(ErrorType.Conflict);
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        // Confirm transitions hold to Booked
        var confirmResult = await harness.Service.ConfirmHoldAsync(vehicleId, bookingId);
        confirmResult.IsSuccess.Should().BeTrue();
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        harness.Calendars[vehicleId].Entries.Single().Type.Should().Be(CalendarEntryType.Booked);

        // Second confirm on already-Booked entry is idempotent
        var confirmAgain = await harness.Service.ConfirmHoldAsync(vehicleId, bookingId);
        confirmAgain.IsSuccess.Should().BeTrue();
        harness.Calendars[vehicleId].Entries.Single().Type.Should().Be(CalendarEntryType.Booked);

        // Release removes entry
        var releaseResult = await harness.Service.ReleaseHoldAsync(vehicleId, bookingId);
        releaseResult.IsSuccess.Should().BeTrue();
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(4));
        harness.Calendars[vehicleId].Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task ConfirmAndExtendHold_WhenLockTimesOut_ShouldReturnConcurrentOperationInsteadOfExpired()
    {
        var vehicleId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(x => x.GetUtcNow()).Returns(Now);

        var dbContextMock = new Mock<AvailabilityDbContext>(new DbContextOptionsBuilder<AvailabilityDbContext>().Options);
        var repoMock = new Mock<IVehicleCalendarRepository>();
        var fleetMock = new Mock<IFleetApi>();
        var lockMock = new Mock<CarRental.BuildingBlocks.Redis.IDistributedLockProvider>();
        lockMock.Setup(x => x.TryAcquireAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((CarRental.BuildingBlocks.Redis.IDistributedLockHandle?)null);

        var service = new AvailabilityApiService(
            dbContextMock.Object,
            repoMock.Object,
            fleetMock.Object,
            clockMock.Object,
            lockMock.Object);

        var confirmResult = await service.ConfirmHoldAsync(vehicleId, bookingId);
        confirmResult.IsFailure.Should().BeTrue();
        confirmResult.Error.Code.Should().Be("availability.concurrent_operation");
        confirmResult.Error.Type.Should().Be(ErrorType.Conflict);

        var extendResult = await service.ExtendHoldAsync(vehicleId, bookingId, Now.AddHours(2));
        extendResult.IsFailure.Should().BeTrue();
        extendResult.Error.Code.Should().Be("availability.concurrent_operation");
        extendResult.Error.Type.Should().Be(ErrorType.Conflict);
    }

    [Fact]
    public async Task ConfirmHoldAsync_WhenOccRetriesExhausted_ShouldReturnConcurrentOperationInsteadOfExpired()
    {
        var harness = CreateHarness(Guid.NewGuid());
        var vehicleId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;

        var placeResult = await harness.Service.PlaceHoldAsync(vehicleId, bookingId, range, TimeSpan.FromHours(2));
        placeResult.IsSuccess.Should().BeTrue();

        harness.DbContextMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Simulated OCC conflict"));

        var confirmResult = await harness.Service.ConfirmHoldAsync(vehicleId, bookingId);
        confirmResult.IsFailure.Should().BeTrue();
        confirmResult.Error.Code.Should().Be("availability.concurrent_operation");
        confirmResult.Error.Type.Should().Be(ErrorType.Conflict);
    }

    [Fact]
    public async Task BlockAndUnblockAsync_ShouldEnforceOwnershipAndDetectConflicts()
    {
        var ownerId = Guid.NewGuid();
        var intruderId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var harness = CreateHarness(ownerId);
        var range = DateTimeRange.Create(Now.AddDays(3), Now.AddDays(5)).Value;

        // Non-owner block fails with Forbidden
        var nonOwnerBlock = await harness.Service.BlockAsync(vehicleId, intruderId, range, "Unauthorized");
        nonOwnerBlock.IsFailure.Should().BeTrue();
        nonOwnerBlock.Error.Code.Should().Be("availability.not_calendar_owner");
        nonOwnerBlock.Error.Type.Should().Be(ErrorType.Forbidden);

        // Owner block succeeds
        var ownerBlock = await harness.Service.BlockAsync(vehicleId, ownerId, range, "Road trip", CalendarEntryType.OwnerBlocked);
        ownerBlock.IsSuccess.Should().BeTrue();
        ownerBlock.Value.Type.Should().Be(nameof(CalendarEntryType.OwnerBlocked));
        ownerBlock.Value.Note.Should().Be("Road trip");
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        // Overlapping block fails with Conflict
        var conflictBlock = await harness.Service.BlockAsync(vehicleId, ownerId, range, "Duplicate");
        conflictBlock.IsFailure.Should().BeTrue();
        conflictBlock.Error.Code.Should().Be("availability.slot_unavailable");
        conflictBlock.Error.Type.Should().Be(ErrorType.Conflict);

        // Unblock non-existent entry fails with NotFound
        var missingUnblock = await harness.Service.UnblockAsync(Guid.NewGuid(), ownerId);
        missingUnblock.IsFailure.Should().BeTrue();
        missingUnblock.Error.Code.Should().Be("availability.entry_not_found");
        missingUnblock.Error.Type.Should().Be(ErrorType.NotFound);

        // Unblock by non-owner fails with Forbidden
        var intruderUnblock = await harness.Service.UnblockAsync(ownerBlock.Value.Id, intruderId);
        intruderUnblock.IsFailure.Should().BeTrue();
        intruderUnblock.Error.Code.Should().Be("availability.not_calendar_owner");
        intruderUnblock.Error.Type.Should().Be(ErrorType.Forbidden);

        // Unblock by owner removes block
        var ownerUnblock = await harness.Service.UnblockAsync(ownerBlock.Value.Id, ownerId);
        ownerUnblock.IsSuccess.Should().BeTrue();
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        harness.Calendars[vehicleId].Entries.Should().BeEmpty();
    }

    [Fact]
    public void BlockScheduleRequestValidator_ShouldValidateRangeAndBlockType()
    {
        var validator = new BlockScheduleRequestValidator();

        var validOwnerBlock = validator.Validate(new BlockScheduleRequest(Now.AddDays(1), Now.AddDays(2), "Trip", CalendarEntryType.OwnerBlocked));
        validOwnerBlock.IsValid.Should().BeTrue();

        var validDefaultType = validator.Validate(new BlockScheduleRequest(Now.AddDays(1), Now.AddDays(2), "Maintenance", null));
        validDefaultType.IsValid.Should().BeTrue();

        var validMaintenance = validator.Validate(new BlockScheduleRequest(Now.AddDays(1), Now.AddDays(2), "Service", CalendarEntryType.Maintenance));
        validMaintenance.IsValid.Should().BeTrue();

        var reversedRange = validator.Validate(new BlockScheduleRequest(Now.AddDays(3), Now.AddDays(2), "Reversed"));
        reversedRange.IsValid.Should().BeFalse();
        reversedRange.Errors.Should().Contain(e => e.ErrorCode == "availability.invalid_range");

        var zeroLengthRange = validator.Validate(new BlockScheduleRequest(Now.AddDays(2), Now.AddDays(2), "Same"));
        zeroLengthRange.IsValid.Should().BeFalse();
        zeroLengthRange.Errors.Should().Contain(e => e.ErrorCode == "availability.invalid_range");

        var invalidType = validator.Validate(new BlockScheduleRequest(Now.AddDays(1), Now.AddDays(2), "Booked", CalendarEntryType.Booked));
        invalidType.IsValid.Should().BeFalse();
        invalidType.Errors.Should().Contain(e => e.ErrorCode == "availability.invalid_block_type");
    }

    [Fact]
    public async Task ConcurrencyExceptions_ShouldMapToExpectedDomainErrors()
    {
        var ownerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;
        var harness = CreateHarness(ownerId);

        harness.DbContextMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException());

        var placeConcurrency = await harness.Service.PlaceHoldAsync(vehicleId, bookingId, range, TimeSpan.FromHours(1));
        placeConcurrency.IsFailure.Should().BeTrue();
        placeConcurrency.Error.Code.Should().Be("availability.slot_unavailable");
        placeConcurrency.Error.Type.Should().Be(ErrorType.Conflict);

        var blockConcurrency = await harness.Service.BlockAsync(vehicleId, ownerId, range, "Maintenance", CalendarEntryType.Maintenance);
        blockConcurrency.IsFailure.Should().BeTrue();
        blockConcurrency.Error.Code.Should().Be("availability.slot_unavailable");
        blockConcurrency.Error.Type.Should().Be(ErrorType.Conflict);

        // Save successfully to place a hold, then fail ConfirmHoldAsync with concurrency exception
        harness.DbContextMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        harness.Calendars.Clear();

        (await harness.Service.PlaceHoldAsync(vehicleId, bookingId, range, TimeSpan.FromHours(1))).IsSuccess.Should().BeTrue();

        harness.DbContextMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException());

        var confirmConcurrency = await harness.Service.ConfirmHoldAsync(vehicleId, bookingId);
        confirmConcurrency.IsFailure.Should().BeTrue();
        confirmConcurrency.Error.Code.Should().Be("availability.concurrent_operation");
        confirmConcurrency.Error.Type.Should().Be(ErrorType.Conflict);

        var releaseConcurrency = await harness.Service.ReleaseHoldAsync(vehicleId, bookingId);
        releaseConcurrency.IsFailure.Should().BeTrue();
        releaseConcurrency.Error.Code.Should().Be("availability.concurrent_operation");
        releaseConcurrency.Error.Type.Should().Be(ErrorType.Conflict);
    }

    [Fact]
    public async Task ExclusionViolation_ShouldMapToSlotUnavailableConflict()
    {
        var ownerId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;
        var harness = CreateHarness(ownerId);

        var pgEx = new PostgresException("conflicting key value violates exclusion constraint", "ERROR", "ERROR", PostgresErrorCodes.ExclusionViolation);
        harness.DbContextMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException("exclusion violation", pgEx));

        var placeResult = await harness.Service.PlaceHoldAsync(vehicleId, bookingId, range, TimeSpan.FromHours(1));
        placeResult.IsFailure.Should().BeTrue();
        placeResult.Error.Code.Should().Be("availability.slot_unavailable");
        placeResult.Error.Type.Should().Be(ErrorType.Conflict);

        var blockResult = await harness.Service.BlockAsync(vehicleId, ownerId, range, "Maintenance", CalendarEntryType.Maintenance);
        blockResult.IsFailure.Should().BeTrue();
        blockResult.Error.Code.Should().Be("availability.slot_unavailable");
        blockResult.Error.Type.Should().Be(ErrorType.Conflict);
    }

    [Fact]
    public async Task PlaceHoldAsync_WhenExpiredHoldExists_ShouldFlushExpiredHoldBeforeSavingNewHold()
    {
        var harness = CreateHarness(Guid.NewGuid());
        var vehicleId = Guid.NewGuid();
        var expiredBookingId = Guid.NewGuid();
        var newBookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;

        (await harness.Service.PlaceHoldAsync(vehicleId, expiredBookingId, range, TimeSpan.FromHours(1)))
            .IsSuccess.Should().BeTrue();

        harness.AdvanceTime(TimeSpan.FromHours(2));

        var result = await harness.Service.PlaceHoldAsync(vehicleId, newBookingId, range, TimeSpan.FromHours(2));

        result.IsSuccess.Should().BeTrue();
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        harness.Calendars[vehicleId].Entries.Should().ContainSingle(e => e.BookingId == newBookingId);
    }

    [Fact]
    public async Task BlockAsync_WhenExpiredHoldExists_ShouldFlushExpiredHoldBeforeSavingBlock()
    {
        var ownerId = Guid.NewGuid();
        var harness = CreateHarness(ownerId);
        var vehicleId = Guid.NewGuid();
        var expiredBookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;

        (await harness.Service.PlaceHoldAsync(vehicleId, expiredBookingId, range, TimeSpan.FromHours(1)))
            .IsSuccess.Should().BeTrue();

        harness.AdvanceTime(TimeSpan.FromHours(2));

        var result = await harness.Service.BlockAsync(vehicleId, ownerId, range, "Owner trip", CalendarEntryType.OwnerBlocked);

        result.IsSuccess.Should().BeTrue();
        harness.DbContextMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        harness.Calendars[vehicleId].Entries.Should().ContainSingle(e =>
            e.Type == CalendarEntryType.OwnerBlocked && e.Reason == "Owner trip");
    }

    [Fact]
    public async Task ExtendHoldAsync_ShouldPersistExtendedExpiryAndPreventCleanupAtOriginal12hBoundary()
    {
        var ownerId = Guid.NewGuid();
        var harness = CreateHarness(ownerId);
        var vehicleId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(3), Now.AddDays(5)).Value;

        (await harness.Service.PlaceHoldAsync(vehicleId, bookingId, range, TimeSpan.FromHours(12)))
            .IsSuccess.Should().BeTrue();

        // Advance to T+11h and extend hold to T+13h (owner approval deadline)
        harness.AdvanceTime(TimeSpan.FromHours(11));
        var newDeadline = Now.AddHours(13);
        var extendResult = await harness.Service.ExtendHoldAsync(vehicleId, bookingId, newDeadline);
        extendResult.IsSuccess.Should().BeTrue();

        // Advance to T+12h15m (past original T+12h hold TTL)
        harness.AdvanceTime(TimeSpan.FromMinutes(75));

        // Simulate ExpiredHoldCleanupService expiration sweep at T+12h15m
        harness.Calendars[vehicleId].ExpireHolds(Now.AddHours(12).AddMinutes(15)).Should().Be(0);

        var checkAt12h15m = await harness.Service.CheckAvailabilityAsync(vehicleId, range);
        checkAt12h15m.IsSuccess.Should().BeTrue();
        checkAt12h15m.Value.Should().BeFalse();

        // Confirm hold at T+12h30m succeeds and transitions to Booked
        harness.AdvanceTime(TimeSpan.FromMinutes(15));
        var confirmResult = await harness.Service.ConfirmHoldAsync(vehicleId, bookingId);
        confirmResult.IsSuccess.Should().BeTrue();
        harness.Calendars[vehicleId].Entries.Single(e => e.BookingId == bookingId).Type.Should().Be(CalendarEntryType.Booked);
    }

    private static (
        AvailabilityApiService Service,
        Mock<AvailabilityDbContext> DbContextMock,
        Dictionary<Guid, VehicleCalendar> Calendars,
        Action<TimeSpan> AdvanceTime) CreateHarness(Guid vehicleOwnerId)
    {
        var currentTime = Now;
        var calendars = new Dictionary<Guid, VehicleCalendar>();

        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(x => x.GetUtcNow()).Returns(() => currentTime);

        var dbContextMock = new Mock<AvailabilityDbContext>(new DbContextOptionsBuilder<AvailabilityDbContext>().Options);
        dbContextMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var fleetMock = new Mock<IFleetApi>();
        fleetMock.Setup(x => x.GetVehicleSummaryAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid vehicleId, CancellationToken _) => Result<VehicleSummaryDto>.Success(
                new VehicleSummaryDto(
                    vehicleId,
                    vehicleOwnerId,
                    "Published",
                    Guid.NewGuid(),
                    "Toyota",
                    Guid.NewGuid(),
                    "Camry",
                    "51A-12345",
                    "Automatic",
                    5,
                    null,
                    GeoPoint.Create(10.7769, 106.7009).Value,
                    "Ho Chi Minh City")));

        var repoMock = new Mock<IVehicleCalendarRepository>();
        repoMock.Setup(x => x.GetByVehicleIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid vehicleId, CancellationToken _) => calendars.GetValueOrDefault(vehicleId));
        repoMock.Setup(x => x.GetByEntryIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid entryId, CancellationToken _) => calendars.Values.SingleOrDefault(c => c.Entries.Any(e => e.Id == entryId)));
        repoMock.Setup(x => x.HasActiveOverlapAsync(It.IsAny<Guid>(), It.IsAny<DateTimeRange>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid vehicleId, DateTimeRange range, DateTimeOffset now, CancellationToken _) =>
                calendars.TryGetValue(vehicleId, out var calendar)
                && calendar.Entries.Any(e => e.IsActive(now) && e.TimeRange.Overlaps(range)));
        repoMock.Setup(x => x.GetActiveOverlappingEntriesAsync(It.IsAny<Guid>(), It.IsAny<DateTimeRange>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid vehicleId, DateTimeRange range, DateTimeOffset now, CancellationToken _) =>
            {
                if (!calendars.TryGetValue(vehicleId, out var calendar))
                    return Array.Empty<CalendarEntry>();

                return calendar.Entries
                    .Where(e => e.IsActive(now) && e.TimeRange.Overlaps(range))
                    .OrderBy(e => e.TimeRange.Start)
                    .ToList();
            });
        repoMock.Setup(x => x.GetActiveEntriesAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset?>(), It.IsAny<DateTimeOffset?>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid vehicleId, DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now, CancellationToken _) =>
            {
                if (!calendars.TryGetValue(vehicleId, out var calendar))
                    return Array.Empty<CalendarEntry>();

                IEnumerable<CalendarEntry> query = calendar.Entries.Where(e => e.IsActive(now));

                if (from.HasValue)
                    query = query.Where(e => e.TimeRange.End > from.Value);

                if (to.HasValue)
                    query = query.Where(e => e.TimeRange.Start < to.Value);

                return query.OrderBy(e => e.TimeRange.Start).ToList();
            });
        repoMock.Setup(x => x.Add(It.IsAny<VehicleCalendar>()))
            .Callback((VehicleCalendar calendar) => calendars[calendar.VehicleId] = calendar);

        var service = new AvailabilityApiService(
            dbContextMock.Object,
            repoMock.Object,
            fleetMock.Object,
            clockMock.Object);

        return (service, dbContextMock, calendars, delta => currentTime = currentTime.Add(delta));
    }
}
