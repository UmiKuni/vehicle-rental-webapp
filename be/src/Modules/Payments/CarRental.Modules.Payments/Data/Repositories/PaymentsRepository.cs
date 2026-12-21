using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Entities;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Modules.Payments.Data.Repositories;

internal sealed class PaymentsRepository(PaymentsDbContext db) : IPaymentsRepository
{
    public Task<Payment?> GetPaymentByIdAsync(PaymentId id, CancellationToken ct = default) =>
        db.Payments.SingleOrDefaultAsync(p => p.Id == id, ct);

    public Task<Payment?> GetPaymentByIdReadOnlyAsync(PaymentId id, CancellationToken ct = default) =>
        db.Payments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);

    public Task<Payment?> GetLatestPaymentByBookingIdAsync(Guid bookingId, CancellationToken ct = default) =>
        db.Payments
            .Where(p => p.BookingId == bookingId)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public Task<Payment?> GetPendingPaymentByBookingIdAsync(Guid bookingId, CancellationToken ct = default) =>
        db.Payments
            .Where(p => p.BookingId == bookingId && p.Status == PaymentStatus.Pending)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public Task<Payment?> GetPaymentByGatewayReferenceIdAsync(string gatewayReferenceId, CancellationToken ct = default) =>
        db.Payments
            .Where(p => p.GatewayReferenceId == gatewayReferenceId)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public Task<PaymentAttempt?> GetPaymentAttemptByReferenceIdReadOnlyAsync(string gatewayReferenceId, CancellationToken ct = default) =>
        db.PaymentAttempts
            .AsNoTracking()
            .Where(a => a.GatewayReferenceId == gatewayReferenceId)
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public Task<Deposit?> GetDepositByIdAsync(DepositId id, CancellationToken ct = default) =>
        db.Deposits.SingleOrDefaultAsync(d => d.Id == id, ct);

    public Task<Deposit?> GetDepositByBookingIdAsync(Guid bookingId, CancellationToken ct = default) =>
        db.Deposits.FirstOrDefaultAsync(d => d.BookingId == bookingId, ct);

    public async Task<IReadOnlyList<Deposit>> GetDueDepositsForReleaseAsync(
        DateTimeOffset now,
        CancellationToken ct = default) =>
        await db.Deposits
            .Where(d => d.Status == DepositStatus.Held
                        && !d.IsFrozen
                        && d.ReleaseAfter != null
                        && d.ReleaseAfter <= now)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Guid>> GetDueDepositIdsForReleaseAsync(
        DateTimeOffset now,
        int maxBatchSize = 50,
        CancellationToken ct = default) =>
        await db.Deposits
            .AsNoTracking()
            .Where(d => d.Status == DepositStatus.Held
                        && !d.IsFrozen
                        && d.ReleaseAfter != null
                        && d.ReleaseAfter <= now)
            .OrderBy(d => d.ReleaseAfter)
            .Take(maxBatchSize)
            .Select(d => d.Id.Value)
            .ToListAsync(ct);

    public Task<LatePaymentRefund?> GetLatePaymentRefundByIdAsync(Guid id, CancellationToken ct = default) =>
        db.LatePaymentRefunds
            .SingleOrDefaultAsync(r => r.Id == id, ct);

    public Task<LatePaymentRefund?> GetLatePaymentRefundByTransactionIdAsync(
        string gatewayTransactionId,
        CancellationToken ct = default) =>
        db.LatePaymentRefunds
            .SingleOrDefaultAsync(r => r.GatewayTransactionId == gatewayTransactionId, ct);

    public async Task<IReadOnlyList<LatePaymentRefund>> GetPendingLatePaymentRefundsAsync(
        int maxAttempts,
        CancellationToken ct = default) =>
        await db.LatePaymentRefunds
            .Where(r => r.Status == LatePaymentRefundStatus.Pending && r.AttemptCount < maxAttempts)
            .OrderBy(r => r.RecordedAt)
            .ToListAsync(ct);

    public Task<PendingRefund?> GetPendingRefundByIdAsync(Guid id, CancellationToken ct = default) =>
        db.PendingRefunds.SingleOrDefaultAsync(r => r.Id == id, ct);

    public Task<PendingRefund?> GetPendingRefundByGatewayTransactionIdAsync(string refundTransactionId, CancellationToken ct = default) =>
        db.PendingRefunds.FirstOrDefaultAsync(r => r.GatewayRefundTransactionId == refundTransactionId, ct);

    public async Task<IReadOnlyList<PendingRefund>> GetPendingRefundsForPaymentAsync(Guid paymentId, CancellationToken ct = default) =>
        await db.PendingRefunds
            .Where(r => r.PaymentId == paymentId && r.Status == PendingRefundStatus.Pending)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Guid>> GetPendingRefundIdsForReconciliationAsync(int maxBatchSize = 50, CancellationToken ct = default) =>
        await db.PendingRefunds
            .AsNoTracking()
            .Where(r => r.Status == PendingRefundStatus.Pending
                        && r.Method != PaymentMethod.Transfer
                        && r.GatewayRefundTransactionId != null)
            .OrderBy(r => r.CreatedAt)
            .Take(maxBatchSize)
            .Select(r => r.Id)
            .ToListAsync(ct);

    public Task<bool> HasWebhookBeenProcessedAsync(string transactionId, CancellationToken ct = default) =>
        db.WebhookInboxes.AnyAsync(w => w.Id == transactionId, ct);

    public void AddPayment(Payment payment) =>
        db.Payments.Add(payment);

    public void AddPaymentAttempt(PaymentAttempt attempt) =>
        db.PaymentAttempts.Add(attempt);

    public void AddDeposit(Deposit deposit) =>
        db.Deposits.Add(deposit);

    public void AddWebhookInbox(WebhookInbox entry) =>
        db.WebhookInboxes.Add(entry);

    public void AddLatePaymentRefund(LatePaymentRefund record) =>
        db.LatePaymentRefunds.Add(record);

    public void AddPendingRefund(PendingRefund pendingRefund) =>
        db.PendingRefunds.Add(pendingRefund);

    public void ClearChangeTracker() =>
        db.ChangeTracker.Clear();
}
