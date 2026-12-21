using System.Text.Json;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Redis;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Payments.Contracts;
using CarRental.Modules.Payments.Contracts.Dtos;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Contracts.Events;
using CarRental.Modules.Payments.Data;
using CarRental.Modules.Payments.Data.Repositories;
using CarRental.Modules.Payments.Entities;
using CarRental.Modules.Payments.Errors;
using CarRental.Modules.Payments.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CarRental.Modules.Payments.Services;

internal sealed class PaymentsApiService : IPaymentsApi
{
    private static readonly TimeSpan BookingLockTtl = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RefundLockTtl = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LockWaitTimeout = TimeSpan.FromSeconds(3);

    private readonly PaymentsDbContext _dbContext;
    private readonly IPaymentsRepository _repository;
    private readonly IBookingApi _bookingApi;
    private readonly IPaymentGateway _gateway;
    private readonly IEventOutbox _outbox;
    private readonly TimeProvider _clock;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly IDistributedLockProvider? _lockProvider;
    private readonly ILogger<PaymentsApiService> _logger;
    private readonly PaymentGatewayOptions _gatewayOptions;

    public PaymentsApiService(
        PaymentsDbContext dbContext,
        IPaymentsRepository repository,
        IBookingApi bookingApi,
        IPaymentGateway gateway,
        IEventOutbox outbox,
        TimeProvider clock,
        IHttpContextAccessor? httpContextAccessor = null,
        IDistributedLockProvider? lockProvider = null,
        ILogger<PaymentsApiService>? logger = null,
        IOptions<PaymentGatewayOptions>? gatewayOptions = null)
    {
        _dbContext = dbContext;
        _repository = repository;
        _bookingApi = bookingApi;
        _gateway = gateway;
        _outbox = outbox;
        _clock = clock;
        _httpContextAccessor = httpContextAccessor;
        _lockProvider = lockProvider;
        _logger = logger ?? NullLogger<PaymentsApiService>.Instance;
        _gatewayOptions = gatewayOptions?.Value ?? new PaymentGatewayOptions();
    }

    public async Task<Result<PaymentCheckoutDto>> CreateCheckoutAsync(
        Guid bookingId,
        decimal amount,
        decimal depositPortion,
        PaymentMethod method,
        string returnUrl,
        CancellationToken ct = default)
    {
        var totalMoneyResult = ToMoneyResult(amount, PaymentsErrors.InvalidAmount, allowZero: false);
        if (totalMoneyResult.IsFailure)
            return totalMoneyResult.Error;

        var depositMoneyResult = ToMoneyResult(depositPortion, PaymentsErrors.InvalidDepositPortion, allowZero: true);
        if (depositMoneyResult.IsFailure)
            return depositMoneyResult.Error;

        return await CreateCheckoutCoreAsync(
            bookingId,
            method,
            returnUrl,
            now => Payment.CreatePending(bookingId, totalMoneyResult.Value, depositMoneyResult.Value, now),
            maxExpiresAt: null,
            ct);
    }

    public async Task<Result<PaymentCheckoutDto>> InitiateCheckoutAsync(
        Guid customerId,
        InitiatePaymentRequest request,
        CancellationToken ct = default)
    {
        if (!TryParsePaymentMethod(request.Method, out var method))
            return PaymentsErrors.InvalidMethod;

        var detailsResult = await _bookingApi.GetRentalDetailsAsync(request.BookingId, ct);
        if (detailsResult.IsFailure)
            return detailsResult.Error;

        var details = detailsResult.Value;
        if (details.CustomerId != customerId)
            return PaymentsErrors.NotParticipant;

        if (!string.Equals(details.Status, "Confirmed", StringComparison.OrdinalIgnoreCase))
            return PaymentsErrors.BookingNotPayable;

        DateTimeOffset? maxExpiresAt = null;
        if (details.PaymentDeadline.HasValue)
        {
            var now = _clock.GetUtcNow();
            if (method == PaymentMethod.Stripe && details.PaymentDeadline.Value < now.AddMinutes(30))
                return PaymentsErrors.StripeDeadlineTooShort;

            var bufferMinutes = Math.Max(0, _gatewayOptions.CheckoutCutoffBufferMinutes);
            var checkoutCutoff = details.PaymentDeadline.Value.AddMinutes(-bufferMinutes);
            if (now >= checkoutCutoff)
                return PaymentsErrors.PaymentWindowClosingSoon;

            maxExpiresAt = checkoutCutoff;
        }

        var rentMoneyResult = ToMoneyResult(details.TotalRentAmount, PaymentsErrors.InvalidAmount, allowZero: true);
        if (rentMoneyResult.IsFailure)
            return rentMoneyResult.Error;

        var depositMoneyResult = ToMoneyResult(details.SecurityDepositAmount, PaymentsErrors.InvalidDepositPortion, allowZero: true);
        if (depositMoneyResult.IsFailure)
            return depositMoneyResult.Error;

        return await CreateCheckoutCoreAsync(
            details.BookingId,
            method,
            request.ReturnUrl,
            now => Payment.CreateFromBreakdown(details.BookingId, rentMoneyResult.Value, depositMoneyResult.Value, now),
            maxExpiresAt,
            ct);
    }

    public async Task<Result<PaymentDetailDto>> GetPaymentByIdAsync(
        Guid paymentId,
        Guid actorId,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        if (paymentId == Guid.Empty)
            return PaymentsErrors.PaymentNotFound;

        var payment = await _repository.GetPaymentByIdReadOnlyAsync(PaymentId.From(paymentId), ct);
        if (payment is null)
            return PaymentsErrors.PaymentNotFound;

        var authResult = await EnsureParticipantOrAdminAsync(payment.BookingId, actorId, isAdmin, ct);
        if (authResult.IsFailure)
            return authResult.Error;

        return MapPaymentDetail(payment);
    }

    public async Task<Result<BookingPaymentSummaryDto>> GetPaymentByBookingAsync(
        Guid bookingId,
        Guid actorId,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        if (bookingId == Guid.Empty)
            return PaymentsErrors.InvalidBooking;

        var authResult = await EnsureParticipantOrAdminAsync(bookingId, actorId, isAdmin, ct);
        if (authResult.IsFailure)
            return authResult.Error;

        var payment = await _repository.GetLatestPaymentByBookingIdAsync(bookingId, ct);
        var deposit = await _repository.GetDepositByBookingIdAsync(bookingId, ct);

        return new BookingPaymentSummaryDto(
            bookingId,
            payment is null ? null : MapPaymentDetail(payment),
            deposit is null ? null : MapDepositDetail(deposit, _clock.GetUtcNow()));
    }

