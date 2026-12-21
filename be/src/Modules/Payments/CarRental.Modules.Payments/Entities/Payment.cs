using CarRental.Modules.Payments.Errors;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Payments.Contracts.Enums;

namespace CarRental.Modules.Payments.Entities;

internal class Payment : AggregateRoot<PaymentId>
{
    public Guid BookingId { get; private set; }
    public Money Amount { get; private set; } = null!;
    public PaymentStatus Status { get; private set; }
    public string? GatewayReferenceId { get; private set; }
    public string? GatewayTransactionId { get; private set; }
    public string? GatewayCurrency { get; private set; }
    public decimal? GatewayAmount { get; private set; }
    public decimal? ExchangeRateSnapshot { get; private set; }
    public string? GatewayPayDate { get; private set; }
    public PaymentMethod Method { get; private set; }
    public string? FailureReason { get; private set; }
    public Money DepositPortion { get; private set; } = null!;
    public Money DepositRefundedAmount { get; private set; } = null!;
    public Money RefundedAmount { get; private set; } = null!;
    public string? RefundTransactionId { get; private set; }
    public string? RefundReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public DateTimeOffset? RefundedAt { get; private set; }

    public bool HasDeposit => DepositPortion.Amount > 0;
    public Money RentPortion => Money.Of(Math.Max(0L, Amount.Amount - DepositPortion.Amount), Amount.Currency);
    public Money RentRefundedAmount => Money.Of(Math.Max(0L, (RefundedAmount?.Amount ?? 0L) - (DepositRefundedAmount?.Amount ?? 0L)), Amount.Currency);
    public Money RemainingRefundableAmount => Money.Of(Math.Max(0L, Amount.Amount - (RefundedAmount?.Amount ?? 0L)), Amount.Currency);
    public Money RemainingRentRefundableAmount => Money.Of(Math.Max(0L, RentPortion.Amount - RentRefundedAmount.Amount), Amount.Currency);
    public Money RemainingDepositRefundableAmount => Money.Of(Math.Max(0L, DepositPortion.Amount - (DepositRefundedAmount?.Amount ?? 0L)), Amount.Currency);

    public Money CalculateCancellationRentRefundPortion(Money refundAmount)
    {
        var rentRefund = Math.Min(RentPortion.Amount, Math.Max(0L, refundAmount.Amount - DepositPortion.Amount));
        return Money.Of(rentRefund, Amount.Currency);
    }

    public Money CalculateManualRentRefundPortion(Money refundAmount, Money? priorRefundedAmount)
    {
        var remainingRent = Math.Max(0L, RentPortion.Amount - (priorRefundedAmount?.Amount ?? 0L));
        var rentRefund = Math.Min(refundAmount.Amount, remainingRent);
        return Money.Of(rentRefund, Amount.Currency);
    }
    public bool CanBeRefunded =>
        Status is PaymentStatus.Success or PaymentStatus.PartiallyRefunded
        && !string.IsNullOrWhiteSpace(GatewayTransactionId)
        && RemainingRefundableAmount.Amount > 0;

    private Payment() { }

    private Payment(
        PaymentId id,
        Guid bookingId,
        Money amount,
        Money depositPortion,
        DateTimeOffset now)
    {
        Id = id;
        BookingId = bookingId;
        Amount = amount;
        DepositPortion = depositPortion;
        DepositRefundedAmount = Money.Zero(amount.Currency);
        RefundedAmount = Money.Zero(amount.Currency);
        Status = PaymentStatus.Pending;
        Method = PaymentMethod.Transfer;
        CreatedAt = now;
    }

    public static Result<Payment> CreatePending(
        Guid bookingId,
        Money amount,
        Money depositPortion,
        DateTimeOffset now)
    {
        if (bookingId == Guid.Empty)
            return Result.Failure<Payment>(PaymentsErrors.InvalidBooking);

        if (amount == null || amount.Amount <= 0)
            return Result.Failure<Payment>(PaymentsErrors.InvalidAmount);

        if (depositPortion == null || depositPortion.Amount < 0)
            return Result.Failure<Payment>(PaymentsErrors.InvalidDepositPortion);

        if (depositPortion.Amount > amount.Amount)
            return Result.Failure<Payment>(PaymentsErrors.DepositExceedsAmount);

        return Result.Success(new Payment(PaymentId.New(), bookingId, amount, depositPortion, now));
    }

    public static Result<Payment> CreateFromBreakdown(
        Guid bookingId,
        Money rentAmount,
        Money depositAmount,
        DateTimeOffset now)
    {
        if (rentAmount is null)
            return Result.Failure<Payment>(PaymentsErrors.InvalidAmount);

        if (depositAmount is null)
            return Result.Failure<Payment>(PaymentsErrors.InvalidDepositPortion);

        var totalAmount = rentAmount.Add(depositAmount);
        return CreatePending(bookingId, totalAmount, depositAmount, now);
    }

    public Result EnsureMatchesAmount(decimal receivedAmount) =>
        receivedAmount == Amount.Amount
            ? Result.Success()
            : PaymentsErrors.AmountMismatch;

