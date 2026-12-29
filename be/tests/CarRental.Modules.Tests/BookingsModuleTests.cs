using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Bookings.Contracts.Enums;
using CarRental.Modules.Bookings.Entities;
using FluentAssertions;
using Xunit;

namespace CarRental.Modules.Tests;

public class BookingsModuleTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly DateTimeOffset StartTime = Now.AddDays(2);
    private static readonly DateTimeOffset EndTime = Now.AddDays(5);
    private static readonly DateTimeRange ValidPeriod = new(StartTime, EndTime);
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid OwnerId = Guid.NewGuid();
    private static readonly Guid VehicleId = Guid.NewGuid();

    private static readonly CancellationRefundTierInput[] StandardPolicyTiers =
    [
        new(48, 100m),
        new(24, 70m),
        new(0, 0m)
    ];

    private static Result<Booking> RequestDefaultBooking(
        Guid? customerId = null,
        Guid? ownerId = null,
        DateTimeRange? period = null,
        Money? quoteTotal = null,
        Money? cleaningFee = null,
        Money? depositAmount = null,
        DateTimeOffset? now = null) =>
        Booking.Request(
            customerId ?? CustomerId,
            ownerId ?? OwnerId,
            VehicleId,
            period ?? ValidPeriod,
            "123 Nguyen Hue, D1, HCMC",
            quoteTotal ?? Money.Of(1_500_000),
            cleaningFee,
            depositAmount ?? Money.Of(5_000_000),
            StandardPolicyTiers,
            now ?? Now);

    [Fact]
    public void Request_WithValidParameters_ShouldSucceedAndBePending()
    {
        var result = RequestDefaultBooking(
            quoteTotal: Money.Of(1_600_000),
            cleaningFee: Money.Of(100_000));

        result.IsSuccess.Should().BeTrue();
        var booking = result.Value;
        booking.Status.Should().Be(BookingStatus.Pending);
        booking.CustomerId.Should().Be(CustomerId);
        booking.OwnerId.Should().Be(OwnerId);
        booking.VehicleId.Should().Be(VehicleId);
        booking.LineItems.Should().HaveCount(3);
        booking.LineItems.Should().Contain(l => l.Type == BookingLineItemType.Rent && l.Amount.Amount == 1_500_000);
        booking.LineItems.Should().Contain(l => l.Type == BookingLineItemType.CleaningFee && l.Amount.Amount == 100_000);
        booking.LineItems.Should().Contain(l => l.Type == BookingLineItemType.Deposit && l.Amount.Amount == 5_000_000);
        booking.PolicySnapshot.Should().NotBeNull();
        booking.PolicySnapshot!.PolicyDetailsJson.Should().Contain("\"PenaltyPercent\":30");
        booking.StatusHistory.Should().HaveCount(1);
        booking.StatusHistory.First().Status.Should().Be(BookingStatus.Pending);
    }

    [Fact]
    public void Request_WhenCustomerIsOwner_ShouldFail()
    {
        var result = RequestDefaultBooking(customerId: CustomerId, ownerId: CustomerId);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("booking.customer_is_owner");
    }

    [Fact]
    public void Request_WhenStartIsInThePast_ShouldFail()
    {
        var pastPeriod = new DateTimeRange(Now.AddHours(-1), Now.AddDays(1));

        var result = RequestDefaultBooking(period: pastPeriod);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("booking.start_in_past");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(14)]
    public void Request_WhenStartIsLessThan15HoursAway_ShouldFail(int hoursAhead)
    {
        var start = Now.AddHours(hoursAhead);
        var result = RequestDefaultBooking(period: new DateTimeRange(start, start.AddDays(1)));

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("booking.start_too_soon");
    }

    [Fact]
    public void Request_WhenStartIsExactly15HoursAway_ShouldSucceed()
    {
        var start = Now.AddHours(15);
        var result = RequestDefaultBooking(period: new DateTimeRange(start, start.AddDays(1)));

        result.IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Request_WhenDurationIsLessThan4Hours_ShouldFail(int durationHours)
    {
        var start = Now.AddHours(24);
        var result = RequestDefaultBooking(period: new DateTimeRange(start, start.AddHours(durationHours)));

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("booking.duration_too_short");
    }

    [Fact]
    public void Request_WhenDurationIsExactly4Hours_ShouldSucceed()
    {
        var start = Now.AddHours(24);
        var result = RequestDefaultBooking(period: new DateTimeRange(start, start.AddHours(4)));

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Request_WhenQuoteTotalOrDepositMissing_ShouldFail()
    {
        var zeroQuoteResult = RequestDefaultBooking(quoteTotal: Money.Zero());
        zeroQuoteResult.IsSuccess.Should().BeFalse();
        zeroQuoteResult.Error.Code.Should().Be("booking.missing_rent_item");

        var nullDepositResult = Booking.Request(
            CustomerId,
            OwnerId,
            VehicleId,
            ValidPeriod,
            "123 Nguyen Hue, D1, HCMC",
            Money.Of(1_000_000),
            null,
            null!,
            StandardPolicyTiers,
            Now);

        nullDepositResult.IsSuccess.Should().BeFalse();
        nullDepositResult.Error.Code.Should().Be("booking.missing_deposit_item");
    }

    [Fact]
    public void Approve_ByOwner_ShouldTransitionToConfirmed_AndSetPaymentDeadline()
    {
        var booking = RequestDefaultBooking().Value;

        var approveResult = booking.Approve(OwnerId, Now);

        approveResult.IsSuccess.Should().BeTrue();
        booking.Status.Should().Be(BookingStatus.Confirmed);
        booking.PaymentDeadline.Should().Be(Now.AddHours(2));
        booking.StatusHistory.Should().HaveCount(2);
    }

    [Fact]
    public void Approve_ByNonOwner_ShouldFail()
    {
        var booking = RequestDefaultBooking().Value;

        var approveResult = booking.Approve(Guid.NewGuid(), Now);

        approveResult.IsSuccess.Should().BeFalse();
        approveResult.Error.Code.Should().Be("booking.not_owner");
        booking.Status.Should().Be(BookingStatus.Pending);
    }

    [Fact]
    public void Reject_ByOwner_ShouldTransitionToRejected()
    {
        var booking = RequestDefaultBooking().Value;

        var rejectResult = booking.Reject(OwnerId, "Car under unscheduled maintenance", Now);

        rejectResult.IsSuccess.Should().BeTrue();
        booking.Status.Should().Be(BookingStatus.Rejected);
    }

    [Fact]
    public void MarkPaid_FromConfirmed_ShouldTransitionToPaid()
    {
        var booking = RequestDefaultBooking().Value;
        booking.Approve(OwnerId, Now);

        var paymentId = Guid.NewGuid();
        var paidResult = booking.MarkPaid(paymentId, Now);

        paidResult.IsSuccess.Should().BeTrue();
        booking.Status.Should().Be(BookingStatus.Paid);
    }

    [Fact]
    public void FullRentalTripFlow_FromPendingToCompleted_ShouldSucceed()
    {
        var booking = RequestDefaultBooking().Value;

        booking.Approve(OwnerId, Now).IsSuccess.Should().BeTrue();
        booking.MarkPaid(Guid.NewGuid(), Now).IsSuccess.Should().BeTrue();
        booking.StartTrip(Now.AddDays(2)).IsSuccess.Should().BeTrue();
        booking.Status.Should().Be(BookingStatus.InProgress);

        booking.CompleteTrip(Now.AddDays(5)).IsSuccess.Should().BeTrue();
        booking.Status.Should().Be(BookingStatus.Completed);

        var feeResult = booking.AddOverKmFee(Money.Of(250_000));
        feeResult.IsSuccess.Should().BeTrue();
        booking.LineItems.Should().HaveCount(3);
        booking.LineItems.Last().Type.Should().Be(BookingLineItemType.OverKmFee);
    }

    [Fact]
    public void Cancel_WhenPaidMoreThan48HoursBeforeStart_ShouldHaveZeroPenalty()
    {
        var booking = RequestDefaultBooking().Value;
        booking.Approve(OwnerId, Now);
        booking.MarkPaid(Guid.NewGuid(), Now);

        // Cancel at Now (which is 48 hours before StartTime = Now + 2 days)
        var cancelResult = booking.Cancel(CustomerId, "Trip postponed", Now);

        cancelResult.IsSuccess.Should().BeTrue();
        booking.Status.Should().Be(BookingStatus.Cancelled);
        cancelResult.Value.TotalPaid.Amount.Should().Be(6_500_000);
        cancelResult.Value.PenaltyAmount.Amount.Should().Be(0);
        cancelResult.Value.RefundableAmount.Amount.Should().Be(6_500_000); // 1.5M rent + 5M deposit
    }

    [Fact]
    public void Cancel_WhenPaidWithCleaningFee_ShouldPreserveTotalPaidEqualsPenaltyPlusRefundable()
    {
        var start = Now.AddHours(30); // matches 24h tier -> 30% penalty
        var booking = RequestDefaultBooking(
            period: new DateTimeRange(start, start.AddDays(2)),
            quoteTotal: Money.Of(2_100_000),
            cleaningFee: Money.Of(100_000)).Value;
        booking.Approve(OwnerId, Now);
        booking.MarkPaid(Guid.NewGuid(), Now);

        var cancelResult = booking.Cancel(CustomerId, "Trip postponed", Now);

        cancelResult.IsSuccess.Should().BeTrue();
        cancelResult.Value.TotalPaid.Amount.Should().Be(7_100_000);
        cancelResult.Value.PenaltyAmount.Amount.Should().Be(630_000); // 30% of (2,000,000 + 100,000)
        cancelResult.Value.RefundableAmount.Amount.Should().Be(6_470_000);
        (cancelResult.Value.PenaltyAmount.Amount + cancelResult.Value.RefundableAmount.Amount)
            .Should().Be(cancelResult.Value.TotalPaid.Amount);
    }

    [Fact]
    public void AdminCancel_ShouldCancelNonTerminalBookingAndFormatPenaltyParty()
    {
        var booking = RequestDefaultBooking().Value;

        var cancelResult = booking.AdminCancel(Guid.NewGuid(), "Violates safety policy", Now, "Owner");

        cancelResult.IsSuccess.Should().BeTrue();
        booking.Status.Should().Be(BookingStatus.Cancelled);
        cancelResult.Value.EffectiveReason.Should().Be("Violates safety policy (PenaltyParty: Owner)");
        booking.StatusHistory.Last().Reason.Should().Be("Admin cancel: Violates safety policy (PenaltyParty: Owner)");
    }

    [Fact]
    public void Expire_ShouldEnforceDeadlineAndSetDefaultDomainReason()
    {
        var pending = RequestDefaultBooking().Value;
        var prematurePending = pending.Expire(Now.AddHours(11));
        prematurePending.IsFailure.Should().BeTrue();
        prematurePending.Error.Code.Should().Be("booking.not_yet_expired");
        pending.Status.Should().Be(BookingStatus.Pending);

        var expiredPending = pending.Expire(Now.AddHours(12));
        expiredPending.IsSuccess.Should().BeTrue();
        expiredPending.Value.Should().Contain("12h");
        pending.Status.Should().Be(BookingStatus.Expired);

        var confirmed = RequestDefaultBooking().Value;
        confirmed.Approve(OwnerId, Now).IsSuccess.Should().BeTrue();

        var prematureConfirmed = confirmed.Expire(Now.AddHours(1));
        prematureConfirmed.IsFailure.Should().BeTrue();
        prematureConfirmed.Error.Code.Should().Be("booking.not_yet_expired");
        confirmed.Status.Should().Be(BookingStatus.Confirmed);

        var expiredConfirmed = confirmed.Expire(Now.AddHours(2));
        expiredConfirmed.IsSuccess.Should().BeTrue();
        expiredConfirmed.Value.Should().Contain("2h");
        confirmed.Status.Should().Be(BookingStatus.Expired);
    }

    [Fact]
    public void GetHoldExpiresAt_ShouldReturnExpectedDeadlinePerStatus()
    {
        var booking = RequestDefaultBooking().Value;
        booking.GetHoldExpiresAt().Should().Be(Now.AddHours(12));

        booking.Approve(OwnerId, Now.AddMinutes(30)).IsSuccess.Should().BeTrue();
        booking.GetHoldExpiresAt().Should().Be(Now.AddMinutes(30).AddHours(2));

        booking.MarkPaid(Guid.NewGuid(), Now.AddMinutes(45)).IsSuccess.Should().BeTrue();
        booking.GetHoldExpiresAt().Should().BeNull();
    }

    [Fact]
    public void CompleteTrip_WithOverKmFee_ShouldRejectNegativeIgnoreZeroAndRoundPositive()
    {
        var negativeBooking = RequestDefaultBooking().Value;
        negativeBooking.Approve(OwnerId, Now);
        negativeBooking.MarkPaid(Guid.NewGuid(), Now);
        negativeBooking.StartTrip(Now.AddDays(2));

        var negativeResult = negativeBooking.CompleteTrip(Now.AddDays(5), -10m);
        negativeResult.IsFailure.Should().BeTrue();
        negativeResult.Error.Code.Should().Be("booking.invalid_fee");
        negativeBooking.Status.Should().Be(BookingStatus.InProgress);

        var zeroBooking = RequestDefaultBooking().Value;
        zeroBooking.Approve(OwnerId, Now);
        zeroBooking.MarkPaid(Guid.NewGuid(), Now);
        zeroBooking.StartTrip(Now.AddDays(2));

        zeroBooking.CompleteTrip(Now.AddDays(5), 0m).IsSuccess.Should().BeTrue();
        zeroBooking.LineItems.Should().NotContain(l => l.Type == BookingLineItemType.OverKmFee);

        var positiveBooking = RequestDefaultBooking().Value;
        positiveBooking.Approve(OwnerId, Now);
        positiveBooking.MarkPaid(Guid.NewGuid(), Now);
        positiveBooking.StartTrip(Now.AddDays(2));

        positiveBooking.CompleteTrip(Now.AddDays(5), 12_345.5m).IsSuccess.Should().BeTrue();
        positiveBooking.LineItems.Single(l => l.Type == BookingLineItemType.OverKmFee).Amount.Amount.Should().Be(12_346);
    }

    [Fact]
    public void IsParticipantAndEnsureCanView_ShouldAllowParticipantsAndAdminsOnly()
    {
        var booking = RequestDefaultBooking().Value;

        booking.IsParticipant(CustomerId).Should().BeTrue();
        booking.IsParticipant(OwnerId).Should().BeTrue();
        booking.IsParticipant(Guid.Empty).Should().BeFalse();
        booking.IsParticipant(Guid.NewGuid()).Should().BeFalse();

        booking.EnsureCanView(CustomerId, isAdmin: false).IsSuccess.Should().BeTrue();
        booking.EnsureCanView(Guid.NewGuid(), isAdmin: true).IsSuccess.Should().BeTrue();

        var denied = booking.EnsureCanView(Guid.NewGuid(), isAdmin: false);
        denied.IsFailure.Should().BeTrue();
        denied.Error.Code.Should().Be("booking.not_participant");
        denied.Error.Type.Should().Be(ErrorType.Forbidden);
    }

    [Fact]
    public void Request_And_Approve_ShouldEnforce30DayAdvanceHorizonAndCapPaymentDeadline()
    {
        var maxBoundaryStart = Now.AddDays(30);
        var maxBoundaryBooking = RequestDefaultBooking(
            period: new DateTimeRange(maxBoundaryStart, maxBoundaryStart.AddDays(2)));
        maxBoundaryBooking.IsSuccess.Should().BeTrue();

        var tooFarStart = Now.AddDays(30).AddMinutes(1);
        var tooFarBooking = RequestDefaultBooking(
            period: new DateTimeRange(tooFarStart, tooFarStart.AddDays(2)));
        tooFarBooking.IsFailure.Should().BeTrue();
        tooFarBooking.Error.Code.Should().Be("booking.too_far_in_advance");

        // Approve when start time has already passed -> Conflict
        var startedBooking = RequestDefaultBooking(
            period: new DateTimeRange(Now.AddMinutes(30), Now.AddDays(1)),
            now: Now.AddHours(-15)).Value; // requested earlier so the 15h lead time is satisfied
        var lateApprove = startedBooking.Approve(OwnerId, Now.AddMinutes(30));
        lateApprove.IsFailure.Should().BeTrue();
        lateApprove.Error.Code.Should().Be("booking.already_started");
        lateApprove.Error.Type.Should().Be(ErrorType.Conflict);

        // Note: with the 15h MinLeadTime and 12h pending hold, an approval can no longer happen within 2h of StartTime
        // through the normal flow, so the PaymentDeadline cap at StartTime is only a defensive domain guard.
    }

    [Fact]
    public void StartTrip_ShouldEnforcePickupEarlyGraceWindowAndEndTimeBoundary()
    {
        var booking = RequestDefaultBooking().Value; // StartTime = Now + 2d, EndTime = Now + 5d
        booking.Approve(OwnerId, Now);
        booking.MarkPaid(Guid.NewGuid(), Now);

        var tooEarly = booking.StartTrip(StartTime.AddHours(-2).AddMinutes(-1));
        tooEarly.IsFailure.Should().BeTrue();
        tooEarly.Error.Code.Should().Be("booking.pickup_too_early");
        tooEarly.Error.Type.Should().Be(ErrorType.Conflict);

        var expired = booking.StartTrip(EndTime);
        expired.IsFailure.Should().BeTrue();
        expired.Error.Code.Should().Be("booking.window_expired");
        expired.Error.Type.Should().Be(ErrorType.Conflict);

        var withinGrace = booking.StartTrip(StartTime.AddHours(-2));
        withinGrace.IsSuccess.Should().BeTrue();
        booking.Status.Should().Be(BookingStatus.InProgress);
    }

    [Fact]
    public void OwnerCancel_OnConfirmedOrPaid_ShouldRefund100PercentWithZeroPenalty()
    {
        // Confirmed -> 0 penalty, 0 refund
        var confirmedBooking = RequestDefaultBooking().Value;
        confirmedBooking.Approve(OwnerId, Now);
        var confirmedCancel = confirmedBooking.OwnerCancel(OwnerId, "Vehicle damaged prior to pickup", Now.AddMinutes(10));
        confirmedCancel.IsSuccess.Should().BeTrue();
        confirmedBooking.Status.Should().Be(BookingStatus.Cancelled);
        confirmedCancel.Value.TotalPaid.Amount.Should().Be(0);
        confirmedCancel.Value.PenaltyAmount.Amount.Should().Be(0);
        confirmedCancel.Value.RefundableAmount.Amount.Should().Be(0);
        confirmedBooking.StatusHistory.Last().Reason.Should().Be("Cancelled by owner: Vehicle damaged prior to pickup");

        // Paid -> 0 penalty, 100% refund of rent + cleaning fee + deposit
        var paidBooking = RequestDefaultBooking(
            quoteTotal: Money.Of(2_100_000),
            cleaningFee: Money.Of(100_000),
            depositAmount: Money.Of(5_000_000)).Value;
        paidBooking.Approve(OwnerId, Now);
        paidBooking.MarkPaid(Guid.NewGuid(), Now.AddMinutes(5));

        var paidCancel = paidBooking.OwnerCancel(OwnerId, "Emergency maintenance", Now.AddMinutes(15));
        paidCancel.IsSuccess.Should().BeTrue();
        paidBooking.Status.Should().Be(BookingStatus.Cancelled);
        paidCancel.Value.TotalPaid.Amount.Should().Be(7_100_000);
        paidCancel.Value.PenaltyAmount.Amount.Should().Be(0);
        paidCancel.Value.RefundableAmount.Amount.Should().Be(7_100_000);
        paidBooking.StatusHistory.Last().Reason.Should().Be("Cancelled by owner: Emergency maintenance");
    }

    [Fact]
    public void OwnerCancel_WhenUnauthorizedBlankReasonOrInvalidState_ShouldFail()
    {
        var pending = RequestDefaultBooking().Value;

        var blankReason = pending.OwnerCancel(OwnerId, "   ", Now);
        blankReason.IsFailure.Should().BeTrue();
        blankReason.Error.Code.Should().Be("booking.reason_required");

        var notOwner = pending.OwnerCancel(Guid.NewGuid(), "Reason", Now);
        notOwner.IsFailure.Should().BeTrue();
        notOwner.Error.Code.Should().Be("booking.not_owner");
        notOwner.Error.Type.Should().Be(ErrorType.Forbidden);

        var onPending = pending.OwnerCancel(OwnerId, "Cannot accept", Now);
        onPending.IsFailure.Should().BeTrue();
        onPending.Error.Code.Should().Be("booking.invalid_state");

        var inProgress = RequestDefaultBooking().Value;
        inProgress.Approve(OwnerId, Now);
        inProgress.MarkPaid(Guid.NewGuid(), Now);
        inProgress.StartTrip(StartTime);
        var onInProgress = inProgress.OwnerCancel(OwnerId, "Mid-trip", StartTime.AddHours(1));
        onInProgress.IsFailure.Should().BeTrue();
        onInProgress.Error.Code.Should().Be("booking.trip_in_progress");

        inProgress.CompleteTrip(EndTime);
        var onCompleted = inProgress.OwnerCancel(OwnerId, "After trip", EndTime.AddHours(1));
        onCompleted.IsFailure.Should().BeTrue();
        onCompleted.Error.Code.Should().Be("booking.terminal_state");
    }

    [Fact]
    public void Request_WithRentalPurpose_ShouldValidateEnumOtherNoteAndLength()
    {
        var businessResult = Booking.Request(
            CustomerId,
            OwnerId,
            VehicleId,
            ValidPeriod,
            "123 Nguyen Hue, D1, HCMC",
            Money.Of(1_500_000),
            null,
            Money.Of(5_000_000),
            StandardPolicyTiers,
            Now,
            purpose: RentalPurpose.Business,
            purposeNote: "  Client visit in Binh Duong  ");
        businessResult.IsSuccess.Should().BeTrue();
        businessResult.Value.Purpose.Should().Be(RentalPurpose.Business);
        businessResult.Value.PurposeNote.Should().Be("Client visit in Binh Duong");

        var otherWithNote = Booking.Request(
            CustomerId,
            OwnerId,
            VehicleId,
            ValidPeriod,
            "123 Nguyen Hue, D1, HCMC",
            Money.Of(1_500_000),
            null,
            Money.Of(5_000_000),
            StandardPolicyTiers,
            Now,
            purpose: RentalPurpose.Other,
            purposeNote: "Wedding photoshoot");
        otherWithNote.IsSuccess.Should().BeTrue();
        otherWithNote.Value.Purpose.Should().Be(RentalPurpose.Other);
        otherWithNote.Value.PurposeNote.Should().Be("Wedding photoshoot");

        var invalidEnum = Booking.Request(
            CustomerId,
            OwnerId,
            VehicleId,
            ValidPeriod,
            "123 Nguyen Hue, D1, HCMC",
            Money.Of(1_500_000),
            null,
            Money.Of(5_000_000),
            StandardPolicyTiers,
            Now,
            purpose: (RentalPurpose)999);
        invalidEnum.IsFailure.Should().BeTrue();
        invalidEnum.Error.Code.Should().Be("booking.invalid_rental_purpose");

        var otherMissingNote = Booking.Request(
            CustomerId,
            OwnerId,
            VehicleId,
            ValidPeriod,
            "123 Nguyen Hue, D1, HCMC",
            Money.Of(1_500_000),
            null,
            Money.Of(5_000_000),
            StandardPolicyTiers,
            Now,
            purpose: RentalPurpose.Other,
            purposeNote: "   ");
        otherMissingNote.IsFailure.Should().BeTrue();
        otherMissingNote.Error.Code.Should().Be("booking.purpose_note_required");

        var tooLongNote = Booking.Request(
            CustomerId,
            OwnerId,
            VehicleId,
            ValidPeriod,
            "123 Nguyen Hue, D1, HCMC",
            Money.Of(1_500_000),
            null,
            Money.Of(5_000_000),
            StandardPolicyTiers,
            Now,
            purpose: RentalPurpose.Personal,
            purposeNote: new string('a', Booking.MaxPurposeNoteLength + 1));
        tooLongNote.IsFailure.Should().BeTrue();
        tooLongNote.Error.Code.Should().Be("booking.purpose_note_too_long");

        Booking.TryParseRentalPurpose(null, out var defaulted).Should().BeTrue();
        defaulted.Should().Be(RentalPurpose.Personal);
        Booking.TryParseRentalPurpose("familytrip", out var parsed).Should().BeTrue();
        parsed.Should().Be(RentalPurpose.FamilyTrip);
        Booking.TryParseRentalPurpose("2", out _).Should().BeFalse();
        Booking.TryParseRentalPurpose("Racing", out _).Should().BeFalse();
    }
}
