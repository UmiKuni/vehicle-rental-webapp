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
}