    public Result SetPaymentMethod(PaymentMethod method)
    {
        if (Status != PaymentStatus.Pending)
            return Result.Failure(PaymentsErrors.InvalidState("Pending", Status));

        Method = method;
        return Result.Success();
    }

    public void SetGatewayReferenceId(string? referenceId)
    {
        GatewayReferenceId = string.IsNullOrWhiteSpace(referenceId) ? null : referenceId.Trim();
    }

    public void SetGatewayQuoteSnapshot(string? currency, decimal? amount, decimal? exchangeRate)
    {
        GatewayCurrency = string.IsNullOrWhiteSpace(currency) ? null : currency.Trim().ToUpperInvariant();
        GatewayAmount = amount;
        ExchangeRateSnapshot = exchangeRate;
    }

    public Result MarkSuccess(string gatewayTransactionId, DateTimeOffset now, string? gatewayPayDate = null)
    {
        if (Status != PaymentStatus.Pending)
            return Result.Failure(PaymentsErrors.InvalidState("Pending", Status));

        if (string.IsNullOrWhiteSpace(gatewayTransactionId))
            return Result.Failure(PaymentsErrors.InvalidTransactionId);

        Status = PaymentStatus.Success;
        GatewayTransactionId = gatewayTransactionId.Trim();
        GatewayPayDate = string.IsNullOrWhiteSpace(gatewayPayDate) ? null : gatewayPayDate.Trim();
        CompletedAt = now;

        return Result.Success();
    }

    public Result MarkFailed(string gatewayTransactionId, string reason, DateTimeOffset now)
    {
        if (Status != PaymentStatus.Pending)
            return Result.Failure(PaymentsErrors.InvalidState("Pending", Status));

        Status = PaymentStatus.Failed;
        GatewayTransactionId = string.IsNullOrWhiteSpace(gatewayTransactionId) ? null : gatewayTransactionId.Trim();
        FailureReason = string.IsNullOrWhiteSpace(reason) ? "Payment failed" : reason.Trim();
        CompletedAt = now;

        return Result.Success();
    }

    public Result Cancel(string reason, DateTimeOffset now)
    {
        if (Status != PaymentStatus.Pending)
            return Result.Failure(PaymentsErrors.InvalidState("Pending", Status));

        Status = PaymentStatus.Failed;
        FailureReason = string.IsNullOrWhiteSpace(reason) ? "Payment cancelled" : reason.Trim();
        CompletedAt = now;

        return Result.Success();
    }

    public Money CalculateCancellationRefund(Money? requestedRefundable)
    {
        if (!CanBeRefunded || requestedRefundable is null || requestedRefundable.Amount <= 0)
            return Money.Zero(Amount.Currency);

        var clamped = Math.Min(requestedRefundable.Amount, RemainingRefundableAmount.Amount);
        return Money.Of(clamped, Amount.Currency);
    }

    public Result ValidateRefund(
        Money refundAmount,
        string reason,
        long? maxRefundableCap = null,
        long reservedPendingAmount = 0)
    {
        if (Status != PaymentStatus.Success && Status != PaymentStatus.PartiallyRefunded)
            return PaymentsErrors.InvalidState("Success or PartiallyRefunded", Status);

        if (string.IsNullOrWhiteSpace(GatewayTransactionId))
            return PaymentsErrors.MissingGatewayTransactionId;

        if (refundAmount is null || refundAmount.Amount <= 0)
            return PaymentsErrors.InvalidRefundAmount;

        if (string.IsNullOrWhiteSpace(reason))
            return PaymentsErrors.RefundReasonRequired;

        if (reason.Trim().Length > 500)
            return PaymentsErrors.RefundReasonTooLong;

        var baseRemaining = maxRefundableCap ?? RemainingRefundableAmount.Amount;
        var effectiveRemaining = Math.Max(0L, baseRemaining - Math.Max(0L, reservedPendingAmount));
        if (refundAmount.Amount > effectiveRemaining)
            return PaymentsErrors.RefundExceedsAmount;

        return Result.Success();
    }

    public Result Refund(
        Money refundAmount,
        string refundTransactionId,
        string reason,
        DateTimeOffset now,
        bool isDepositRefund = false)
    {
        var validation = ValidateRefund(refundAmount, reason);
        if (validation.IsFailure)
            return validation;

        if (string.IsNullOrWhiteSpace(refundTransactionId))
            return PaymentsErrors.InvalidTransactionId;

        var currentRefunded = RefundedAmount?.Amount ?? 0;
        var totalRefunded = currentRefunded + refundAmount.Amount;
        RefundedAmount = Money.Of(totalRefunded, Amount.Currency);

        if (isDepositRefund)
        {
            var currentDepositRefunded = DepositRefundedAmount?.Amount ?? 0;
            DepositRefundedAmount = Money.Of(Math.Min(DepositPortion.Amount, currentDepositRefunded + refundAmount.Amount), Amount.Currency);
        }

        RefundTransactionId = refundTransactionId.Trim();
        RefundReason = reason.Trim();
        RefundedAt = now;
        Status = totalRefunded == Amount.Amount
            ? PaymentStatus.Refunded
            : PaymentStatus.PartiallyRefunded;

        return Result.Success();
    }
}