    public async Task<Result<PaymentWebhookResponseDto>> HandleWebhookAsync(
        PaymentWebhookRequest request,
        CancellationToken ct = default)
    {
        if (request is null)
            return PaymentsErrors.WebhookInvalidOrder;

        if (!Guid.TryParse(request.OrderId, out var orderGuid) || orderGuid == Guid.Empty)
            return PaymentsErrors.WebhookInvalidOrder;

        if (string.IsNullOrWhiteSpace(request.TransactionId))
            return PaymentsErrors.InvalidTransactionId;

        var transactionId = request.TransactionId.Trim();
        var bookingId = await ResolveBookingIdForOrderAsync(orderGuid, ct);
        await using var bookingLock = await TryAcquireBookingLockAsync(bookingId, ct);
        if (_lockProvider is not null && bookingLock is null)
            return PaymentsErrors.ConcurrentOperation;

        _repository.ClearChangeTracker();

        var payment = await LookupPaymentByOrderGuidAsync(orderGuid, ct);
        if (payment is null)
            return PaymentsErrors.PaymentNotFound;

        if (!_gateway.VerifyWebhookSignature(payment.Method, request))
            return PaymentsErrors.InvalidSignature;

        if (await _repository.HasWebhookBeenProcessedAsync(transactionId, ct))
            return new PaymentWebhookResponseDto(true, "Webhook already processed.");

        var amountCheck = payment.EnsureMatchesAmount(request.Amount);
        if (amountCheck.IsFailure)
            return amountCheck.Error;

        var now = _clock.GetUtcNow();
        var payloadJson = JsonSerializer.Serialize(request);

        return string.Equals(request.ResponseCode?.Trim(), "00", StringComparison.Ordinal)
            ? await HandleWebhookSuccessAsync(payment, transactionId, payloadJson, now, ct, actualMethod: payment.Method)
            : await HandleWebhookFailureAsync(payment, transactionId, request.ResponseCode, payloadJson, now, ct);
    }

    public async Task<Result<PaymentWebhookResponseDto>> HandleGatewayWebhookAsync(
        GatewayWebhookRequest request,
        CancellationToken ct = default)
    {
        if (request is null)
            return PaymentsErrors.WebhookPayloadInvalid("Webhook request is required.");

        var parseResult = await _gateway.ParseAndVerifyWebhookAsync(
            new GatewayRawWebhook(
                request.Method,
                request.RawBody,
                request.Headers,
                request.QueryParameters),
            ct);

        if (parseResult.IsFailure)
            return parseResult.Error;

        var notification = parseResult.Value;
        if (notification.IsIgnored)
            return new PaymentWebhookResponseDto(true, notification.IgnoredReason ?? "Webhook event ignored.");

        if (notification.IsRefundCompleted)
            return await ReconcileCompletedRefundWebhookAsync(notification.TransactionId, ct);

        IDistributedLockHandle? preCaptureLock = null;
        try
        {
            if (Guid.TryParse(notification.OrderId, out var preOrderGuid) && preOrderGuid != Guid.Empty)
            {
                var bookingId = await ResolveBookingIdForOrderAsync(preOrderGuid, ct);
                preCaptureLock = await TryAcquireBookingLockAsync(bookingId, ct);
                if (_lockProvider is not null && preCaptureLock is null)
                    return PaymentsErrors.ConcurrentOperation;
            }

            if (!string.IsNullOrWhiteSpace(notification.OrderIdToCapture))
            {
                var prePayment = await TryResolvePaymentForPreCaptureAsync(
                    notification.OrderId,
                    notification.OrderIdToCapture,
                    ct);

                if (prePayment is null)
                {
                    _logger.LogWarning(
                        "Skipping PayPal order capture for unresolved Order {PayPalOrderId} (Notification.OrderId={OrderId}).",
                        notification.OrderIdToCapture,
                        notification.OrderId);
                    return PaymentsErrors.PaymentNotFound;
                }

                if (preCaptureLock is null)
                {
                    preCaptureLock = await TryAcquireBookingLockAsync(prePayment.BookingId, ct);
                    if (_lockProvider is not null && preCaptureLock is null)
                        return PaymentsErrors.ConcurrentOperation;

                    _repository.ClearChangeTracker();
                    prePayment = await _repository.GetPaymentByIdAsync(prePayment.Id, ct);
                    if (prePayment is null)
                        return PaymentsErrors.PaymentNotFound;
                }

                if (prePayment.Status == PaymentStatus.Success)
                    return new PaymentWebhookResponseDto(true, "Webhook already processed.");

                var preDetailsResult = await _bookingApi.GetRentalDetailsAsync(prePayment.BookingId, ct);
                if (preDetailsResult.IsFailure)
                    return preDetailsResult.Error;

                if (prePayment.Status != PaymentStatus.Pending
                    || !string.Equals(preDetailsResult.Value.Status, "Confirmed", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning(
                        "Skipping PayPal order capture for Order {PayPalOrderId} on Booking {BookingId} (Payment.Status={PaymentStatus}, Booking.Status={BookingStatus}).",
                        notification.OrderIdToCapture,
                        prePayment.BookingId,
                        prePayment.Status,
                        preDetailsResult.Value.Status);

                    return new PaymentWebhookResponseDto(
                        true,
                        "PayPal order capture skipped because booking or payment is no longer payable.");
                }

                var captureResult = await _gateway.CapturePayPalOrderAsync(notification.OrderIdToCapture, ct);
                if (captureResult.IsFailure)
                    return captureResult.Error;

                notification = captureResult.Value;
            }

            return await ProcessGatewayNotificationAsync(notification, lockAlreadyHeld: preCaptureLock is not null, ct);
        }
        finally
        {
            if (preCaptureLock is not null)
                await preCaptureLock.DisposeAsync();
        }
    }

    public async Task<Result<PaymentDetailDto>> CapturePayPalOrderAsync(
        string paypalOrderId,
        Guid actorId,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(paypalOrderId))
            return PaymentsErrors.InvalidPayPalOrderId;

        var trimmedOrderId = paypalOrderId.Trim();
        IDistributedLockHandle? bookingLock = null;
        try
        {
            var prePayment = await TryResolvePaymentForPreCaptureAsync(null, trimmedOrderId, ct);
            if (prePayment is null)
                return PaymentsErrors.PaymentNotFound;

            bookingLock = await TryAcquireBookingLockAsync(prePayment.BookingId, ct);
            if (_lockProvider is not null && bookingLock is null)
                return PaymentsErrors.ConcurrentOperation;

            _repository.ClearChangeTracker();
            prePayment = await _repository.GetPaymentByIdAsync(prePayment.Id, ct);
            if (prePayment is null)
                return PaymentsErrors.PaymentNotFound;

            var preAuthResult = await EnsureParticipantOrAdminAsync(prePayment.BookingId, actorId, isAdmin, ct);
            if (preAuthResult.IsFailure)
                return preAuthResult.Error;

            if (prePayment.Status == PaymentStatus.Success)
                return MapPaymentDetail(prePayment);

            var preDetailsResult = await _bookingApi.GetRentalDetailsAsync(prePayment.BookingId, ct);
            if (preDetailsResult.IsFailure)
                return preDetailsResult.Error;

            if (!string.Equals(preDetailsResult.Value.Status, "Confirmed", StringComparison.OrdinalIgnoreCase))
                return PaymentsErrors.BookingNotPayable;

            if (prePayment.Status != PaymentStatus.Pending)
                return PaymentsErrors.InvalidState("Pending", prePayment.Status);

            var captureResult = await _gateway.CapturePayPalOrderAsync(trimmedOrderId, ct);
            if (captureResult.IsFailure)
                return captureResult.Error;

            var notification = captureResult.Value;
            if (string.IsNullOrWhiteSpace(notification.TransactionId))
                return PaymentsErrors.InvalidTransactionId;

            if (!Guid.TryParse(notification.OrderId, out var orderGuid) || orderGuid == Guid.Empty)
                return PaymentsErrors.WebhookInvalidOrder;

            if (bookingLock is null)
            {
                var bookingId = await ResolveBookingIdForOrderAsync(orderGuid, ct);
                bookingLock = await TryAcquireBookingLockAsync(bookingId, ct);
                if (_lockProvider is not null && bookingLock is null)
                    return PaymentsErrors.ConcurrentOperation;
            }

            var payment = await LookupPaymentByOrderGuidAsync(orderGuid, ct);

            if (payment is null)
                return PaymentsErrors.PaymentNotFound;

            var authResult = await EnsureParticipantOrAdminAsync(payment.BookingId, actorId, isAdmin, ct);
            if (authResult.IsFailure)
                return authResult.Error;

            var transactionId = notification.TransactionId.Trim();
            if (await _repository.HasWebhookBeenProcessedAsync(transactionId, ct)
                || payment.Status == PaymentStatus.Success)
            {
                return MapPaymentDetail(payment);
            }

            if (!IsNotificationAmountValid(payment, notification))
            {
                return PaymentsErrors.AmountMismatch;
            }

            var now = _clock.GetUtcNow();
            var processResult = notification.IsSuccess
                ? await HandleWebhookSuccessAsync(
                    payment,
                    transactionId,
                    notification.RawPayloadJson,
                    now,
                    ct,
                    actualMethod: notification.Method,
                    gatewayPayDate: notification.GatewayPayDate,
                    gatewayCurrency: notification.Currency,
                    gatewayAmount: notification.Amount)
                : await HandleWebhookFailureAsync(payment, transactionId, notification.ResponseCode, notification.RawPayloadJson, now, ct);

            if (processResult.IsFailure)
                return processResult.Error;

            return MapPaymentDetail(payment);
        }
        finally
        {
            if (bookingLock is not null)
                await bookingLock.DisposeAsync();
        }
    }

