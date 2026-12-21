using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Availability.Contracts.Enums;
using CarRental.Modules.Availability.Entities;
using FluentAssertions;
using Xunit;

namespace CarRental.Modules.Tests.Availability;

public class AvailabilityDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PlaceHold_OverlappingWithExistingHold_ShouldFail()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var range1 = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;
        var booking1 = Guid.NewGuid();

        var hold1Result = calendar.PlaceHold(booking1, range1, TimeSpan.FromHours(2), Now);
        hold1Result.IsSuccess.Should().BeTrue();

        // Second booking requests overlapping dates (e.g. Day 3 to 5)
        var range2 = DateTimeRange.Create(Now.AddDays(3), Now.AddDays(5)).Value;
        var booking2 = Guid.NewGuid();

        var hold2Result = calendar.PlaceHold(booking2, range2, TimeSpan.FromHours(2), Now);

        hold2Result.IsSuccess.Should().BeFalse();
        hold2Result.Error.Code.Should().Be("availability.slot_unavailable");
    }

    [Fact]
    public void PlaceHold_WithOver12HoursTtl_ShouldBeClampedTo12Hours()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;
        var bookingId = Guid.NewGuid();

        // Request 24h TTL
        var holdResult = calendar.PlaceHold(bookingId, range, TimeSpan.FromHours(24), Now);

        holdResult.IsSuccess.Should().BeTrue();
        var entry = calendar.Entries.Single(e => e.BookingId == bookingId);

        // Clamped to 12 hours from Now
        entry.ExpiresAt.Should().Be(Now.AddHours(12));
    }

    [Fact]
    public void ConfirmHold_ActiveHold_ShouldBecomeBookedAndClearExpiresAt()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;

        calendar.PlaceHold(bookingId, range, TimeSpan.FromHours(2), Now);

        var confirmResult = calendar.ConfirmHold(bookingId, Now.AddHours(1));
        confirmResult.IsSuccess.Should().BeTrue();

        var entry = calendar.Entries.Single(e => e.BookingId == bookingId);
        entry.Type.Should().Be(CalendarEntryType.Booked);
        entry.ExpiresAt.Should().BeNull();
    }

    [Fact]
    public void ConfirmHold_WhenExpired_ShouldFail()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;

        calendar.PlaceHold(bookingId, range, TimeSpan.FromHours(2), Now);

        // Advance time past expiration (Now + 3h):
        var futureTime = Now.AddHours(3);
        var confirmResult = calendar.ConfirmHold(bookingId, futureTime);

        confirmResult.IsSuccess.Should().BeFalse();
        confirmResult.Error.Code.Should().Be("availability.hold_not_found_or_expired");
    }

    [Fact]
    public void Release_ShouldRemoveBookingEntries()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;

        calendar.PlaceHold(bookingId, range, TimeSpan.FromHours(2), Now);
        calendar.Entries.Should().ContainSingle(e => e.BookingId == bookingId);

        var releaseResult = calendar.Release(bookingId, Now);

        releaseResult.IsSuccess.Should().BeTrue();
        calendar.Entries.Should().BeEmpty();

        // Vehicle is now available again for that period!
        calendar.IsAvailable(range, Now).Should().BeTrue();
    }

    [Fact]
    public void Block_And_Unblock_OwnerOrMaintenance_ShouldWorkCorrectly()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var range = DateTimeRange.Create(Now.AddDays(5), Now.AddDays(7)).Value;

        var blockResult = calendar.Block(CalendarEntryType.Maintenance, range, Now);
        blockResult.IsSuccess.Should().BeTrue();

        calendar.IsAvailable(range, Now).Should().BeFalse();

        var entry = calendar.Entries.Single(e => e.Type == CalendarEntryType.Maintenance);
        var unblockResult = calendar.Unblock(entry.Id, Now);

        unblockResult.IsSuccess.Should().BeTrue();
        calendar.IsAvailable(range, Now).Should().BeTrue();
    }

    [Fact]
    public void ExpireHolds_ShouldRemoveOnlyExpiredHolds()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var booking1 = Guid.NewGuid();
        var booking2 = Guid.NewGuid();

        calendar.PlaceHold(booking1, DateTimeRange.Create(Now.AddDays(1), Now.AddDays(2)).Value, TimeSpan.FromHours(1), Now);
        calendar.PlaceHold(booking2, DateTimeRange.Create(Now.AddDays(3), Now.AddDays(4)).Value, TimeSpan.FromHours(5), Now);

        // At Now + 2h: booking1 hold has expired, booking2 hold is still active
        var expiredCount = calendar.ExpireHolds(Now.AddHours(2));
        expiredCount.Should().Be(1);

        calendar.Entries.Should().ContainSingle(e => e.BookingId == booking2);
    }

    [Fact]
    public void MutatingMethods_WithSameTimestamp_ShouldStrictlyAdvanceLastSyncedAt()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var initialSyncedAt = calendar.LastSyncedAt;

        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(3)).Value;

        calendar.PlaceHold(bookingId, range, TimeSpan.FromHours(2), Now).IsSuccess.Should().BeTrue();
        var afterHold = calendar.LastSyncedAt;
        afterHold.Should().BeAfter(initialSyncedAt);

        calendar.Release(bookingId, Now).IsSuccess.Should().BeTrue();
        var afterRelease = calendar.LastSyncedAt;
        afterRelease.Should().BeAfter(afterHold);

        var blockResult = calendar.Block(CalendarEntryType.OwnerBlocked, range, Now, "Maintenance");
        blockResult.IsSuccess.Should().BeTrue();
        calendar.LastSyncedAt.Should().BeAfter(afterRelease);
    }

    [Fact]
    public void Create_WithEmptyVehicleId_ShouldFailWithInvalidVehicle()
    {
        var result = VehicleCalendar.Create(Guid.Empty, Now);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("availability.invalid_vehicle");
        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Fact]
    public void CalendarEntry_SpecificationExpressions_ShouldMatchDomainPredicates()
    {
        var vehicleId = Guid.NewGuid();
        var activeHold = new CalendarEntry(
            Guid.CreateVersion7(),
            vehicleId,
            CalendarEntryType.Hold,
            DateTimeRange.Create(Now.AddDays(1), Now.AddDays(3)).Value,
            Now.AddHours(1),
            Guid.NewGuid());
        var expiredHold = new CalendarEntry(
            Guid.CreateVersion7(),
            vehicleId,
            CalendarEntryType.Hold,
            DateTimeRange.Create(Now.AddDays(3), Now.AddDays(5)).Value,
            Now.AddMinutes(-1),
            Guid.NewGuid());
        var booked = new CalendarEntry(
            Guid.CreateVersion7(),
            vehicleId,
            CalendarEntryType.Booked,
            DateTimeRange.Create(Now.AddDays(5), Now.AddDays(7)).Value,
            null,
            Guid.NewGuid());
        var blocked = new CalendarEntry(
            Guid.CreateVersion7(),
            vehicleId,
            CalendarEntryType.OwnerBlocked,
            DateTimeRange.Create(Now.AddDays(7), Now.AddDays(9)).Value,
            null,
            null,
            "Personal");

        var isActive = CalendarEntry.IsActiveAtExpression(Now).Compile();
        isActive(activeHold).Should().BeTrue();
        isActive(expiredHold).Should().BeFalse();
        isActive(booked).Should().BeTrue();
        isActive(blocked).Should().BeTrue();

        var queryRange = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(5)).Value;
        var overlaps = CalendarEntry.OverlapsExpression(queryRange).Compile();
        overlaps(activeHold).Should().BeTrue();   // [1, 3) overlaps [2, 5)
        overlaps(expiredHold).Should().BeTrue();  // [3, 5) overlaps [2, 5)
        overlaps(booked).Should().BeFalse();      // [5, 7) adjacent to [2, 5) -> no overlap
        overlaps(blocked).Should().BeFalse();     // [7, 9) disjoint from [2, 5)
    }

    [Fact]
    public void PlaceHold_And_ConfirmHold_ShouldLock30DayAdvanceAndFullWeekAgainstOverlaps()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;

        // EXT-01: 30-day advance hold confirmed -> Booked with no expiry
        var advanceBookingId = Guid.NewGuid();
        var advanceRange = DateTimeRange.Create(Now.AddDays(30), Now.AddDays(32)).Value;
        calendar.PlaceHold(advanceBookingId, advanceRange, TimeSpan.FromHours(12), Now).IsSuccess.Should().BeTrue();
        calendar.ConfirmHold(advanceBookingId, Now.AddHours(1)).IsSuccess.Should().BeTrue();

        var advanceEntry = calendar.Entries.Single(e => e.BookingId == advanceBookingId);
        advanceEntry.Type.Should().Be(CalendarEntryType.Booked);
        advanceEntry.ExpiresAt.Should().BeNull();

        // EXT-02: Monday-to-next-Monday booking locks the entire 7-day window
        var weekBookingId = Guid.NewGuid();
        var monday = Now.AddDays(3);
        var nextMonday = monday.AddDays(7);
        var weekRange = DateTimeRange.Create(monday, nextMonday).Value;
        calendar.PlaceHold(weekBookingId, weekRange, TimeSpan.FromHours(12), Now).IsSuccess.Should().BeTrue();

        var midWeekHold = calendar.PlaceHold(
            Guid.NewGuid(),
            DateTimeRange.Create(monday.AddDays(2), monday.AddDays(4)).Value,
            TimeSpan.FromHours(12),
            Now);
        midWeekHold.IsFailure.Should().BeTrue();
        midWeekHold.Error.Code.Should().Be("availability.slot_unavailable");

        var midWeekBlock = calendar.Block(
            CalendarEntryType.Maintenance,
            DateTimeRange.Create(monday.AddDays(5), nextMonday.AddDays(1)).Value,
            Now);
        midWeekBlock.IsFailure.Should().BeTrue();
        midWeekBlock.Error.Code.Should().Be("availability.slot_unavailable");

        // Adjacent slot starting at nextMonday is available
        var afterWeek = DateTimeRange.Create(nextMonday, nextMonday.AddDays(2)).Value;
        calendar.IsAvailable(afterWeek, Now).Should().BeTrue();
    }

    [Fact]
    public void ExtendHold_ActiveHold_ShouldSyncExpiresAtForLateExtensionAndEarlyTightening()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var lateBookingId = Guid.NewGuid();
        var lateRange = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;

        calendar.PlaceHold(lateBookingId, lateRange, TimeSpan.FromHours(12), Now).IsSuccess.Should().BeTrue();
        var syncedBefore = calendar.LastSyncedAt;

        // Approved at T+11h -> PaymentDeadline = T+13h (extends past original T+12h)
        var tPlus11h = Now.AddHours(11);
        var tPlus13h = Now.AddHours(13);
        var extendResult = calendar.ExtendHold(lateBookingId, tPlus13h, tPlus11h);

        extendResult.IsSuccess.Should().BeTrue();
        calendar.LastSyncedAt.Should().BeAfter(syncedBefore);
        var lateEntry = calendar.Entries.Single(e => e.BookingId == lateBookingId);
        lateEntry.ExpiresAt.Should().Be(tPlus13h);
        lateEntry.IsActive(Now.AddHours(12.5)).Should().BeTrue();

        // Option A: Approved early at T+1h -> PaymentDeadline = T+3h (tightens T+12h -> T+3h)
        var earlyBookingId = Guid.NewGuid();
        var earlyRange = DateTimeRange.Create(Now.AddDays(6), Now.AddDays(8)).Value;
        calendar.PlaceHold(earlyBookingId, earlyRange, TimeSpan.FromHours(12), Now).IsSuccess.Should().BeTrue();

        var tightenResult = calendar.ExtendHold(earlyBookingId, Now.AddHours(3), Now.AddHours(1));
        tightenResult.IsSuccess.Should().BeTrue();
        calendar.Entries.Single(e => e.BookingId == earlyBookingId).ExpiresAt.Should().Be(Now.AddHours(3));
    }

    [Fact]
    public void ExtendHold_WhenMissingOrExpired_ShouldReturnHoldNotFoundOrExpired()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;

        var missingResult = calendar.ExtendHold(Guid.NewGuid(), Now.AddHours(2), Now);
        missingResult.IsFailure.Should().BeTrue();
        missingResult.Error.Code.Should().Be("availability.hold_not_found_or_expired");

        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;
        calendar.PlaceHold(bookingId, range, TimeSpan.FromHours(12), Now).IsSuccess.Should().BeTrue();

        var expiredResult = calendar.ExtendHold(bookingId, Now.AddHours(14), Now.AddHours(12));
        expiredResult.IsFailure.Should().BeTrue();
        expiredResult.Error.Code.Should().Be("availability.hold_not_found_or_expired");
    }

    [Fact]
    public void ExtendHold_WhenNewExpiresAtNotInFuture_ShouldReturnInvalidRange()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var bookingId = Guid.NewGuid();
        var range = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(4)).Value;
        calendar.PlaceHold(bookingId, range, TimeSpan.FromHours(12), Now).IsSuccess.Should().BeTrue();

        var sameInstant = calendar.ExtendHold(bookingId, Now.AddHours(1), Now.AddHours(1));
        sameInstant.IsFailure.Should().BeTrue();
        sameInstant.Error.Code.Should().Be("availability.invalid_range");

        var pastInstant = calendar.ExtendHold(bookingId, Now.AddMinutes(30), Now.AddHours(1));
        pastInstant.IsFailure.Should().BeTrue();
        pastInstant.Error.Code.Should().Be("availability.invalid_range");
    }

    [Fact]
    public void Block_WithPastEndOrReasonTooLong_ShouldFail()
    {
        var calendar = VehicleCalendar.Create(Guid.NewGuid(), Now).Value;
        var pastRange = DateTimeRange.Create(Now.AddHours(-5), Now.AddHours(-1)).Value;

        var pastResult = calendar.Block(CalendarEntryType.Maintenance, pastRange, Now, "Oil change");
        pastResult.IsFailure.Should().BeTrue();
        pastResult.Error.Code.Should().Be("availability.past_date");

        var futureRange = DateTimeRange.Create(Now.AddDays(2), Now.AddDays(3)).Value;
        var longReasonResult = calendar.Block(CalendarEntryType.OwnerBlocked, futureRange, Now, new string('x', 501));
        longReasonResult.IsFailure.Should().BeTrue();
        longReasonResult.Error.Code.Should().Be("availability.reason_too_long");
    }
}
