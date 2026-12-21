using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Redis;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Contracts.Events;
using CarRental.Modules.Payments.Data;
using CarRental.Modules.Payments.Data.Repositories;
using CarRental.Modules.Payments.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CarRental.Modules.Payments.Services;

internal sealed class PendingRefundReconciliationService : BackgroundService
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LeaderLockTtl = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan RefundLockTtl = TimeSpan.FromSeconds(30);
    private const int MaxPollAttempts = 20;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _clock;
    private readonly ILogger<PendingRefundReconciliationService> _logger;
    private readonly IDistributedLockProvider _lockProvider;

    public PendingRefundReconciliationService(
        IServiceScopeFactory scopeFactory,
        TimeProvider clock,
        ILogger<PendingRefundReconciliationService> logger,
        IDistributedLockProvider? lockProvider = null)
    {
        _scopeFactory = scopeFactory;
        _clock = clock;
        _logger = logger;
        _lockProvider = lockProvider ?? new InMemoryDistributedLockProvider(clock);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(InitialDelay, _clock, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ReconcileOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while reconciling pending gateway refunds.");
            }

            try
            {
                await Task.Delay(Interval, _clock, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task<int> ReconcileOnceAsync(CancellationToken ct = default)
    {
        await using var leaderLock = await _lockProvider.TryAcquireAsync(
            "lock:job:pending-refund-reconciliation",
            LeaderLockTtl,
            TimeSpan.Zero,
            failOpen: false,
            ct);

        if (leaderLock is null)
            return 0;

        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IPaymentsRepository>();
        var dbContext = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGateway>();
        var outbox = scope.ServiceProvider.GetRequiredService<IEventOutbox>();

        var pendingIds = await repository.GetPendingRefundIdsForReconciliationAsync(50, ct);
        if (pendingIds.Count == 0)
            return 0;

        var reconciledCount = 0;

        foreach (var pendingId in pendingIds)
        {
            repository.ClearChangeTracker();
            var snapshot = await repository.GetPendingRefundByIdAsync(pendingId, ct);
            if (snapshot is null || snapshot.Status != PendingRefundStatus.Pending || string.IsNullOrWhiteSpace(snapshot.GatewayRefundTransactionId))
                continue;

            var statusResult = await gateway.GetRefundStatusAsync(snapshot.Method, snapshot.GatewayRefundTransactionId, ct);
            var now = _clock.GetUtcNow();

            if (statusResult.IsFailure)
            {
                snapshot.RecordPollFailure(statusResult.Error.Message, now, terminal: snapshot.RetryCount + 1 >= MaxPollAttempts);
                try
                {
                    await dbContext.SaveChangesAsync(ct);
                }
                catch (DbUpdateConcurrencyException)
                {
                    repository.ClearChangeTracker();
                }

                continue;
            }

            if (statusResult.Value.Status == GatewayRefundStatus.Pending)
                continue;

            await using var refundLock = await _lockProvider.TryAcquireAsync(
                $"lock:payments:refund:{snapshot.PaymentId:N}",
                RefundLockTtl,
                TimeSpan.Zero,
                failOpen: false,
                ct);

            if (refundLock is null)
                continue;

            repository.ClearChangeTracker();
            var pending = await repository.GetPendingRefundByIdAsync(pendingId, ct);
            var payment = await repository.GetPaymentByIdAsync(PaymentId.From(snapshot.PaymentId), ct);
            if (pending is null || payment is null || pending.Status != PendingRefundStatus.Pending)
                continue;

            var txId = string.IsNullOrWhiteSpace(statusResult.Value.RefundTransactionId)
                ? pending.GatewayRefundTransactionId!
                : statusResult.Value.RefundTransactionId;

            pending.MarkCompleted(txId, now);
            var applyResult = payment.Refund(pending.Amount, txId, pending.Reason, now, pending.IsDepositRefund);
            if (applyResult.IsFailure)
            {
                pending.RecordPollFailure(applyResult.Error.Message, now, terminal: true);
                await dbContext.SaveChangesAsync(ct);
                continue;
            }

            var refundedEvent = new PaymentRefunded(
                Guid.CreateVersion7(),
                now,
                payment.BookingId,
                payment.Id.Value,
                pending.Amount,
                payment.Status == PaymentStatus.Refunded,
                pending.Reason,
                RentRefundedAmount: pending.RentRefundedPortion,
                IsLatePaymentRefund: false);

            try
            {
                await outbox.SaveChangesAndPublishAsync(dbContext, refundedEvent, ct);
                reconciledCount++;
            }
            catch (DbUpdateConcurrencyException)
            {
                repository.ClearChangeTracker();
            }
        }

        if (reconciledCount > 0)
            _logger.LogInformation("Reconciled {ReconciledCount} pending refund(s) as completed.", reconciledCount);

        return reconciledCount;
    }
}
