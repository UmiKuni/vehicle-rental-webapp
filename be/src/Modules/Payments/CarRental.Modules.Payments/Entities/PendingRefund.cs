using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.Modules.Payments.Contracts.Enums;

namespace CarRental.Modules.Payments.Entities;

internal enum PendingRefundStatus
{
    Pending = 0,
    Completed = 1,
    Failed = 2
}

internal sealed class PendingRefund : AggregateRoot<Guid>
{
    public Guid PaymentId { get; private set; }
    public Guid BookingId { get; private set; }
    public PaymentMethod Method { get; private set; }
    public Money Amount { get; private set; } = null!;
    public Money RentRefundedPortion { get; private set; } = null!;
    public bool IsDepositRefund { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public string? GatewayRefundTransactionId { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public PendingRefundStatus Status { get; private set; }
    public int RetryCount { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    private PendingRefund() { }

    public PendingRefund(
        Guid id,
        Guid paymentId,
        Guid bookingId,
        PaymentMethod method,
        Money amount,
        Money rentRefundedPortion,
        bool isDepositRefund,
        string idempotencyKey,
        string? gatewayRefundTransactionId,
        string reason,
        DateTimeOffset now)
    {
        Id = id;
        PaymentId = paymentId;
        BookingId = bookingId;
        Method = method;
        Amount = amount;
        RentRefundedPortion = rentRefundedPortion;
        IsDepositRefund = isDepositRefund;
        IdempotencyKey = Truncate(idempotencyKey, 128)!;
        GatewayRefundTransactionId = Truncate(gatewayRefundTransactionId, 128);
        Reason = Truncate(reason, 500) ?? "Refund pending";
        Status = PendingRefundStatus.Pending;
        RetryCount = 0;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public void MarkCompleted(string? refundTransactionId, DateTimeOffset completedAt)
    {
        if (Status == PendingRefundStatus.Completed)
            return;

        if (!string.IsNullOrWhiteSpace(refundTransactionId))
            GatewayRefundTransactionId = Truncate(refundTransactionId, 128);

        Status = PendingRefundStatus.Completed;
        CompletedAt = completedAt;
        UpdatedAt = completedAt;
        LastError = null;
    }

    public void RecordPollFailure(string? error, DateTimeOffset now, bool terminal = false)
    {
        RetryCount++;
        LastError = Truncate(error, 500);
        UpdatedAt = now;
        if (terminal)
            Status = PendingRefundStatus.Failed;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }
}
