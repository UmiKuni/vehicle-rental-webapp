using CarRental.Modules.Payments.Entities;

namespace CarRental.Modules.Payments.Data.Repositories;

internal interface IPaymentsRepository
{
    Task<Payment?> GetPaymentByIdAsync(PaymentId id, CancellationToken ct = default);

    Task<Payment?> GetPaymentByIdReadOnlyAsync(PaymentId id, CancellationToken ct = default);

    Task<Payment?> GetLatestPaymentByBookingIdAsync(Guid bookingId, CancellationToken ct = default);

    Task<Payment?> GetPendingPaymentByBookingIdAsync(Guid bookingId, CancellationToken ct = default);

    Task<Payment?> GetPaymentByGatewayReferenceIdAsync(string gatewayReferenceId, CancellationToken ct = default);

    Task<PaymentAttempt?> GetPaymentAttemptByReferenceIdReadOnlyAsync(string gatewayReferenceId, CancellationToken ct = default);

    Task<Deposit?> GetDepositByIdAsync(DepositId id, CancellationToken ct = default);

    Task<Deposit?> GetDepositByBookingIdAsync(Guid bookingId, CancellationToken ct = default);

    Task<IReadOnlyList<Deposit>> GetDueDepositsForReleaseAsync(DateTimeOffset now, CancellationToken ct = default);

    Task<IReadOnlyList<Guid>> GetDueDepositIdsForReleaseAsync(DateTimeOffset now, int maxBatchSize = 50, CancellationToken ct = default);

    Task<LatePaymentRefund?> GetLatePaymentRefundByIdAsync(Guid id, CancellationToken ct = default);

    Task<LatePaymentRefund?> GetLatePaymentRefundByTransactionIdAsync(string gatewayTransactionId, CancellationToken ct = default);

    Task<IReadOnlyList<LatePaymentRefund>> GetPendingLatePaymentRefundsAsync(int maxAttempts, CancellationToken ct = default);

    Task<PendingRefund?> GetPendingRefundByIdAsync(Guid id, CancellationToken ct = default);

    Task<PendingRefund?> GetPendingRefundByGatewayTransactionIdAsync(string refundTransactionId, CancellationToken ct = default);

    Task<IReadOnlyList<PendingRefund>> GetPendingRefundsForPaymentAsync(Guid paymentId, CancellationToken ct = default);

    Task<IReadOnlyList<Guid>> GetPendingRefundIdsForReconciliationAsync(int maxBatchSize = 50, CancellationToken ct = default);

    Task<bool> HasWebhookBeenProcessedAsync(string transactionId, CancellationToken ct = default);

    void AddPayment(Payment payment);

    void AddPaymentAttempt(PaymentAttempt attempt);

    void AddDeposit(Deposit deposit);

    void AddWebhookInbox(WebhookInbox entry);

    void AddLatePaymentRefund(LatePaymentRefund record);

    void AddPendingRefund(PendingRefund pendingRefund);

    void ClearChangeTracker();
}