    public async Task<Result<PaymentRefundDto>> RefundPaymentAsync(
        Guid paymentId,
        Guid actorId,
        bool isAdmin,
        decimal amount,
        string reason,
        CancellationToken ct = default)
    {
        await using var refundLock = await TryAcquireRefundLockAsync(paymentId, ct);
        if (_lockProvider is not null && refundLock is null)
            return PaymentsErrors.ConcurrentOperation;

        _repository.ClearChangeTracker();

        var paymentResult = await GetPaymentOrFailAsync(paymentId, ct);
        if (paymentResult.IsFailure)
            return paymentResult.Error;

        var payment = paymentResult.Value;
        var authResult = await EnsureDepositOwnerOrAdminAsync(payment.BookingId, actorId, isAdmin, ct);
        if (authResult.IsFailure)
            return authResult.Error;

        var refundMoneyResult = ToMoneyResult(amount, PaymentsErrors.InvalidRefundAmount, allowZero: false, payment.Amount.Currency);
        if (refundMoneyResult.IsFailure)
            return refundMoneyResult.Error;

        var trimmedReason = reason?.Trim() ?? string.Empty;
        var pendingRefunds = await _repository.GetPendingRefundsForPaymentAsync(payment.Id.Value, ct) ?? [];
        var deposit = await _repository.GetDepositByBookingIdAsync(payment.BookingId, ct);
        var depositIsActive = deposit is { Status: DepositStatus.Held };
        var reservedPending = depositIsActive
            ? pendingRefunds.Sum(r => r.RentRefundedPortion.Amount)
            : pendingRefunds.Sum(r => r.Amount.Amount);
        var maxCap = depositIsActive
            ? payment.RemainingRentRefundableAmount.Amount
            : payment.RemainingRefundableAmount.Amount;

        var validation = payment.ValidateRefund(refundMoneyResult.Value, trimmedReason, maxCap, reservedPending);
        if (validation.IsFailure)
            return validation.Error;

        var priorRefunded = payment.RefundedAmount;
        var rentRefunded = payment.CalculateManualRentRefundPortion(refundMoneyResult.Value, priorRefunded);
        var idempotencyKey = $"manual-refund-{payment.Id.Value:N}-{priorRefunded.Amount}-{refundMoneyResult.Value.Amount}";

        var gatewayResult = await _gateway.RefundAsync(
            new GatewayRefundRequest(
                payment.Id.Value,
                payment.Method,
                payment.GatewayTransactionId!,
                refundMoneyResult.Value.Amount,
                payment.Amount.Amount,
                payment.Amount.Currency,
                trimmedReason,
                payment.CompletedAt,
                IdempotencyKey: idempotencyKey,
                GatewayPayDate: payment.GatewayPayDate,
                GatewayCurrency: payment.GatewayCurrency,
                GatewayAmount: payment.GatewayAmount,
                ExchangeRateSnapshot: payment.ExchangeRateSnapshot),
            ct);

        if (gatewayResult.IsFailure)
            return gatewayResult.Error;

        if (gatewayResult.Value.Status == GatewayRefundStatus.Pending)
        {
            var pendingRefund = new PendingRefund(
                Guid.CreateVersion7(),
                payment.Id.Value,
                payment.BookingId,
                payment.Method,
                refundMoneyResult.Value,
                rentRefunded,
                isDepositRefund: false,
                idempotencyKey,
                gatewayResult.Value.RefundTransactionId,
                trimmedReason,
                _clock.GetUtcNow());
            _repository.AddPendingRefund(pendingRefund);
            try
            {
                await _dbContext.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                _repository.ClearChangeTracker();
                return PaymentsErrors.ConcurrentOperation;
            }

            return PaymentsErrors.GatewayRequestFailed(
                payment.Method.ToString(),
                $"Refund {gatewayResult.Value.RefundTransactionId} is pending at the payment provider. It has been recorded and will be reconciled automatically.");
        }

        var refundResult = payment.Refund(
            refundMoneyResult.Value,
            gatewayResult.Value.RefundTransactionId,
            trimmedReason,
            gatewayResult.Value.ProcessedAt,
            isDepositRefund: false);

        if (refundResult.IsFailure)
            return refundResult.Error;

        var paymentRefundedEvent = new PaymentRefunded(
            Guid.CreateVersion7(),
            gatewayResult.Value.ProcessedAt,
            payment.BookingId,
            payment.Id.Value,
            refundMoneyResult.Value,
            payment.Status == PaymentStatus.Refunded,
            trimmedReason,
            RentRefundedAmount: rentRefunded,
            IsLatePaymentRefund: false);

        try
        {
            await _outbox.SaveChangesAndPublishAsync(_dbContext, paymentRefundedEvent, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            _repository.ClearChangeTracker();
            return PaymentsErrors.ConcurrentOperation;
        }

        var totalRefunded = payment.RefundedAmount.Amount;
        return new PaymentRefundDto(
            payment.Id.Value,
            payment.BookingId,
            payment.Status.ToString(),
            payment.Amount.Amount,
            totalRefunded,
            payment.RemainingRefundableAmount.Amount,
            payment.RefundTransactionId!,
            payment.RefundReason!,
            payment.RefundedAt!.Value);
    }

    public Task<Result<DepositActionDto>> ReleaseDepositByIdAsync(
        Guid depositId,
        Guid actorId,
        bool isAdmin = false,
        string? note = null,
        CancellationToken ct = default) =>
        ExecuteDepositSettlementByIdAsync(
            depositId,
            actorId,
            isAdmin,
            requireAuth: true,
            (deposit, now) => deposit.Release(now, note),
            string.IsNullOrWhiteSpace(note) ? "Security deposit released" : note.Trim(),
            ct);

    public async Task<Result<DepositActionDto>> DeductDepositByIdAsync(
        Guid depositId,
        Guid actorId,
        bool isAdmin = false,
        decimal deductAmount = 0m,
        string reason = "",
        CancellationToken ct = default)
    {
        var initialResult = await GetDepositByIdOrFailAsync(depositId, ct);
        if (initialResult.IsFailure)
            return initialResult.Error;

        var depositCurrency = initialResult.Value.Amount.Currency;
        var deductMoneyResult = ToMoneyResult(deductAmount, PaymentsErrors.InvalidDeductAmount, allowZero: false, depositCurrency);
        if (deductMoneyResult.IsFailure)
            return deductMoneyResult.Error;

        return await ExecuteDepositSettlementByIdAsync(
            depositId,
            actorId,
            isAdmin,
            requireAuth: true,
            (deposit, now) => deposit.Deduct(deductMoneyResult.Value, now, reason),
            string.IsNullOrWhiteSpace(reason) ? "Security deposit balance refunded after deduction" : reason.Trim(),
            ct);
    }

    public async Task<Result> DeductDepositForBookingAsync(
        Guid bookingId,
        decimal amount,
        string reason,
        CancellationToken ct = default)
    {
        if (bookingId == Guid.Empty || amount <= 0m)
            return Result.Success();

        await using var bookingLock = await TryAcquireBookingLockAsync(bookingId, ct);
        if (_lockProvider is not null && bookingLock is null)
            return PaymentsErrors.ConcurrentOperation;

        _repository.ClearChangeTracker();

        var deposit = await _repository.GetDepositByBookingIdAsync(bookingId, ct);
        if (deposit is null)
            return Result.Success();

        var deductMoneyResult = ToMoneyResult(amount, PaymentsErrors.InvalidDeductAmount, allowZero: false, deposit.Amount.Currency);
        if (deductMoneyResult.IsFailure)
            return deductMoneyResult.Error;

        // Keep deposit Held so the 48h post-return dispute window and auto-release still run.
        var deductResult = deposit.ApplyPendingDeduction(deductMoneyResult.Value, reason);
        if (deductResult.IsFailure)
            return deductResult;

        try
        {
            await _dbContext.SaveChangesAsync(ct);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            _repository.ClearChangeTracker();
            return PaymentsErrors.ConcurrentOperation;
        }
    }

    public async Task<Result> FreezeDepositAsync(Guid bookingId, CancellationToken ct = default)
    {
        if (bookingId == Guid.Empty)
            return PaymentsErrors.DepositNotFound;

        await using var bookingLock = await TryAcquireBookingLockAsync(bookingId, ct);
        if (_lockProvider is not null && bookingLock is null)
            return PaymentsErrors.ConcurrentOperation;

        _repository.ClearChangeTracker();

        var depositResult = await GetDepositByBookingOrFailAsync(bookingId, ct);
        if (depositResult.IsFailure)
            return depositResult.Error;

        var freezeResult = depositResult.Value.Freeze();
        if (freezeResult.IsFailure)
            return freezeResult;

        try
        {
            await _dbContext.SaveChangesAsync(ct);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            _repository.ClearChangeTracker();
            return PaymentsErrors.ConcurrentOperation;
        }
    }

    public async Task<Result> SettleDepositAsync(Guid bookingId, int depositToCustomerPercent, CancellationToken ct = default)
    {
        var result = await ExecuteDepositSettlementByBookingAsync(
            bookingId,
            (deposit, now) => deposit.SettleByRuling(depositToCustomerPercent, now),
            $"Security deposit settled by dispute ruling ({depositToCustomerPercent}% to customer)",
            ct);
        return result.IsSuccess ? Result.Success() : result.Error;
    }

    public async Task<Result> ReleaseDepositAsync(Guid bookingId, CancellationToken ct = default)
    {
        var result = await ExecuteDepositSettlementByBookingAsync(
            bookingId,
            (deposit, now) => deposit.Release(now),
            "Security deposit released",
            ct);
        return result.IsSuccess ? Result.Success() : result.Error;
    }

    internal async Task<Result<DepositActionDto>> AutoReleaseDepositAsync(Guid depositId, CancellationToken ct = default) =>
        await ExecuteDepositSettlementByIdAsync(
            depositId,
            actorId: Guid.Empty,
            isAdmin: true,
            requireAuth: false,
            (deposit, now) => deposit.AutoRelease(now),
            "Auto-released after 48-hour post-return window",
            ct);

    private async Task<Result<DepositActionDto>> ExecuteDepositSettlementByBookingAsync(
        Guid bookingId,
        Func<Deposit, DateTimeOffset, Result> mutateDeposit,
        string refundReason,
        CancellationToken ct)
    {
        if (bookingId == Guid.Empty)
            return PaymentsErrors.DepositNotFound;

        await using var bookingLock = await TryAcquireBookingLockAsync(bookingId, ct);
        if (_lockProvider is not null && bookingLock is null)
            return PaymentsErrors.ConcurrentOperation;

        _repository.ClearChangeTracker();

        var deposit = await _repository.GetDepositByBookingIdAsync(bookingId, ct);
        if (deposit is null)
            return PaymentsErrors.DepositNotFound;

        return await SettleDepositCoreAsync(deposit, actorId: Guid.Empty, isAdmin: true, requireAuth: false, mutateDeposit, refundReason, ct);
    }

    private async Task<Result<DepositActionDto>> ExecuteDepositSettlementByIdAsync(
        Guid depositId,
        Guid actorId,
        bool isAdmin,
        bool requireAuth,
        Func<Deposit, DateTimeOffset, Result> mutateDeposit,
        string refundReason,
        CancellationToken ct)
    {
        var lookup = await _repository.GetDepositByIdAsync(DepositId.From(depositId), ct);
        if (lookup is null)
            return PaymentsErrors.DepositNotFound;

        var bookingId = lookup.BookingId;
        await using var bookingLock = await TryAcquireBookingLockAsync(bookingId, ct);
        if (_lockProvider is not null && bookingLock is null)
            return PaymentsErrors.ConcurrentOperation;

        _repository.ClearChangeTracker();

        var deposit = await _repository.GetDepositByIdAsync(DepositId.From(depositId), ct);
        if (deposit is null)
            return PaymentsErrors.DepositNotFound;

        return await SettleDepositCoreAsync(deposit, actorId, isAdmin, requireAuth, mutateDeposit, refundReason, ct);
    }

    private async Task<Result<DepositActionDto>> SettleDepositCoreAsync(
        Deposit deposit,
        Guid actorId,
        bool isAdmin,
        bool requireAuth,
        Func<Deposit, DateTimeOffset, Result> mutateDeposit,
        string refundReason,
        CancellationToken ct)
    {
        if (requireAuth)
        {
            var authResult = await EnsureDepositOwnerOrAdminAsync(deposit.BookingId, actorId, isAdmin, ct);
            if (authResult.IsFailure)
                return authResult.Error;
        }

        var now = _clock.GetUtcNow();
        var mutation = mutateDeposit(deposit, now);
        if (mutation.IsFailure)
            return mutation.Error;

        var refundToCustomer = deposit.GetRefundedAmount();
        var payment = refundToCustomer.Amount > 0
            ? await _repository.GetLatestPaymentByBookingIdAsync(deposit.BookingId, ct)
            : null;

        PaymentRefunded? refundedEvent = null;
        IDistributedLockHandle? refundLock = null;
        try
        {
            if (refundToCustomer.Amount > 0 && payment is not null && payment.CanBeRefunded)
            {
                refundLock = await TryAcquireRefundLockAsync(payment.Id.Value, ct);
                if (_lockProvider is not null && refundLock is null)
                {
                    _repository.ClearChangeTracker();
                    return PaymentsErrors.ConcurrentOperation;
                }

                var pendingRefunds = await _repository.GetPendingRefundsForPaymentAsync(payment.Id.Value, ct) ?? [];
                var pendingDepositSum = pendingRefunds.Where(r => r.IsDepositRefund).Sum(r => r.Amount.Amount);
                var maxDepositRefund = Math.Min(
                    refundToCustomer.Amount,
                    Math.Min(payment.RemainingDepositRefundableAmount.Amount, payment.RemainingRefundableAmount.Amount));
                var actualRefundAmount = Math.Max(0L, maxDepositRefund - pendingDepositSum);

                if (actualRefundAmount > 0)
                {
                    var refundMoney = Money.Of(actualRefundAmount, payment.Amount.Currency);
                    var normalizedReason = refundReason.Length > 500 ? refundReason[..500] : refundReason;
                    var idempotencyKey = $"deposit-refund-{deposit.Id.Value:N}";

                    var gatewayResult = await _gateway.RefundAsync(
                        new GatewayRefundRequest(
                            payment.Id.Value,
                            payment.Method,
                            payment.GatewayTransactionId!,
                            actualRefundAmount,
                            payment.Amount.Amount,
                            payment.Amount.Currency,
                            normalizedReason,
                            payment.CompletedAt,
                            IdempotencyKey: idempotencyKey,
                            GatewayPayDate: payment.GatewayPayDate,
                            GatewayCurrency: payment.GatewayCurrency,
                            GatewayAmount: payment.GatewayAmount,
                            ExchangeRateSnapshot: payment.ExchangeRateSnapshot),
                        ct);

                    if (gatewayResult.IsFailure)
                    {
                        _repository.ClearChangeTracker();
                        return gatewayResult.Error;
                    }

                    if (gatewayResult.Value.Status == GatewayRefundStatus.Pending)
                    {
                        _repository.AddPendingRefund(new PendingRefund(
                            Guid.CreateVersion7(),
                            payment.Id.Value,
                            payment.BookingId,
                            payment.Method,
                            refundMoney,
                            Money.Zero(payment.Amount.Currency),
                            isDepositRefund: true,
                            idempotencyKey,
                            gatewayResult.Value.RefundTransactionId,
                            normalizedReason,
                            now));
                    }
                    else
                    {
                        var applyRefund = payment.Refund(
                            refundMoney,
                            gatewayResult.Value.RefundTransactionId,
                            normalizedReason,
                            gatewayResult.Value.ProcessedAt,
                            isDepositRefund: true);

                        if (applyRefund.IsFailure)
                        {
                            _repository.ClearChangeTracker();
                            return applyRefund.Error;
                        }

                        refundedEvent = new PaymentRefunded(
                            Guid.CreateVersion7(),
                            gatewayResult.Value.ProcessedAt,
                            payment.BookingId,
                            payment.Id.Value,
                            refundMoney,
                            payment.Status == PaymentStatus.Refunded,
                            normalizedReason,
                            RentRefundedAmount: Money.Zero(payment.Amount.Currency),
                            IsLatePaymentRefund: false);
                    }
                }
            }

            if (refundedEvent is not null)
            {
                await _outbox.SaveChangesAndPublishAsync(_dbContext, refundedEvent, ct);
            }
            else
            {
                await _dbContext.SaveChangesAsync(ct);
            }

            return MapDepositAction(deposit, now);
        }
        catch (DbUpdateConcurrencyException)
        {
            _repository.ClearChangeTracker();
            return PaymentsErrors.ConcurrentOperation;
        }
        finally
        {
            if (refundLock is not null)
                await refundLock.DisposeAsync();
        }
    }

    public async Task<Result<DepositDetailsDto>> GetDepositAsync(Guid bookingId, CancellationToken ct = default)
    {
        var depositResult = await GetDepositByBookingOrFailAsync(bookingId, ct);
        if (depositResult.IsFailure)
            return depositResult.Error;

        var deposit = depositResult.Value;
        return new DepositDetailsDto(
            deposit.Id.Value,
            deposit.BookingId,
            deposit.Amount.Amount,
            deposit.Status,
            deposit.DeductedAmount.Amount,
            deposit.IsFrozen,
            deposit.ReleaseAfter,
            deposit.SettledAt,
            deposit.Notes);
    }

    private async Task<Result<PaymentWebhookResponseDto>> ProcessGatewayNotificationAsync(
        GatewayWebhookNotification notification,
        bool lockAlreadyHeld,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(notification.TransactionId))
            return PaymentsErrors.InvalidTransactionId;

        var transactionId = notification.TransactionId.Trim();
        if (!Guid.TryParse(notification.OrderId, out var orderGuid) || orderGuid == Guid.Empty)
            return PaymentsErrors.WebhookInvalidOrder;

        IDistributedLockHandle? bookingLock = null;
        try
        {
            if (!lockAlreadyHeld)
            {
                var bookingId = await ResolveBookingIdForOrderAsync(orderGuid, ct);
                bookingLock = await TryAcquireBookingLockAsync(bookingId, ct);
                if (_lockProvider is not null && bookingLock is null)
                    return PaymentsErrors.ConcurrentOperation;

                _repository.ClearChangeTracker();
            }

            if (await _repository.HasWebhookBeenProcessedAsync(transactionId, ct))
                return new PaymentWebhookResponseDto(true, "Webhook already processed.");

            var payment = await LookupPaymentByOrderGuidAsync(orderGuid, ct);

            if (payment is null)
                return PaymentsErrors.PaymentNotFound;

            if (!IsNotificationAmountValid(payment, notification))
            {
                return PaymentsErrors.AmountMismatch;
            }

            var now = _clock.GetUtcNow();
            return notification.IsSuccess
                ? await HandleWebhookSuccessAsync(
                    payment,
                    transactionId,
                    notification.RawPayloadJson,
                    now,
                    ct,
                    actualMethod: notification.Method,
                    gatewayPayDate: notification.GatewayPayDate,
                    gatewayCurrency: notification.Currency,
                    gatewayAmount: notification.Amount)
                : await HandleWebhookFailureAsync(payment, transactionId, notification.ResponseCode, notification.RawPayloadJson, now, ct);
        }
        finally
        {
            if (bookingLock is not null)
                await bookingLock.DisposeAsync();
        }
    }

