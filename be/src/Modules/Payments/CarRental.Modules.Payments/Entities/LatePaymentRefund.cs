using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.Modules.Payments.Contracts.Enums;

namespace CarRental.Modules.Payments.Entities;

internal sealed class LatePaymentRefund : Entity<Guid>
{
    public const int MaxReasonLength = 500;
    public const int MaxErrorLength = 1000;

    public Guid BookingId { get; private set; }
    public Guid PaymentId { get; private set; }
    public Guid CustomerId { get; private set; }
    public PaymentMethod Method { get; private set; }
    public string GatewayTransactionId { get; private set; } = string.Empty;
    public string? GatewayPayDate { get; private set; }
    public string? GatewayCurrency { get; private set; }
    public decimal? GatewayAmount { get; private set; }
    public decimal? ExchangeRateSnapshot { get; private set; }
    public Money Amount { get; private set; } = null!;
    public DateTimeOffset OriginalPaymentCompletedAt { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public LatePaymentRefundStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTimeOffset? LastAttemptAt { get; private set; }
    public string? LastError { get; private set; }
    public string? RefundTransactionId { get; private set; }
    public DateTimeOffset? RefundedAt { get; private set; }
    public uint Version { get; private set; }

    private LatePaymentRefund() { }

    private LatePaymentRefund(
        Guid id,
        Guid bookingId,
        Guid paymentId,
        Guid customerId,
        PaymentMethod method,
        string gatewayTransactionId,
        Money amount,
        DateTimeOffset originalPaymentCompletedAt,
        DateTimeOffset recordedAt,
        string reason,
        string? gatewayPayDate = null,
        string? gatewayCurrency = null,
        decimal? gatewayAmount = null,
        decimal? exchangeRateSnapshot = null)
    {
        Id = id;
        BookingId = bookingId;
        PaymentId = paymentId;
        CustomerId = customerId;
        Method = method;
        GatewayTransactionId = gatewayTransactionId.Trim();
        GatewayPayDate = string.IsNullOrWhiteSpace(gatewayPayDate) ? null : gatewayPayDate.Trim();
        GatewayCurrency = string.IsNullOrWhiteSpace(gatewayCurrency) ? null : gatewayCurrency.Trim().ToUpperInvariant();
        GatewayAmount = gatewayAmount;
        ExchangeRateSnapshot = exchangeRateSnapshot;
        Amount = amount;
        OriginalPaymentCompletedAt = originalPaymentCompletedAt;
        RecordedAt = recordedAt;
        Reason = Truncate(string.IsNullOrWhiteSpace(reason) ? "Late payment received after booking expired" : reason.Trim(), MaxReasonLength);
        Status = LatePaymentRefundStatus.Pending;
        AttemptCount = 0;
    }

    public static LatePaymentRefund Record(
        Guid bookingId,
        Guid paymentId,
        Guid customerId,
        PaymentMethod method,
        string gatewayTransactionId,
        Money amount,
        DateTimeOffset originalPaymentCompletedAt,
        DateTimeOffset recordedAt,
        string reason,
        string? gatewayPayDate = null,
        string? gatewayCurrency = null,
        decimal? gatewayAmount = null,
        decimal? exchangeRateSnapshot = null) =>
        new(
            Guid.CreateVersion7(),
            bookingId,
            paymentId,
            customerId,
            method,
            gatewayTransactionId,
            amount,
            originalPaymentCompletedAt,
            recordedAt,
            reason,
            gatewayPayDate,
            gatewayCurrency,
            gatewayAmount,
            exchangeRateSnapshot);

    public void MarkRefunded(string refundTransactionId, DateTimeOffset refundedAt)
    {
        AttemptCount++;
        LastAttemptAt = refundedAt;
        LastError = null;
        Status = LatePaymentRefundStatus.Refunded;
        RefundTransactionId = refundTransactionId.Trim();
        RefundedAt = refundedAt;
    }

    public void MarkManualReviewRequired(string? refundTransactionId, string reason, DateTimeOffset attemptedAt)
    {
        AttemptCount++;
        LastAttemptAt = attemptedAt;
        LastError = Truncate(reason.Trim(), MaxErrorLength);
        Status = LatePaymentRefundStatus.ManualReviewRequired;
        if (!string.IsNullOrWhiteSpace(refundTransactionId))
        {
            RefundTransactionId = refundTransactionId.Trim();
        }
    }

    public void RecordFailedAttempt(string error, DateTimeOffset attemptedAt, int maxAttempts)
    {
        AttemptCount++;
        LastAttemptAt = attemptedAt;
        LastError = Truncate(string.IsNullOrWhiteSpace(error) ? "Refund attempt failed" : error.Trim(), MaxErrorLength);
        if (AttemptCount >= Math.Max(1, maxAttempts))
        {
            Status = LatePaymentRefundStatus.ManualReviewRequired;
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length > maxLength ? value[..maxLength] : value;
}
