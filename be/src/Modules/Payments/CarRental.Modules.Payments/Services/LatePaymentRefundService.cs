using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Redis;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Contracts.Events;
using CarRental.Modules.Payments.Data;
using CarRental.Modules.Payments.Data.Repositories;
using CarRental.Modules.Payments.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CarRental.Modules.Payments.Services;

internal sealed class LatePaymentRefundService : BackgroundService
{
    private const string RefundReason = "Automatic refund: payment received after booking expired";
    private static readonly TimeSpan LeaderLockTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RecordLockTtl = TimeSpan.FromMinutes(2);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _clock;
    private readonly PaymentGatewayOptions _options;
    private readonly ILogger<LatePaymentRefundService> _logger;
    private readonly IDistributedLockProvider _lockProvider;

    public LatePaymentRefundService(
        IServiceScopeFactory scopeFactory,
        TimeProvider clock,
        IOptions<PaymentGatewayOptions> options,
        ILogger<LatePaymentRefundService> logger,
        IDistributedLockProvider? lockProvider = null)
    {
        _scopeFactory = scopeFactory;
        _clock = clock;
        _options = options.Value;
        _logger = logger;
        _lockProvider = lockProvider ?? new InMemoryDistributedLockProvider();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalHours = _options.LatePaymentRefundIntervalHours > 0
            ? _options.LatePaymentRefundIntervalHours
            : 24;
        var interval = TimeSpan.FromHours(intervalHours);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, _clock, stoppingToken);
                await ProcessPendingRefundsOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while processing scheduled late-payment refunds.");
            }
        }
    }

    public async Task<int> ProcessPendingRefundsOnceAsync(CancellationToken ct = default)
    {
        await using var leaderLock = await _lockProvider.TryAcquireAsync(
            "lock:job:late-payment-refund",
            LeaderLockTtl,
            TimeSpan.Zero,
            ct);

        if (leaderLock is null)
            return 0;

        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IPaymentsRepository>();
        var dbContext = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGateway>();
        var outbox = scope.ServiceProvider.GetRequiredService<IEventOutbox>();

        var maxAttempts = _options.LatePaymentRefundMaxAttempts > 0
            ? _options.LatePaymentRefundMaxAttempts
            : 5;

        var pendingRecords = await repository.GetPendingLatePaymentRefundsAsync(maxAttempts, ct);
        if (pendingRecords.Count == 0)
            return 0;

        var refundedCount = 0;

        foreach (var record in pendingRecords)
        {
            await using var recordLock = await _lockProvider.TryAcquireAsync(
                $"lock:payments:late-refund:{record.Id:N}",
                RecordLockTtl,
                TimeSpan.Zero,
                ct);

            if (recordLock is null)
                continue;

            var now = _clock.GetUtcNow();
            var refundRequest = new GatewayRefundRequest(
                record.PaymentId,
                record.Method,
                record.GatewayTransactionId,
                record.Amount.Amount,
                record.Amount.Amount,
                record.Amount.Currency,
                RefundReason,
                record.OriginalPaymentCompletedAt);

            if (record.Method == PaymentMethod.Transfer)
            {
                var transferResult = await gateway.RefundAsync(refundRequest, ct);
                var referenceId = transferResult.IsSuccess
                    ? transferResult.Value.RefundTransactionId
                    : $"TRF-REF-{Guid.CreateVersion7():N}";

                record.MarkManualReviewRequired(
                    referenceId,
                    "Manual bank/Napas disbursement required for late bank transfer payment.",
                    now);

                await dbContext.SaveChangesAsync(ct);

                _logger.LogWarning(
                    "ALERT [Admin Manual Review Required]: Late bank transfer payment {GatewayTransactionId} ({Amount} {Currency}) for Booking {BookingId} / Payment {PaymentId} requires manual bank refund disbursement (Reference: {RefundReference}).",
                    record.GatewayTransactionId,
                    record.Amount.Amount,
                    record.Amount.Currency,
                    record.BookingId,
                    record.PaymentId,
                    referenceId);

                continue;
            }

            var refundResult = await gateway.RefundAsync(refundRequest, ct);
            if (refundResult.IsSuccess)
            {
                if (refundResult.Value.Status == GatewayRefundStatus.Pending)
                {
                    var pendingReason = $"Gateway accepted refund {refundResult.Value.RefundTransactionId}, but its status is pending. Confirm the refund with the payment provider before taking further action.";
                    record.MarkManualReviewRequired(
                        refundResult.Value.RefundTransactionId,
                        pendingReason,
                        now);
                    await dbContext.SaveChangesAsync(ct);

                    _logger.LogWarning(
                        "ALERT [Admin Manual Review Required]: Late payment refund {LatePaymentRefundId} for Booking {BookingId} / Payment {PaymentId} is pending at the gateway (RefundTxn={RefundTransactionId}); no completed-refund notification was sent.",
                        record.Id,
                        record.BookingId,
                        record.PaymentId,
                        refundResult.Value.RefundTransactionId);
                    continue;
                }

                record.MarkRefunded(refundResult.Value.RefundTransactionId, refundResult.Value.ProcessedAt);
                await dbContext.SaveChangesAsync(ct);

                await outbox.PublishAsync(
                    new PaymentRefunded(
                        Guid.CreateVersion7(),
                        refundResult.Value.ProcessedAt,
                        record.BookingId,
                        record.PaymentId,
                        record.Amount,
                        IsFullRefund: true,
                        RefundReason,
                        RentRefundedAmount: Money.Zero(record.Amount.Currency),
                        IsLatePaymentRefund: true),
                    ct);

                refundedCount++;
                _logger.LogInformation(
                    "Automatically refunded late payment {GatewayTransactionId} ({Amount} {Currency}, Method={Method}) for Booking {BookingId} / Payment {PaymentId} -> RefundTxn={RefundTransactionId}.",
                    record.GatewayTransactionId,
                    record.Amount.Amount,
                    record.Amount.Currency,
                    record.Method,
                    record.BookingId,
                    record.PaymentId,
                    refundResult.Value.RefundTransactionId);
            }
            else
            {
                var errorSummary = $"{refundResult.Error.Code}: {refundResult.Error.Message}";
                record.RecordFailedAttempt(errorSummary, now, maxAttempts);
                await dbContext.SaveChangesAsync(ct);

                if (record.Status == LatePaymentRefundStatus.ManualReviewRequired)
                {
                    _logger.LogError(
                        "ALERT [Admin Manual Review Required]: Late payment refund {LatePaymentRefundId} for Booking {BookingId} / Payment {PaymentId} ({GatewayTransactionId}, Method={Method}) exhausted {MaxAttempts} attempts. Last error: {Error}",
                        record.Id,
                        record.BookingId,
                        record.PaymentId,
                        record.GatewayTransactionId,
                        record.Method,
                        maxAttempts,
                        errorSummary);
                }
                else
                {
                    _logger.LogWarning(
                        "Late payment refund attempt {AttemptCount}/{MaxAttempts} failed for {LatePaymentRefundId} ({GatewayTransactionId}, Method={Method}): {Error}",
                        record.AttemptCount,
                        maxAttempts,
                        record.Id,
                        record.GatewayTransactionId,
                        record.Method,
                        errorSummary);
                }
            }
        }

        return refundedCount;
    }
}