    private async Task<Result<PaymentCheckoutDto>> CreateCheckoutCoreAsync(
        Guid bookingId,
        PaymentMethod method,
        string returnUrl,
        Func<DateTimeOffset, Result<Payment>> createPayment,
        DateTimeOffset? maxExpiresAt,
        CancellationToken ct)
    {
        if (!IsValidReturnUrl(returnUrl))
            return PaymentsErrors.InvalidReturnUrl;

        var now = _clock.GetUtcNow();
        if (maxExpiresAt.HasValue && now >= maxExpiresAt.Value)
            return PaymentsErrors.PaymentWindowClosingSoon;

        await using var bookingLock = await TryAcquireBookingLockAsync(bookingId, ct);
        if (_lockProvider is not null && bookingLock is null)
            return PaymentsErrors.ConcurrentOperation;

        _repository.ClearChangeTracker();

        var paymentResult = await GetOrCreatePendingPaymentCoreAsync(
            bookingId,
            method,
            now,
            createPayment,
            ct);
        if (paymentResult.IsFailure)
            return paymentResult.Error;

        var payment = paymentResult.Value;
        var clientIp = ExtractClientIp(_httpContextAccessor?.HttpContext);

        var sessionResult = await _gateway.CreateCheckoutSessionAsync(
            new GatewayCheckoutRequest(
                payment.Id.Value,
                payment.BookingId,
                payment.Amount.Amount,
                payment.Amount.Currency,
                payment.Method,
                returnUrl.Trim(),
                now,
                clientIp,
                maxExpiresAt),
            ct);
        if (sessionResult.IsFailure)
            return sessionResult.Error;

        var session = sessionResult.Value;
        var trimmedReferenceId = string.IsNullOrWhiteSpace(session.GatewayReferenceId)
            ? null
            : session.GatewayReferenceId.Trim();
        var needsSave = false;

        if (!string.Equals(payment.GatewayReferenceId, trimmedReferenceId, StringComparison.Ordinal))
        {
            payment.SetGatewayReferenceId(trimmedReferenceId);
            needsSave = true;
        }

        if (!string.IsNullOrWhiteSpace(session.GatewayCurrency) && session.GatewayAmount.HasValue)
        {
            payment.SetGatewayQuoteSnapshot(session.GatewayCurrency, session.GatewayAmount, session.ExchangeRateSnapshot);
            needsSave = true;
        }

        if (!string.IsNullOrWhiteSpace(trimmedReferenceId))
        {
            _repository.AddPaymentAttempt(new PaymentAttempt(
                Guid.CreateVersion7(),
                payment.Id.Value,
                payment.Method,
                trimmedReferenceId,
                session.GatewayCurrency,
                session.GatewayAmount,
                session.ExchangeRateSnapshot,
                now));
            needsSave = true;
        }

        if (needsSave)
        {
            try
            {
                await _dbContext.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                _repository.ClearChangeTracker();
                return PaymentsErrors.ConcurrentOperation;
            }
        }

        return new PaymentCheckoutDto(
            payment.Id.Value,
            payment.BookingId,
            payment.Amount.Amount,
            payment.Method,
            session.PaymentUrl,
            session.QrCodeUrl,
            session.ExpiresAt);
    }

