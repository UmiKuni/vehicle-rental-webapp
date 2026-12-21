using System.Text.Json;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Redis;
using CarRental.Modules.Bookings.Contracts.Events;
using CarRental.Modules.Handover.Contracts.Events;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Contracts.Events;
using CarRental.Modules.Payments.Data;
using CarRental.Modules.Payments.Data.Repositories;
using CarRental.Modules.Payments.Entities;
using CarRental.Modules.Payments.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Wolverine.Attributes;

namespace CarRental.Modules.Payments.EventHandlers;

[WolverineHandler]
[StickyHandler("payments-events")]
public sealed class PaymentsEventHandlers
{
    private static readonly TimeSpan RefundLockTtl = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RefundLockWait = TimeSpan.FromSeconds(5);

    public Task Handle(BookingCancelled message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IPaymentsRepository>(),
            services.GetRequiredService<PaymentsDbContext>(),
            services.GetService<IPaymentGateway>(),
            services.GetService<IEventOutbox>(),
            services.GetRequiredService<TimeProvider>(),
            services.GetRequiredService<ILogger<PaymentsEventHandlers>>(),
            services.GetService<IDistributedLockProvider>(),
            ct);

    public Task Handle(BookingExpired message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IPaymentsRepository>(),
            services.GetRequiredService<PaymentsDbContext>(),
            services.GetRequiredService<TimeProvider>(),
            ct);

    public Task Handle(HandoverConfirmed message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IPaymentsRepository>(),
            services.GetRequiredService<PaymentsDbContext>(),
            services.GetRequiredService<TimeProvider>(),
            ct);

    internal Task Handle(
        BookingCancelled message,
        IPaymentsRepository repository,
        PaymentsDbContext dbContext,
        TimeProvider clock,
        CancellationToken ct) =>
        Handle(message, repository, dbContext, gateway: null, outbox: null, clock, NullLogger<PaymentsEventHandlers>.Instance, lockProvider: null, ct);

    internal Task Handle(
        BookingCancelled message,
        IPaymentsRepository repository,
        PaymentsDbContext dbContext,
        IPaymentGateway? gateway,
        IEventOutbox? outbox,
        TimeProvider clock,
        CancellationToken ct) =>
        Handle(message, repository, dbContext, gateway, outbox, clock, NullLogger<PaymentsEventHandlers>.Instance, lockProvider: null, ct);

    internal Task Handle(
        BookingCancelled message,
        IPaymentsRepository repository,
        PaymentsDbContext dbContext,
        IPaymentGateway? gateway,
        IEventOutbox? outbox,
        TimeProvider clock,
        ILogger<PaymentsEventHandlers> logger,
        CancellationToken ct) =>
        Handle(message, repository, dbContext, gateway, outbox, clock, logger, lockProvider: null, ct);

