using System.Text.Json;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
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
    public Task Handle(BookingCancelled message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IPaymentsRepository>(),
            services.GetRequiredService<PaymentsDbContext>(),
            services.GetService<IPaymentGateway>(),
            services.GetService<IEventOutbox>(),
            services.GetRequiredService<TimeProvider>(),
            services.GetRequiredService<ILogger<PaymentsEventHandlers>>(),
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
        Handle(message, repository, dbContext, gateway: null, outbox: null, clock, ct);

    internal Task Handle(
        BookingCancelled message,
        IPaymentsRepository repository,
        PaymentsDbContext dbContext,
        IPaymentGateway? gateway,
        IEventOutbox? outbox,
        TimeProvider clock,
        CancellationToken ct) =>
        Handle(message, repository, dbContext, gateway, outbox, clock, NullLogger<PaymentsEventHandlers>.Instance, ct);

    internal async Task Handle(
        BookingCancelled message,
        IPaymentsRepository repository,
        PaymentsDbContext dbContext,
        IPaymentGateway? gateway,
        IEventOutbox? outbox,
        TimeProvider clock,
        ILogger<PaymentsEventHandlers> logger,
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
                var latestPayment = await repository.GetLatestPaymentByBookingIdAsync(message.BookingId, ct);
                var refundMoney = latestPayment?.CalculateCancellationRefund(message.RefundableAmount);
                if (latestPayment is not null && refundMoney is not null && refundMoney.Amount > 0)
                {
                    var refundAmount = refundMoney.Amount;
                    var refundReason = string.IsNullOrWhiteSpace(message.Reason)
                        ? "Booking cancelled"
                        : message.Reason.Trim();

                    var gatewayResult = await gateway.RefundAsync(
                        new GatewayRefundRequest(
                            latestPayment.Id.Value,
                            latestPayment.Method,
                            latestPayment.GatewayTransactionId!,
                            refundAmount,
                            latestPayment.Amount.Amount,
                            latestPayment.Amount.Currency,
                            refundReason,
                            latestPayment.CompletedAt),
                        ct);

                    if (gatewayResult.IsSuccess)
                    {
                        if (gatewayResult.Value.Status == GatewayRefundStatus.Pending)
                        {
                            if (refundInboxKey is not null)
                            {
                                var payloadJson = JsonSerializer.Serialize(new
                                {
                                    Event = nameof(BookingCancelled),
                                    message.EventId,
                                    message.BookingId,
                                    PaymentId = latestPayment.Id.Value,
                                    RefundAmount = refundAmount,
                                    RefundTransactionId = gatewayResult.Value.RefundTransactionId,
                                    RefundStatus = gatewayResult.Value.Status.ToString()
                                });
                                repository.AddWebhookInbox(new WebhookInbox(refundInboxKey, now, payloadJson));
                                changed = true;
                            }

                            logger.LogWarning(
                                "Refund {RefundTransactionId} for Payment {PaymentId} / Booking {BookingId} is pending at the gateway; it was not recorded as completed and no refund notification was sent.",
                                gatewayResult.Value.RefundTransactionId,
                                latestPayment.Id.Value,
                                latestPayment.BookingId);
                        }
                        else
                        {
                            var refundResult = latestPayment.Refund(
                                refundMoney,
                                gatewayResult.Value.RefundTransactionId,
                                refundReason,
                                gatewayResult.Value.ProcessedAt);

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
                                        RefundAmount = refundAmount
                                    });
                                    repository.AddWebhookInbox(new WebhookInbox(refundInboxKey, now, payloadJson));
                                }

                                changed = true;
                                var rentRefunded = latestPayment.CalculateCancellationRentRefundPortion(refundMoney);
                                refundedEvent = new PaymentRefunded(
                                    Guid.CreateVersion7(),
                                    gatewayResult.Value.ProcessedAt,
                                    latestPayment.BookingId,
                                    latestPayment.Id.Value,
                                    refundMoney,
                                    latestPayment.Status == PaymentStatus.Refunded,
                                    refundReason,
                                    RentRefundedAmount: rentRefunded,
                                    IsLatePaymentRefund: false);
                            }
                        }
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

        if (deposit.ScheduleAutoReleaseAfterReturn(clock.GetUtcNow()).IsSuccess)
            await dbContext.SaveChangesAsync(ct);
    }
}