    private async Task<Result<Payment>> GetOrCreatePendingPaymentCoreAsync(
        Guid bookingId,
        PaymentMethod method,
        DateTimeOffset now,
        Func<DateTimeOffset, Result<Payment>> createPayment,
        CancellationToken ct)
    {
        var existing = await _repository.GetPendingPaymentByBookingIdAsync(bookingId, ct);
        if (existing is not null)
        {
            if (existing.Method == method)
                return existing;

            var updateMethodResult = existing.SetPaymentMethod(method);
            if (updateMethodResult.IsFailure)
                return updateMethodResult.Error;

            try
            {
                await _dbContext.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                _repository.ClearChangeTracker();
                return PaymentsErrors.ConcurrentOperation;
            }

            return existing;
        }

        var createResult = createPayment(now);
        if (createResult.IsFailure)
            return createResult.Error;

        var payment = createResult.Value;
        var setMethodResult = payment.SetPaymentMethod(method);
        if (setMethodResult.IsFailure)
            return setMethodResult.Error;

        _repository.AddPayment(payment);
        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            _repository.ClearChangeTracker();
            return PaymentsErrors.ConcurrentOperation;
        }

        return payment;
    }

    private async Task<Result<PaymentWebhookResponseDto>> HandleWebhookSuccessAsync(
        Payment payment,
        string transactionId,
        string payloadJson,
        DateTimeOffset now,
        CancellationToken ct,
        PaymentMethod? actualMethod = null,
        string? gatewayPayDate = null,
        string? gatewayCurrency = null,
        decimal? gatewayAmount = null)
    {
        if (await _repository.HasWebhookBeenProcessedAsync(transactionId, ct))
            return new PaymentWebhookResponseDto(true, "Webhook already processed.");

        var effectiveMethod = actualMethod ?? payment.Method;
        var detailsResult = await _bookingApi.GetRentalDetailsAsync(payment.BookingId, ct);
        if (detailsResult.IsFailure)
            return detailsResult.Error;

        var details = detailsResult.Value;
        var isAlreadyPaidByThisPayment = payment.Status == PaymentStatus.Pending
            && string.Equals(details.Status, "Paid", StringComparison.OrdinalIgnoreCase)
            && details.PaidPaymentId.HasValue
            && details.PaidPaymentId.Value == payment.Id.Value;

        if (!isAlreadyPaidByThisPayment
            && (payment.Status != PaymentStatus.Pending
                || !string.Equals(details.Status, "Confirmed", StringComparison.OrdinalIgnoreCase)))
        {
            if (payment.Status == PaymentStatus.Success
                && string.Equals(payment.GatewayTransactionId, transactionId, StringComparison.Ordinal))
            {
                return new PaymentWebhookResponseDto(true, "Webhook already processed.");
            }

            var lateReason =
                $"Payment arrived after booking payment window closed (Booking.Status={details.Status}, Payment.Status={payment.Status}).";
            return await RecordLatePaymentForRefundAsync(
                payment,
                details.CustomerId,
                transactionId,
                payloadJson,
                lateReason,
                now,
                ct,
                effectiveMethod,
                gatewayPayDate,
                gatewayCurrency,
                gatewayAmount);
        }

        if (!isAlreadyPaidByThisPayment)
        {
            var markPaidResult = await _bookingApi.MarkPaidAsync(payment.BookingId, payment.Id.Value, now, ct);
            if (markPaidResult.IsFailure)
            {
                if (markPaidResult.Error.Code is "booking.invalid_state"
                    or "booking.terminal_state"
                    or "availability.hold_not_found_or_expired")
                {
                    var boundaryReason =
                        $"Payment arrived as booking expired ({markPaidResult.Error.Code}: {markPaidResult.Error.Message}).";
                    return await RecordLatePaymentForRefundAsync(
                        payment,
                        details.CustomerId,
                        transactionId,
                        payloadJson,
                        boundaryReason,
                        now,
                        ct,
                        effectiveMethod,
                        gatewayPayDate,
                        gatewayCurrency,
                        gatewayAmount);
                }

                return markPaidResult.Error;
            }
        }

        if (payment.Method != effectiveMethod)
        {
            var alignMethodResult = payment.SetPaymentMethod(effectiveMethod);
            if (alignMethodResult.IsFailure)
                return alignMethodResult.Error;
        }

        var markResult = payment.MarkSuccess(transactionId, now, gatewayPayDate);
        if (markResult.IsFailure)
            return markResult.Error;

        var depositHoldResult = await EnsureDepositHeldAsync(payment, now, ct);
        if (depositHoldResult.IsFailure)
            return depositHoldResult.Error;

        _repository.AddWebhookInbox(new WebhookInbox(transactionId, now, payloadJson));
        await _outbox.SaveChangesAndPublishAsync(
            _dbContext,
            new PaymentSucceeded(
                Guid.CreateVersion7(),
                now,
                payment.BookingId,
                payment.Id.Value,
                payment.Amount,
                rentAmount: payment.RentPortion,
                depositAmount: payment.DepositPortion),
            ct);

        return new PaymentWebhookResponseDto(true, "Payment processed successfully.");
    }

    private async Task<Result<PaymentWebhookResponseDto>> RecordLatePaymentForRefundAsync(
        Payment payment,
        Guid customerId,
        string transactionId,
        string payloadJson,
        string reason,
        DateTimeOffset now,
        CancellationToken ct,
        PaymentMethod? actualMethod = null,
        string? gatewayPayDate = null,
        string? gatewayCurrency = null,
        decimal? gatewayAmount = null)
    {
        var effectiveMethod = actualMethod ?? payment.Method;
        var effectiveGatewayCurrency = !string.IsNullOrWhiteSpace(gatewayCurrency)
            ? gatewayCurrency
            : payment.GatewayCurrency;
        var effectiveGatewayAmount = gatewayAmount is > 0m
            ? gatewayAmount
            : payment.GatewayAmount;
        var effectiveExchangeRate = payment.ExchangeRateSnapshot;

        var existing = await _repository.GetLatePaymentRefundByTransactionIdAsync(transactionId, ct);
        if (existing is null)
        {
            var latePayment = LatePaymentRefund.Record(
                payment.BookingId,
                payment.Id.Value,
                customerId,
                effectiveMethod,
                transactionId,
                payment.Amount,
                originalPaymentCompletedAt: now,
                recordedAt: now,
                reason: reason,
                gatewayPayDate: gatewayPayDate,
                gatewayCurrency: effectiveGatewayCurrency,
                gatewayAmount: effectiveGatewayAmount,
                exchangeRateSnapshot: effectiveExchangeRate);

            _repository.AddLatePaymentRefund(latePayment);
        }

        if (!await _repository.HasWebhookBeenProcessedAsync(transactionId, ct))
        {
            _repository.AddWebhookInbox(new WebhookInbox(transactionId, now, payloadJson));
        }

        if (existing is null)
        {
            await _outbox.SaveChangesAndPublishAsync(
                _dbContext,
                new LatePaymentReceivedForExpiredBooking(
                    Guid.CreateVersion7(),
                    now,
                    payment.BookingId,
                    payment.Id.Value,
                    customerId,
                    payment.Amount,
                    effectiveMethod,
                    transactionId,
                    reason),
                ct);
        }
        else
        {
            await _dbContext.SaveChangesAsync(ct);
        }

        _logger.LogWarning(
            "Recorded late payment {TransactionId} ({Amount} {Currency}, Method={Method}) for Booking {BookingId} / Payment {PaymentId} for scheduled refund. Reason: {Reason}",
            transactionId,
            payment.Amount.Amount,
            payment.Amount.Currency,
            effectiveMethod,
            payment.BookingId,
            payment.Id.Value,
            reason);

        return new PaymentWebhookResponseDto(true, "Late payment recorded for automatic refund.");
    }

    private bool IsNotificationAmountValid(Payment payment, GatewayWebhookNotification notification)
    {
        if (!string.IsNullOrWhiteSpace(payment.GatewayCurrency)
            && payment.GatewayAmount.HasValue
            && string.Equals(notification.Currency, payment.GatewayCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return notification.Amount == payment.GatewayAmount.Value;
        }

        return _gateway.IsWebhookAmountValid(
            notification.Method,
            payment.Amount.Amount,
            payment.Amount.Currency,
            notification.Amount,
            notification.Currency);
    }

    private async Task<Result<PaymentWebhookResponseDto>> HandleWebhookFailureAsync(
        Payment payment,
        string transactionId,
        string? responseCode,
        string payloadJson,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var failureReason = $"Gateway error code: {responseCode}";
        var markFailedResult = payment.MarkFailed(transactionId, failureReason, now);
        if (markFailedResult.IsFailure)
            return markFailedResult.Error;

        _repository.AddWebhookInbox(new WebhookInbox(transactionId, now, payloadJson));
        await _outbox.SaveChangesAndPublishAsync(
            _dbContext,
            new PaymentFailed(Guid.CreateVersion7(), now, payment.BookingId, payment.Id.Value, failureReason),
            ct);

        return new PaymentWebhookResponseDto(true, "Payment failure recorded.");
    }

    private async Task<Result> EnsureDepositHeldAsync(Payment payment, DateTimeOffset now, CancellationToken ct)
    {
        if (!payment.HasDeposit)
            return Result.Success();

        var existingDeposit = await _repository.GetDepositByBookingIdAsync(payment.BookingId, ct);
        if (existingDeposit is not null)
            return Result.Success();

        var holdResult = Deposit.Hold(payment.BookingId, payment.DepositPortion, now);
        if (holdResult.IsFailure)
            return holdResult.Error;

        _repository.AddDeposit(holdResult.Value);
        return Result.Success();
    }

    private async Task<Result<Payment>> GetPaymentOrFailAsync(Guid paymentId, CancellationToken ct)
    {
        if (paymentId == Guid.Empty)
            return PaymentsErrors.PaymentNotFound;

        var payment = await _repository.GetPaymentByIdAsync(PaymentId.From(paymentId), ct);
        return payment is not null ? payment : PaymentsErrors.PaymentNotFound;
    }

    private async Task<Result<Deposit>> GetDepositByIdOrFailAsync(Guid depositId, CancellationToken ct)
    {
        if (depositId == Guid.Empty)
            return PaymentsErrors.DepositNotFound;

        var deposit = await _repository.GetDepositByIdAsync(DepositId.From(depositId), ct);
        return deposit is not null ? deposit : PaymentsErrors.DepositNotFound;
    }

    private async Task<Result<Deposit>> GetDepositByBookingOrFailAsync(Guid bookingId, CancellationToken ct)
    {
        if (bookingId == Guid.Empty)
            return PaymentsErrors.InvalidBooking;

        var deposit = await _repository.GetDepositByBookingIdAsync(bookingId, ct);
        return deposit is not null ? deposit : PaymentsErrors.DepositNotFound;
    }

    private async Task<Result> EnsureParticipantOrAdminAsync(
        Guid bookingId,
        Guid actorId,
        bool isAdmin,
        CancellationToken ct)
    {
        if (isAdmin || await _bookingApi.IsParticipantAsync(bookingId, actorId, ct))
            return Result.Success();

        return PaymentsErrors.NotParticipant;
    }

    private async Task<Result> EnsureDepositOwnerOrAdminAsync(
        Guid bookingId,
        Guid actorId,
        bool isAdmin,
        CancellationToken ct)
    {
        if (isAdmin)
            return Result.Success();

        var detailsResult = await _bookingApi.GetRentalDetailsAsync(bookingId, ct);
        if (detailsResult.IsFailure)
            return detailsResult.Error;

        return detailsResult.Value.OwnerId == actorId
            ? Result.Success()
            : PaymentsErrors.NotOwner;
    }

    private static string? ExtractClientIp(HttpContext? httpContext) =>
        httpContext?.Connection.RemoteIpAddress?.ToString();

    private static Result<Money> ToMoneyResult(
        decimal amount,
        Error invalidError,
        bool allowZero,
        string currency = Money.DefaultCurrency)
    {
        var rounded = (long)Math.Round(amount, MidpointRounding.AwayFromZero);
        if (rounded < 0 || (!allowZero && rounded == 0))
            return invalidError;

        return Money.Of(rounded, currency);
    }

    private static bool TryParsePaymentMethod(string? value, out PaymentMethod method)
    {
        method = default;
        if (string.IsNullOrWhiteSpace(value) || int.TryParse(value, out _))
            return false;

        return Enum.TryParse(value.Trim(), ignoreCase: true, out method) && Enum.IsDefined(method);
    }

    private static bool IsValidReturnUrl(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl)
        && Uri.TryCreate(returnUrl.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static PaymentDetailDto MapPaymentDetail(Payment payment) =>
        new(
            payment.Id.Value,
            payment.BookingId,
            payment.Amount.Amount,
            payment.Status.ToString(),
            payment.Method.ToString(),
            payment.GatewayTransactionId ?? string.Empty,
            payment.CreatedAt,
            payment.CompletedAt,
            payment.RefundedAmount?.Amount ?? 0m,
            payment.RefundedAt);

    private static DepositDetailDto MapDepositDetail(Deposit deposit, DateTimeOffset now) =>
        new(
            deposit.Id.Value,
            deposit.BookingId,
            deposit.Amount.Amount,
            deposit.Status.ToString(),
            deposit.DeductedAmount.Amount,
            deposit.GetRefundedAmount().Amount,
            deposit.IsFrozen ? "Deposit is frozen pending dispute resolution." : deposit.Notes,
            deposit.SettledAt ?? now);

    private static DepositActionDto MapDepositAction(Deposit deposit, DateTimeOffset timestamp) =>
        new(
            deposit.Id.Value,
            deposit.Status.ToString(),
            deposit.Amount.Amount,
            deposit.DeductedAmount.Amount,
            deposit.GetRefundedAmount().Amount,
            deposit.SettledAt ?? timestamp,
            deposit.Notes);

    private async Task<Payment?> LookupPaymentByOrderGuidAsync(Guid orderGuid, CancellationToken ct) =>
        await _repository.GetPaymentByIdAsync(PaymentId.From(orderGuid), ct)
        ?? await _repository.GetPendingPaymentByBookingIdAsync(orderGuid, ct)
        ?? await _repository.GetLatestPaymentByBookingIdAsync(orderGuid, ct);

    private async Task<Payment?> TryResolvePaymentForPreCaptureAsync(
        string? notificationOrderId,
        string paypalOrderId,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(notificationOrderId)
            && Guid.TryParse(notificationOrderId.Trim(), out var notifGuid)
            && notifGuid != Guid.Empty)
        {
            var byNotifGuid = await LookupPaymentByOrderGuidAsync(notifGuid, ct);
            if (byNotifGuid is not null)
                return byNotifGuid;
        }

        if (!string.IsNullOrWhiteSpace(paypalOrderId))
        {
            var trimmed = paypalOrderId.Trim();
            if (Guid.TryParse(trimmed, out var ppGuid) && ppGuid != Guid.Empty)
            {
                var byGuid = await LookupPaymentByOrderGuidAsync(ppGuid, ct);
                if (byGuid is not null)
                    return byGuid;
            }

            var byRef = await _repository.GetPaymentByGatewayReferenceIdAsync(trimmed, ct);
            if (byRef is not null)
                return byRef;

            var attempt = await _repository.GetPaymentAttemptByReferenceIdReadOnlyAsync(trimmed, ct);
            if (attempt is not null)
                return await _repository.GetPaymentByIdReadOnlyAsync(PaymentId.From(attempt.PaymentId), ct);

            return null;
        }

        return null;
    }

    private async Task<Result<PaymentWebhookResponseDto>> ReconcileCompletedRefundWebhookAsync(
        string refundTransactionId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refundTransactionId))
            return new PaymentWebhookResponseDto(true, "Refund webhook ignored: missing refund id.");

        var lookup = await _repository.GetPendingRefundByGatewayTransactionIdAsync(refundTransactionId.Trim(), ct);
        if (lookup is null || lookup.Status == PendingRefundStatus.Completed)
            return new PaymentWebhookResponseDto(true, "Refund webhook already processed or not tracked.");

        var paymentId = lookup.PaymentId;
        var pendingRefundId = lookup.Id;
        await using var refundLock = await TryAcquireRefundLockAsync(paymentId, ct);
        if (_lockProvider is not null && refundLock is null)
            return PaymentsErrors.ConcurrentOperation;

        _repository.ClearChangeTracker();

        var pending = await _repository.GetPendingRefundByIdAsync(pendingRefundId, ct);
        var payment = await _repository.GetPaymentByIdAsync(PaymentId.From(paymentId), ct);
        if (pending is null || payment is null || pending.Status == PendingRefundStatus.Completed)
            return new PaymentWebhookResponseDto(true, "Refund webhook already processed.");

        var now = _clock.GetUtcNow();
        pending.MarkCompleted(refundTransactionId.Trim(), now);
        var applyResult = payment.Refund(
            pending.Amount,
            refundTransactionId.Trim(),
            pending.Reason,
            now,
            pending.IsDepositRefund);

        if (applyResult.IsFailure)
            return applyResult.Error;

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
            await _outbox.SaveChangesAndPublishAsync(_dbContext, refundedEvent, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            _repository.ClearChangeTracker();
            return PaymentsErrors.ConcurrentOperation;
        }

        return new PaymentWebhookResponseDto(true, "Pending refund reconciled as completed.");
    }

    private async Task<Guid> ResolveBookingIdForOrderAsync(Guid orderGuid, CancellationToken ct)
    {
        if (_lockProvider is null)
            return orderGuid;

        var payment = await LookupPaymentByOrderGuidAsync(orderGuid, ct);
        var bookingId = payment?.BookingId ?? orderGuid;
        if (payment is not null)
            _dbContext?.ChangeTracker.Clear();

        return bookingId;
    }

    private async Task<IDistributedLockHandle?> TryAcquireBookingLockAsync(Guid bookingId, CancellationToken ct)
    {
        if (_lockProvider is null)
            return null;

        var handle = await _lockProvider.TryAcquireAsync(
            $"lock:payments:booking:{bookingId:N}",
            BookingLockTtl,
            LockWaitTimeout,
            ct);

        if (handle is null)
            _logger.LogWarning("Timed out acquiring payment booking lock for Booking {BookingId}.", bookingId);

        return handle;
    }

    private async Task<IDistributedLockHandle?> TryAcquireRefundLockAsync(Guid paymentId, CancellationToken ct)
    {
        if (_lockProvider is null)
            return null;

        var handle = await _lockProvider.TryAcquireAsync(
            $"lock:payments:refund:{paymentId:N}",
            RefundLockTtl,
            LockWaitTimeout,
            ct);

        if (handle is null)
            _logger.LogWarning("Timed out acquiring payment refund lock for Payment {PaymentId}.", paymentId);

        return handle;
    }
}