    internal async Task Handle(
        BookingCancelled message,
        IPaymentsRepository repository,
        PaymentsDbContext dbContext,
        IPaymentGateway? gateway,
        IEventOutbox? outbox,
        TimeProvider clock,
        ILogger<PaymentsEventHandlers> logger,
        IDistributedLockProvider? lockProvider,
        CancellationToken ct)
    {
        if (message.BookingId == Guid.Empty)
            return;

        var now = clock.GetUtcNow();
        var changed = false;
        PaymentRefunded? refundedEvent = null;

        var pendingPayment = await repository.GetPendingPaymentByBookingIdAsync(message.BookingId, ct);
        if (pendingPayment is not null)
        {
            var cancelResult = pendingPayment.Cancel(message.Reason, now);
            if (cancelResult.IsSuccess)
                changed = true;
        }

        if (message.RefundableAmount is not null && message.RefundableAmount.Amount > 0 && gateway is not null)
        {
            var refundInboxKey = message.EventId != Guid.Empty ? $"booking-cancelled:{message.EventId:N}" : null;
            var alreadyRefunded = refundInboxKey is not null
                && await repository.HasWebhookBeenProcessedAsync(refundInboxKey, ct);

            if (!alreadyRefunded)
            {
                var preLookup = await repository.GetLatestPaymentByBookingIdAsync(message.BookingId, ct);
                if (preLookup is not null)
                {
                    IDistributedLockHandle? refundLock = null;
                    try
                    {
                        if (lockProvider is not null)
                        {
                            refundLock = await lockProvider.TryAcquireAsync(
                                $"lock:payments:refund:{preLookup.Id.Value:N}",
                                RefundLockTtl,
                                RefundLockWait,
                                failOpen: false,
                                ct);
                            if (refundLock is null)
                                throw new InvalidOperationException(
                                    $"Unable to acquire refund lock for Payment {preLookup.Id.Value} while handling BookingCancelled {message.EventId}.");

                            repository.ClearChangeTracker();
                            pendingPayment = await repository.GetPendingPaymentByBookingIdAsync(message.BookingId, ct);
                            if (pendingPayment is not null && pendingPayment.Cancel(message.Reason, now).IsSuccess)
                                changed = true;
                        }

                        var latestPayment = await repository.GetLatestPaymentByBookingIdAsync(message.BookingId, ct);
                        var refundMoney = latestPayment?.CalculateCancellationRefund(message.RefundableAmount);
                        if (latestPayment is not null && refundMoney is not null && refundMoney.Amount > 0)
                        {
                            var pendingRefunds = await repository.GetPendingRefundsForPaymentAsync(latestPayment.Id.Value, ct);
                            var reservedAmount = pendingRefunds?.Sum(r => r.Amount.Amount) ?? 0L;
                            var availableAmount = Math.Max(0L, Math.Min(refundMoney.Amount, latestPayment.RemainingRefundableAmount.Amount) - reservedAmount);

                            if (availableAmount > 0)
                            {
                                var effectiveRefundMoney = Money.Of(availableAmount, latestPayment.Amount.Currency);
                                var refundReason = string.IsNullOrWhiteSpace(message.Reason)
                                    ? "Booking cancelled"
                                    : message.Reason.Trim();
                                var idempotencyKey = message.EventId != Guid.Empty
                                    ? $"booking-cancelled-{message.EventId:N}"
                                    : $"booking-cancelled-{latestPayment.Id.Value:N}-{availableAmount}";

                                var gatewayResult = await gateway.RefundAsync(
                                    new GatewayRefundRequest(
                                        latestPayment.Id.Value,
                                        latestPayment.Method,
                                        latestPayment.GatewayTransactionId!,
                                        availableAmount,
                                        latestPayment.Amount.Amount,
                                        latestPayment.Amount.Currency,
                                        refundReason,
                                        latestPayment.CompletedAt,
                                        IdempotencyKey: idempotencyKey,
                                        GatewayPayDate: latestPayment.GatewayPayDate,
                                        GatewayCurrency: latestPayment.GatewayCurrency,
                                        GatewayAmount: latestPayment.GatewayAmount,
                                        ExchangeRateSnapshot: latestPayment.ExchangeRateSnapshot),
                                    ct);

                                if (gatewayResult.IsFailure)
                                {
                                    logger.LogError(
                                        "Cancellation refund failed for Payment {PaymentId} / Booking {BookingId}: {ErrorCode} {ErrorMessage}. Throwing for Wolverine retry.",
                                        latestPayment.Id.Value,
                                        latestPayment.BookingId,
                                        gatewayResult.Error.Code,
                                        gatewayResult.Error.Message);
                                    throw new InvalidOperationException(
                                        $"Cancellation refund failed for Payment {latestPayment.Id.Value}: {gatewayResult.Error.Code} - {gatewayResult.Error.Message}");
                                }

                                var rentRefunded = latestPayment.CalculateCancellationRentRefundPortion(effectiveRefundMoney);

                                if (gatewayResult.Value.Status == GatewayRefundStatus.Pending)
                                {
                                    repository.AddPendingRefund(new PendingRefund(
                                        Guid.CreateVersion7(),
                                        latestPayment.Id.Value,
                                        latestPayment.BookingId,
                                        latestPayment.Method,
                                        effectiveRefundMoney,
                                        rentRefunded,
                                        isDepositRefund: false,
                                        idempotencyKey,
                                        gatewayResult.Value.RefundTransactionId,
                                        refundReason,
                                        now));
                                    if (refundInboxKey is not null)
                                    {
                                        var payloadJson = JsonSerializer.Serialize(new
                                        {
                                            Event = nameof(BookingCancelled),
                                            message.EventId,
                                            message.BookingId,
                                            PaymentId = latestPayment.Id.Value,
                                            RefundAmount = availableAmount,
                                            RefundTransactionId = gatewayResult.Value.RefundTransactionId,
                                            RefundStatus = gatewayResult.Value.Status.ToString()
                                        });
                                        repository.AddWebhookInbox(new WebhookInbox(refundInboxKey, now, payloadJson));
                                    }

                                    changed = true;
                                    logger.LogWarning(
                                        "Refund {RefundTransactionId} for Payment {PaymentId} / Booking {BookingId} is pending at the gateway; recorded in pending_refunds for reconciliation.",
                                        gatewayResult.Value.RefundTransactionId,
                                        latestPayment.Id.Value,
                                        latestPayment.BookingId);
                                }
                                else
                                {
                                    var refundResult = latestPayment.Refund(
                                        effectiveRefundMoney,
                                        gatewayResult.Value.RefundTransactionId,
                                        refundReason,
                                        gatewayResult.Value.ProcessedAt,
                                        isDepositRefund: false);

                                    if (refundResult.IsSuccess)
                                    {
                                        if (refundInboxKey is not null)
                                        {
                                            var payloadJson = JsonSerializer.Serialize(new
                                            {
                                                Event = nameof(BookingCancelled),
                                                message.EventId,
                                                message.BookingId,
                                                PaymentId = latestPayment.Id.Value,
                                                RefundAmount = availableAmount
                                            });
                                            repository.AddWebhookInbox(new WebhookInbox(refundInboxKey, now, payloadJson));
                                        }

                                        changed = true;
                                        refundedEvent = new PaymentRefunded(
                                            Guid.CreateVersion7(),
                                            gatewayResult.Value.ProcessedAt,
                                            latestPayment.BookingId,
                                            latestPayment.Id.Value,
                                            effectiveRefundMoney,
                                            latestPayment.Status == PaymentStatus.Refunded,
                                            refundReason,
                                            RentRefundedAmount: rentRefunded,
                                            IsLatePaymentRefund: false);
                                    }
                                }
                            }
                        }
                    }
                    finally
                    {
                        if (refundLock is not null)
                            await refundLock.DisposeAsync();
                    }
                }
            }
        }

        var deposit = await repository.GetDepositByBookingIdAsync(message.BookingId, ct);
        if (deposit is not null && deposit.Release(now).IsSuccess)
            changed = true;

        if (refundedEvent is not null && outbox is not null)
        {
            await outbox.SaveChangesAndPublishAsync(dbContext, refundedEvent, ct);
        }
        else if (changed)
        {
            await dbContext.SaveChangesAsync(ct);
        }
    }

    internal async Task Handle(
        BookingExpired message,
        IPaymentsRepository repository,
        PaymentsDbContext dbContext,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (message.BookingId == Guid.Empty)
            return;

        var pendingPayment = await repository.GetPendingPaymentByBookingIdAsync(message.BookingId, ct);
        if (pendingPayment is null)
            return;

        var cancelResult = pendingPayment.Cancel(message.Reason, clock.GetUtcNow());
        if (cancelResult.IsSuccess)
            await dbContext.SaveChangesAsync(ct);
    }

    internal async Task Handle(
        HandoverConfirmed message,
        IPaymentsRepository repository,
        PaymentsDbContext dbContext,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (message.BookingId == Guid.Empty)
            return;

        if (!string.Equals(message.Type, "Return", StringComparison.OrdinalIgnoreCase))
            return;

        var deposit = await repository.GetDepositByBookingIdAsync(message.BookingId, ct);
        if (deposit is null)
            return;

        if (deposit.ScheduleAutoReleaseAfterReturn(message.ConfirmedAt).IsSuccess)
            await dbContext.SaveChangesAsync(ct);
    }
}
