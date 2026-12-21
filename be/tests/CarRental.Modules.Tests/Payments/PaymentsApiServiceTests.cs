using System.Reflection;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Bookings.Contracts.Dtos;
using CarRental.Modules.Payments.Contracts.Dtos;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Contracts.Events;
using CarRental.Modules.Payments.Data;
using CarRental.Modules.Payments.Data.Repositories;
using CarRental.Modules.Payments.Entities;
using CarRental.Modules.Payments.Services;
using CarRental.Modules.Payments.Validators;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace CarRental.Modules.Tests.Payments;

public class PaymentsApiServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PaymentsErrors_ShouldHaveUniqueConformingCodesAndExpectedTypes()
    {
        var errorsType = typeof(Payment).Assembly.GetType("CarRental.Modules.Payments.Errors.PaymentsErrors");
        errorsType.Should().NotBeNull();

        var fieldErrors = errorsType!
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(Error))
            .Select(f => (Name: f.Name, Error: (Error)f.GetValue(null)!));

        var propertyErrors = errorsType
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(Error))
            .Select(p => (Name: p.Name, Error: (Error)p.GetValue(null)!));

        var factoryErrors = new List<(string Name, Error Error)>();
        var invalidStateMethod = errorsType.GetMethod("InvalidState", BindingFlags.Public | BindingFlags.Static);
        invalidStateMethod.Should().NotBeNull();
        factoryErrors.Add(("InvalidState", (Error)invalidStateMethod!.Invoke(null, ["Pending", PaymentStatus.Success])!));

        var depositInvalidStateMethod = errorsType.GetMethod("DepositInvalidState", BindingFlags.Public | BindingFlags.Static);
        depositInvalidStateMethod.Should().NotBeNull();
        factoryErrors.Add(("DepositInvalidState", (Error)depositInvalidStateMethod!.Invoke(null, ["Held", DepositStatus.Released])!));

        var allErrors = fieldErrors.Concat(propertyErrors).Concat(factoryErrors).ToList();
        allErrors.Should().NotBeEmpty();

        foreach (var (name, error) in allErrors)
        {
            error.Code.Should().MatchRegex(
                "^(payment|payments|deposit)\\.[a-z_]+$",
                $"Error '{name}' must match ^(payment|payments|deposit).[a-z_]+$.");
        }

        allErrors.Select(e => e.Error.Code).Should().OnlyHaveUniqueItems();

        var frozen = allErrors.Single(e => e.Name == "Frozen").Error;
        frozen.Code.Should().Be("deposit.frozen");
        frozen.Type.Should().Be(ErrorType.Conflict);

        var paymentNotFound = allErrors.Single(e => e.Name == "PaymentNotFound").Error;
        paymentNotFound.Code.Should().Be("payment.not_found");
        paymentNotFound.Type.Should().Be(ErrorType.NotFound);

        var depositNotFound = allErrors.Single(e => e.Name == "DepositNotFound").Error;
        depositNotFound.Code.Should().Be("deposit.not_found");
        depositNotFound.Type.Should().Be(ErrorType.NotFound);

        var invalidSignature = allErrors.Single(e => e.Name == "InvalidSignature").Error;
        invalidSignature.Code.Should().Be("payment.invalid_signature");
        invalidSignature.Type.Should().Be(ErrorType.Unauthorized);

        var notParticipant = allErrors.Single(e => e.Name == "NotParticipant").Error;
        notParticipant.Code.Should().Be("payment.not_participant");
        notParticipant.Type.Should().Be(ErrorType.Forbidden);

        var notOwner = allErrors.Single(e => e.Name == "NotOwner").Error;
        notOwner.Code.Should().Be("payment.not_owner");
        notOwner.Type.Should().Be(ErrorType.Forbidden);
    }

    [Fact]
    public async Task InitiateCheckoutAsync_ShouldValidateBookingAndReuseExistingPendingPayment()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Confirmed", 2_500_000m, 5_000_000m);

        var badMethod = await harness.Service.InitiateCheckoutAsync(
            customerId,
            new InitiatePaymentRequest(bookingId, "Crypto", "https://app.test/return"));
        badMethod.IsFailure.Should().BeTrue();
        badMethod.Error.Code.Should().Be("payment.invalid_method");

        var wrongCustomer = await harness.Service.InitiateCheckoutAsync(
            Guid.NewGuid(),
            new InitiatePaymentRequest(bookingId, "VNPay", "https://app.test/return"));
        wrongCustomer.IsFailure.Should().BeTrue();
        wrongCustomer.Error.Code.Should().Be("payment.not_participant");

        var firstCheckout = await harness.Service.InitiateCheckoutAsync(
            customerId,
            new InitiatePaymentRequest(bookingId, "VNPay", "https://app.test/return"));
        firstCheckout.IsSuccess.Should().BeTrue();
        firstCheckout.Value.BookingId.Should().Be(bookingId);
        firstCheckout.Value.Amount.Should().Be(7_500_000m);
        firstCheckout.Value.Method.Should().Be(PaymentMethod.VNPay);
        harness.Payments.Should().ContainSingle();

        // Second checkout reuses same pending payment and updates method
        var secondCheckout = await harness.Service.InitiateCheckoutAsync(
            customerId,
            new InitiatePaymentRequest(bookingId, "Paypal", "https://app.test/return"));
        secondCheckout.IsSuccess.Should().BeTrue();
        secondCheckout.Value.PaymentId.Should().Be(firstCheckout.Value.PaymentId);
        secondCheckout.Value.Method.Should().Be(PaymentMethod.Paypal);
        harness.Payments.Should().ContainSingle();
    }

    [Fact]
    public async Task InitiateCheckoutAsync_WhenBookingNotConfirmed_ShouldReturnConflict()
    {
        var customerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, Guid.NewGuid(), bookingId, "Pending", 1_000_000m, 2_000_000m);

        var result = await harness.Service.InitiateCheckoutAsync(
            customerId,
            new InitiatePaymentRequest(bookingId, "Transfer", "https://app.test/return"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("payment.booking_not_payable");
        result.Error.Type.Should().Be(ErrorType.Conflict);
    }

    [Fact]
    public async Task HandleWebhookAsync_Success_ShouldMarkPaidHoldDepositPublishEventAndBeIdempotent()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Confirmed", 2_000_000m, 3_000_000m);

        var checkout = await harness.Service.CreateCheckoutAsync(
            bookingId,
            5_000_000m,
            3_000_000m,
            PaymentMethod.VNPay,
            "https://app.test/return");
        checkout.IsSuccess.Should().BeTrue();

        var invalidSig = await harness.Service.HandleWebhookAsync(
            new PaymentWebhookRequest("TXN-1", checkout.Value.PaymentId.ToString(), 5_000_000m, "00", "INVALID"));
        invalidSig.IsFailure.Should().BeTrue();
        invalidSig.Error.Code.Should().Be("payment.invalid_signature");

        var mismatchAmount = await harness.Service.HandleWebhookAsync(
            new PaymentWebhookRequest("TXN-1", checkout.Value.PaymentId.ToString(), 4_000_000m, "00", "sig"));
        mismatchAmount.IsFailure.Should().BeTrue();
        mismatchAmount.Error.Code.Should().Be("payment.amount_mismatch");

        var webhookResult = await harness.Service.HandleWebhookAsync(
            new PaymentWebhookRequest("TXN-1", checkout.Value.PaymentId.ToString(), 5_000_000m, "00", "valid-sig"));
        webhookResult.IsSuccess.Should().BeTrue();
        webhookResult.Value.Success.Should().BeTrue();

        var payment = harness.Payments.Single();
        payment.Status.Should().Be(PaymentStatus.Success);
        payment.GatewayTransactionId.Should().Be("TXN-1");

        harness.Deposits.Should().ContainSingle();
        var deposit = harness.Deposits.Single();
        deposit.BookingId.Should().Be(bookingId);
        deposit.Amount.Amount.Should().Be(3_000_000);
        deposit.Status.Should().Be(DepositStatus.Held);

        harness.WebhookInboxes.Should().ContainSingle(w => w.Id == "TXN-1");
        harness.BookingApiMock.Verify(
            b => b.MarkPaidAsync(bookingId, payment.Id.Value, Now, It.IsAny<CancellationToken>()),
            Times.Once);
        harness.OutboxMock.Verify(
            o => o.PublishAsync(
                It.Is<PaymentSucceeded>(e => e.BookingId == bookingId && e.PaymentId == payment.Id.Value && e.Amount.Amount == 5_000_000),
                It.IsAny<CancellationToken>()),
            Times.Once);

        // Duplicate webhook with same TransactionId is idempotent
        var duplicateResult = await harness.Service.HandleWebhookAsync(
            new PaymentWebhookRequest("TXN-1", checkout.Value.PaymentId.ToString(), 5_000_000m, "00", "valid-sig"));
        duplicateResult.IsSuccess.Should().BeTrue();
        duplicateResult.Value.Message.Should().Be("Webhook already processed.");
        harness.BookingApiMock.Verify(
            b => b.MarkPaidAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Once);
        harness.OutboxMock.Verify(
            o => o.PublishAsync(It.IsAny<PaymentSucceeded>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task HandleWebhookAsync_FailureCode_ShouldMarkFailedAndPublishPaymentFailed()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Confirmed", 2_000_000m, 3_000_000m);

        var checkout = await harness.Service.CreateCheckoutAsync(
            bookingId,
            5_000_000m,
            3_000_000m,
            PaymentMethod.Stripe,
            "https://app.test/return");

        var webhookResult = await harness.Service.HandleWebhookAsync(
            new PaymentWebhookRequest("TXN-FAIL-1", checkout.Value.PaymentId.ToString(), 5_000_000m, "24", "valid-sig"));

        webhookResult.IsSuccess.Should().BeTrue();
        var payment = harness.Payments.Single();
        payment.Status.Should().Be(PaymentStatus.Failed);
        harness.Deposits.Should().BeEmpty();
        harness.BookingApiMock.Verify(
            b => b.MarkPaidAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.OutboxMock.Verify(
            o => o.PublishAsync(
                It.Is<PaymentFailed>(e => e.BookingId == bookingId && e.PaymentId == payment.Id.Value),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task DepositEndpointsService_ShouldEnforceOwnerOrAdminAndDeductOrRelease()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Paid", 2_000_000m, 5_000_000m);

        var deposit = Deposit.Hold(bookingId, Money.Of(5_000_000), Now).Value;
        harness.Deposits.Add(deposit);

        // Customer cannot deduct deposit
        var customerDeduct = await harness.Service.DeductDepositByIdAsync(deposit.Id.Value, customerId, false, 500_000m, "Scratch");
        customerDeduct.IsFailure.Should().BeTrue();
        customerDeduct.Error.Code.Should().Be("payment.not_owner");

        // Zero amount rejected
        var invalidAmount = await harness.Service.DeductDepositByIdAsync(deposit.Id.Value, ownerId, false, 0m, "Invalid");
        invalidAmount.IsFailure.Should().BeTrue();
        invalidAmount.Error.Code.Should().Be("deposit.invalid_deduct_amount");

        // Owner deduct succeeds
        var ownerDeduct = await harness.Service.DeductDepositByIdAsync(deposit.Id.Value, ownerId, false, 1_200_000m, "Damage");
        ownerDeduct.IsSuccess.Should().BeTrue();
        ownerDeduct.Value.Status.Should().Be("Deducted");
        ownerDeduct.Value.DeductedAmount.Should().Be(1_200_000m);
        ownerDeduct.Value.RefundedAmount.Should().Be(3_800_000m);
        ownerDeduct.Value.Notes.Should().Be("Damage");

        var summary = await harness.Service.GetPaymentByBookingAsync(bookingId, ownerId);
        summary.IsSuccess.Should().BeTrue();
        summary.Value.Deposit.Should().NotBeNull();
        summary.Value.Deposit!.Notes.Should().Be("Damage");

        // Release after deduction fails with Conflict
        var releaseAfterDeduct = await harness.Service.ReleaseDepositByIdAsync(deposit.Id.Value, ownerId, false, "Done");
        releaseAfterDeduct.IsFailure.Should().BeTrue();
        releaseAfterDeduct.Error.Code.Should().Be("deposit.invalid_state");

        // Release on a fresh deposit persists the note
        var secondBookingId = Guid.NewGuid();
        var releaseHarness = CreateHarness(customerId, ownerId, secondBookingId, "Paid", 2_000_000m, 4_000_000m);
        var freshDeposit = Deposit.Hold(secondBookingId, Money.Of(4_000_000), Now).Value;
        releaseHarness.Deposits.Add(freshDeposit);

        var ownerRelease = await releaseHarness.Service.ReleaseDepositByIdAsync(freshDeposit.Id.Value, ownerId, false, "Returned clean");
        ownerRelease.IsSuccess.Should().BeTrue();
        ownerRelease.Value.Status.Should().Be("Released");
        ownerRelease.Value.Notes.Should().Be("Returned clean");
        freshDeposit.Notes.Should().Be("Returned clean");

        var releasedSummary = await releaseHarness.Service.GetPaymentByBookingAsync(secondBookingId, ownerId);
        releasedSummary.IsSuccess.Should().BeTrue();
        releasedSummary.Value.Deposit.Should().NotBeNull();
        releasedSummary.Value.Deposit!.Notes.Should().Be("Returned clean");
    }

    [Fact]
    public async Task FreezeSettleAndGetDeposit_ShouldManageDisputeLifecycle()
    {
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(Guid.NewGuid(), Guid.NewGuid(), bookingId, "Paid", 2_000_000m, 4_000_000m);
        var deposit = Deposit.Hold(bookingId, Money.Of(4_000_000), Now).Value;
        harness.Deposits.Add(deposit);

        (await harness.Service.FreezeDepositAsync(bookingId)).IsSuccess.Should().BeTrue();
        deposit.IsFrozen.Should().BeTrue();

        var releaseFrozen = await harness.Service.ReleaseDepositAsync(bookingId);
        releaseFrozen.IsFailure.Should().BeTrue();
        releaseFrozen.Error.Code.Should().Be("deposit.frozen");

        (await harness.Service.SettleDepositAsync(bookingId, 75)).IsSuccess.Should().BeTrue();

        var details = await harness.Service.GetDepositAsync(bookingId);
        details.IsSuccess.Should().BeTrue();
        details.Value.Status.Should().Be(DepositStatus.Deducted);
        details.Value.DeductedAmount.Should().Be(1_000_000m);
        details.Value.IsFrozen.Should().BeFalse();

        var freezeSettled = await harness.Service.FreezeDepositAsync(bookingId);
        freezeSettled.IsFailure.Should().BeTrue();
        freezeSettled.Error.Code.Should().Be("deposit.invalid_state");
    }

    [Fact]
    public async Task RefundPaymentAsync_ShouldSupportPartialAndFullRefundsAndEnforceLimits()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Confirmed", 3_000_000m, 2_000_000m);

        var checkout = await harness.Service.CreateCheckoutAsync(
            bookingId,
            5_000_000m,
            2_000_000m,
            PaymentMethod.Stripe,
            "https://app.test/return");
        await harness.Service.HandleWebhookAsync(
            new PaymentWebhookRequest("STRIPE_TXN_1", checkout.Value.PaymentId.ToString(), 5_000_000m, "00", "valid-sig"));

        var paymentId = checkout.Value.PaymentId;

        // Customer cannot refund
        var customerRefund = await harness.Service.RefundPaymentAsync(paymentId, customerId, false, 1_000_000m, "Customer request");
        customerRefund.IsFailure.Should().BeTrue();
        customerRefund.Error.Code.Should().Be("payment.not_owner");

        // Partial refund succeeds (rent portion only while deposit is Held)
        var partial = await harness.Service.RefundPaymentAsync(paymentId, ownerId, false, 2_000_000m, "Early return");
        partial.IsSuccess.Should().BeTrue();
        partial.Value.Status.Should().Be("PartiallyRefunded");
        partial.Value.RefundedAmount.Should().Be(2_000_000m);
        partial.Value.RemainingAmount.Should().Be(3_000_000m);

        // Exceeding remaining rent while deposit is Held fails
        var excessiveRent = await harness.Service.RefundPaymentAsync(paymentId, ownerId, false, 1_500_000m, "Exceeds rent");
        excessiveRent.IsFailure.Should().BeTrue();
        excessiveRent.Error.Code.Should().Be("payment.refund_exceeds_amount");

        var excessiveTotal = await harness.Service.RefundPaymentAsync(paymentId, ownerId, false, 3_500_000m, "Too much");
        excessiveTotal.IsFailure.Should().BeTrue();
        excessiveTotal.Error.Code.Should().Be("payment.refund_exceeds_amount");

        // Remaining rent refund succeeds (deposit still Held)
        var remainingRent = await harness.Service.RefundPaymentAsync(paymentId, ownerId, false, 1_000_000m, "Booking cancelled");
        remainingRent.IsSuccess.Should().BeTrue();
        remainingRent.Value.Status.Should().Be("PartiallyRefunded");
        remainingRent.Value.RefundedAmount.Should().Be(3_000_000m);
        remainingRent.Value.RemainingAmount.Should().Be(2_000_000m);

        // Releasing the held deposit refunds the remaining 2M deposit and marks payment fully Refunded
        var deposit = harness.Deposits.Single();
        var releaseResult = await harness.Service.ReleaseDepositByIdAsync(deposit.Id.Value, ownerId, false, "Returned clean");
        releaseResult.IsSuccess.Should().BeTrue();
        releaseResult.Value.Status.Should().Be("Released");

        var payment = harness.Payments.Single();
        payment.Status.Should().Be(PaymentStatus.Refunded);
        payment.RefundedAmount.Amount.Should().Be(5_000_000);

        harness.OutboxMock.Verify(
            o => o.PublishAsync(
                It.Is<PaymentRefunded>(e => e.PaymentId == paymentId && e.IsFullRefund),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CreateCheckoutAsync_WhenGatewayFails_ShouldReturnGatewayError()
    {
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(Guid.NewGuid(), Guid.NewGuid(), bookingId, "Confirmed", 2_000_000m, 1_000_000m);
        harness.GatewayMock.Setup(g => g.CreateCheckoutSessionAsync(
                It.IsAny<GatewayCheckoutRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<GatewayCheckoutResult>(
                Error.Failure("payment.gateway_not_configured", "Payment gateway 'Stripe' is not configured.")));

        var result = await harness.Service.CreateCheckoutAsync(
            bookingId,
            3_000_000m,
            1_000_000m,
            PaymentMethod.Stripe,
            "https://app.test/return");

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("payment.gateway_not_configured");
    }

    [Fact]
    public async Task HandleGatewayWebhookAsync_ShouldHandleIgnoredCaptureAndIdempotency()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Confirmed", 2_000_000m, 3_000_000m);

        var checkout = await harness.Service.CreateCheckoutAsync(
            bookingId,
            5_000_000m,
            3_000_000m,
            PaymentMethod.Paypal,
            "https://app.test/return");
        checkout.IsSuccess.Should().BeTrue();
        harness.Payments.Single().SetGatewayReferenceId("PP-ORDER-1");

        harness.GatewayMock.Setup(g => g.ParseAndVerifyWebhookAsync(
                It.Is<GatewayRawWebhook>(w => w.RawBody == "ignored-event"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new GatewayWebhookNotification(
                PaymentMethod.Paypal,
                string.Empty,
                string.Empty,
                0m,
                string.Empty,
                false,
                "PAYMENT.SALE.PENDING",
                "ignored-event",
                IsIgnored: true,
                IgnoredReason: "Ignored PayPal webhook event.")));

        var ignored = await harness.Service.HandleGatewayWebhookAsync(
            new GatewayWebhookRequest(
                PaymentMethod.Paypal,
                "ignored-event",
                new Dictionary<string, string>(),
                new Dictionary<string, string>()));
        ignored.IsSuccess.Should().BeTrue();
        ignored.Value.Message.Should().Be("Ignored PayPal webhook event.");

        harness.GatewayMock.Setup(g => g.ParseAndVerifyWebhookAsync(
                It.Is<GatewayRawWebhook>(w => w.RawBody == "approved-event"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new GatewayWebhookNotification(
                PaymentMethod.Paypal,
                "PP-ORDER-1",
                string.Empty,
                0m,
                string.Empty,
                false,
                "CHECKOUT.ORDER.APPROVED",
                "approved-event",
                OrderIdToCapture: "PP-ORDER-1")));

        harness.GatewayMock.Setup(g => g.CapturePayPalOrderAsync("PP-ORDER-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new GatewayWebhookNotification(
                PaymentMethod.Paypal,
                "PP-CAPTURE-1",
                checkout.Value.PaymentId.ToString(),
                200m,
                "USD",
                true,
                "00",
                """{"id":"PP-CAPTURE-1"}""")));

        harness.GatewayMock.Setup(g => g.IsWebhookAmountValid(
                PaymentMethod.Paypal,
                5_000_000m,
                "VND",
                200m,
                "USD"))
            .Returns(true);

        var captured = await harness.Service.HandleGatewayWebhookAsync(
            new GatewayWebhookRequest(
                PaymentMethod.Paypal,
                "approved-event",
                new Dictionary<string, string>(),
                new Dictionary<string, string>()));
        captured.IsSuccess.Should().BeTrue();
        captured.Value.Message.Should().Be("Payment processed successfully.");

        var payment = harness.Payments.Single();
        payment.Status.Should().Be(PaymentStatus.Success);
        payment.GatewayTransactionId.Should().Be("PP-CAPTURE-1");

        // Re-running with same capture ID is idempotent
        var duplicate = await harness.Service.HandleGatewayWebhookAsync(
            new GatewayWebhookRequest(
                PaymentMethod.Paypal,
                "approved-event",
                new Dictionary<string, string>(),
                new Dictionary<string, string>()));
        duplicate.IsSuccess.Should().BeTrue();
        duplicate.Value.Message.Should().Be("Webhook already processed.");
    }

    [Fact]
    public async Task CapturePayPalOrderAsync_ShouldEnforceAuthorizationAndCompletePayment()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Confirmed", 2_000_000m, 3_000_000m);

        var checkout = await harness.Service.CreateCheckoutAsync(
            bookingId,
            5_000_000m,
            3_000_000m,
            PaymentMethod.Paypal,
            "https://app.test/return");
        harness.Payments.Single().SetGatewayReferenceId("PP-ORD-99");

        harness.GatewayMock.Setup(g => g.CapturePayPalOrderAsync("PP-ORD-99", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new GatewayWebhookNotification(
                PaymentMethod.Paypal,
                "PP-CAP-99",
                checkout.Value.PaymentId.ToString(),
                200m,
                "USD",
                true,
                "00",
                """{"id":"PP-CAP-99"}""")));

        harness.GatewayMock.Setup(g => g.IsWebhookAmountValid(
                PaymentMethod.Paypal,
                5_000_000m,
                "VND",
                200m,
                "USD"))
            .Returns(true);

        var forbidden = await harness.Service.CapturePayPalOrderAsync("PP-ORD-99", Guid.NewGuid());
        forbidden.IsFailure.Should().BeTrue();
        forbidden.Error.Code.Should().Be("payment.not_participant");

        var captured = await harness.Service.CapturePayPalOrderAsync("PP-ORD-99", customerId);
        captured.IsSuccess.Should().BeTrue();
        captured.Value.Status.Should().Be("Success");
        captured.Value.GatewayTransactionId.Should().Be("PP-CAP-99");

        // Second call returns already-succeeded payment idempotently
        var repeated = await harness.Service.CapturePayPalOrderAsync("PP-ORD-99", customerId);
        repeated.IsSuccess.Should().BeTrue();
        repeated.Value.Status.Should().Be("Success");
        harness.BookingApiMock.Verify(
            b => b.MarkPaidAsync(bookingId, checkout.Value.PaymentId, Now, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CapturePayPalOrderAsync_WhenOrderUnresolved_ShouldFailClosedWithoutCallingGatewayCapture()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Confirmed", 2_000_000m, 3_000_000m);

        var result = await harness.Service.CapturePayPalOrderAsync("PP-UNKNOWN-ORDER", customerId);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("payment.not_found");
        harness.GatewayMock.Verify(
            g => g.CapturePayPalOrderAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleWebhookAsync_WhenBookingAlreadyPaidBySamePayment_ShouldReconcileWithoutLateRefund()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Confirmed", 2_000_000m, 3_000_000m);

        var checkout = await harness.Service.CreateCheckoutAsync(
            bookingId,
            5_000_000m,
            3_000_000m,
            PaymentMethod.VNPay,
            "https://app.test/return");
        checkout.IsSuccess.Should().BeTrue();
        var paymentId = checkout.Value.PaymentId;

        var lateRefunds = new List<LatePaymentRefund>();
        harness.RepoMock.Setup(r => r.AddLatePaymentRefund(It.IsAny<LatePaymentRefund>()))
            .Callback((LatePaymentRefund r) => lateRefunds.Add(r));
        harness.RepoMock.Setup(r => r.GetLatePaymentRefundByTransactionIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string txn, CancellationToken _) => lateRefunds.SingleOrDefault(x => x.GatewayTransactionId == txn));

        // Simulate retry after Booking.MarkPaidAsync committed in prior attempt before PaymentsDbContext saved
        harness.BookingApiMock.Setup(b => b.GetRentalDetailsAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingRentalDetailsDto(
                bookingId,
                customerId,
                ownerId,
                Guid.NewGuid(),
                "Paid",
                Now.AddDays(1),
                Now.AddDays(3),
                2_000_000m,
                3_000_000m,
                PaidPaymentId: paymentId)));

        var webhookResult = await harness.Service.HandleWebhookAsync(
            new PaymentWebhookRequest("VNP-RETRY-1", paymentId.ToString(), 5_000_000m, "00", "VALID-SIG"));

        webhookResult.IsSuccess.Should().BeTrue();
        webhookResult.Value.Message.Should().Be("Payment processed successfully.");
        harness.Payments.Single().Status.Should().Be(PaymentStatus.Success);
        harness.Deposits.Should().ContainSingle(d => d.BookingId == bookingId && d.Status == DepositStatus.Held);
        lateRefunds.Should().BeEmpty();
        harness.BookingApiMock.Verify(
            b => b.MarkPaidAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.OutboxMock.Verify(
            o => o.PublishAsync(
                It.Is<PaymentSucceeded>(e =>
                    e.Amount.Amount == 5_000_000
                    && e.RentAmount != null && e.RentAmount.Amount == 2_000_000
                    && e.DepositAmount != null && e.DepositAmount.Amount == 3_000_000),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task RefundPaymentAsync_ShouldClearChangeTrackerAfterLockAndHandleConcurrencyConflict()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var payment = Payment.CreateFromBreakdown(bookingId, Money.Of(2_000_000), Money.Of(3_000_000), Now).Value;
        payment.MarkSuccess("VNP-TXN-OCC", Now).IsSuccess.Should().BeTrue();

        var dbContextMock = new Mock<PaymentsDbContext>(new DbContextOptionsBuilder<PaymentsDbContext>().Options);
        dbContextMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Concurrent refund"));

        var repoMock = new Mock<IPaymentsRepository>();
        repoMock.Setup(r => r.GetPaymentByIdReadOnlyAsync(payment.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(payment);
        repoMock.Setup(r => r.GetPaymentByIdAsync(payment.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(payment);

        var bookingApiMock = new Mock<IBookingApi>();
        bookingApiMock.Setup(b => b.GetRentalDetailsAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingRentalDetailsDto(
                bookingId, customerId, ownerId, Guid.NewGuid(), "Paid", Now.AddDays(1), Now.AddDays(3), 2_000_000m, 3_000_000m)));
        bookingApiMock.Setup(b => b.IsParticipantAsync(bookingId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid actor, CancellationToken _) => actor == customerId || actor == ownerId);

        var gatewayMock = new Mock<IPaymentGateway>();
        gatewayMock.Setup(g => g.RefundAsync(It.IsAny<GatewayRefundRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new GatewayRefundResult("REF-OCC", 1_000_000m, Now)));

        var outboxMock = new Mock<IEventOutbox>();
        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(x => x.GetUtcNow()).Returns(Now);

        var service = new PaymentsApiService(
            dbContextMock.Object,
            repoMock.Object,
            bookingApiMock.Object,
            gatewayMock.Object,
            outboxMock.Object,
            clockMock.Object);

        // Read-only path uses AsNoTracking repository method
        var readResult = await service.GetPaymentByIdAsync(payment.Id.Value, ownerId, isAdmin: false);
        readResult.IsSuccess.Should().BeTrue();
        repoMock.Verify(r => r.GetPaymentByIdReadOnlyAsync(payment.Id, It.IsAny<CancellationToken>()), Times.Once);

        // Refund clears ChangeTracker before reload and maps OCC to ConcurrentOperation (409)
        var refundResult = await service.RefundPaymentAsync(payment.Id.Value, ownerId, isAdmin: false, 1_000_000m, "Partial refund");
        refundResult.IsFailure.Should().BeTrue();
        refundResult.Error.Code.Should().Be("payment.concurrent_operation");
        repoMock.Verify(r => r.ClearChangeTracker(), Times.AtLeastOnce);
    }

    [Fact]
    public void RequestValidators_ShouldRejectInvalidInputsWithConformingErrorCodes()
    {
        var checkoutValidator = new InitiatePaymentRequestValidator();
        var badBooking = checkoutValidator.Validate(new InitiatePaymentRequest(Guid.Empty, "VNPay", "https://app.test/return"));
        badBooking.IsValid.Should().BeFalse();
        badBooking.Errors.Should().Contain(e => e.ErrorCode == "payment.invalid_booking");

        var badMethod = checkoutValidator.Validate(new InitiatePaymentRequest(Guid.NewGuid(), "Crypto", "https://app.test/return"));
        badMethod.IsValid.Should().BeFalse();
        badMethod.Errors.Should().Contain(e => e.ErrorCode == "payment.invalid_method");

        var badUrl = checkoutValidator.Validate(new InitiatePaymentRequest(Guid.NewGuid(), "VNPay", "ftp://app.test/return"));
        badUrl.IsValid.Should().BeFalse();
        badUrl.Errors.Should().Contain(e => e.ErrorCode == "payment.invalid_return_url");

        var refundValidator = new RefundPaymentRequestValidator();
        var badRefund = refundValidator.Validate(new RefundPaymentRequest(0m, " "));
        badRefund.IsValid.Should().BeFalse();
        badRefund.Errors.Should().Contain(e => e.ErrorCode == "payment.invalid_refund_amount");
        badRefund.Errors.Should().Contain(e => e.ErrorCode == "payment.refund_reason_required");

        var deductValidator = new DeductDepositRequestValidator();
        var badDeduct = deductValidator.Validate(new DeductDepositRequest(0m, "Scratch"));
        badDeduct.IsValid.Should().BeFalse();
        badDeduct.Errors.Should().Contain(e => e.ErrorCode == "deposit.invalid_deduct_amount");
    }

    [Fact]
    public async Task InitiateCheckoutAsync_ShouldEnforce5MinuteCutoffBufferAndPassMaxExpiresAt()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingClosingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingClosingId, "Confirmed", 2_000_000m, 3_000_000m);

        // 1. Inside 5-minute buffer before PaymentDeadline (e.g. 4 minutes left) -> 409 PaymentWindowClosingSoon
        harness.BookingApiMock.Setup(b => b.GetRentalDetailsAsync(bookingClosingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingRentalDetailsDto(
                bookingClosingId,
                customerId,
                ownerId,
                Guid.NewGuid(),
                "Confirmed",
                Now.AddDays(1),
                Now.AddDays(3),
                2_000_000m,
                3_000_000m,
                PaymentDeadline: Now.AddMinutes(4))));

        var rejected = await harness.Service.InitiateCheckoutAsync(
            customerId,
            new InitiatePaymentRequest(bookingClosingId, "VNPay", "https://app.test/return"));
        rejected.IsFailure.Should().BeTrue();
        rejected.Error.Code.Should().Be("payment.window_closing_soon");
        harness.GatewayMock.Verify(
            g => g.CreateCheckoutSessionAsync(It.IsAny<GatewayCheckoutRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);

        // 2. 12 minutes left -> allowed, MaxExpiresAt capped at PaymentDeadline - 5m (Now + 7m)
        var bookingCappedId = Guid.NewGuid();
        var deadline = Now.AddMinutes(12);
        var expectedCutoff = deadline.AddMinutes(-5);
        harness.BookingApiMock.Setup(b => b.GetRentalDetailsAsync(bookingCappedId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingRentalDetailsDto(
                bookingCappedId,
                customerId,
                ownerId,
                Guid.NewGuid(),
                "Confirmed",
                Now.AddDays(1),
                Now.AddDays(3),
                2_000_000m,
                3_000_000m,
                PaymentDeadline: deadline)));

        GatewayCheckoutRequest? capturedRequest = null;
        harness.GatewayMock.Setup(g => g.CreateCheckoutSessionAsync(It.IsAny<GatewayCheckoutRequest>(), It.IsAny<CancellationToken>()))
            .Callback<GatewayCheckoutRequest, CancellationToken>((req, _) => capturedRequest = req)
            .ReturnsAsync((GatewayCheckoutRequest req, CancellationToken _) =>
                Result.Success(new GatewayCheckoutResult(
                    "https://sandbox.gateway/pay",
                    string.Empty,
                    req.MaxExpiresAt ?? req.Now.AddMinutes(15),
                    req.PaymentId.ToString("N"))));

        var allowed = await harness.Service.InitiateCheckoutAsync(
            customerId,
            new InitiatePaymentRequest(bookingCappedId, "VNPay", "https://app.test/return"));
        allowed.IsSuccess.Should().BeTrue();
        capturedRequest.Should().NotBeNull();
        capturedRequest!.MaxExpiresAt.Should().Be(expectedCutoff);
        allowed.Value.ExpiresAt.Should().Be(expectedCutoff);

        // 3. PAY-12: Stripe requires >= 30m before PaymentDeadline - 5m; rejected when < 30m remain
        var stripeRejected = await harness.Service.InitiateCheckoutAsync(
            customerId,
            new InitiatePaymentRequest(bookingCappedId, "Stripe", "https://app.test/return"));
        stripeRejected.IsFailure.Should().BeTrue();
        stripeRejected.Error.Code.Should().Be("payment.stripe_deadline_too_short");
        stripeRejected.Error.Type.Should().Be(ErrorType.Validation);

        // 4. Stripe succeeds when PaymentDeadline - 5m >= Now + 30m (45m deadline => 40m cutoff)
        var stripeBookingId = Guid.NewGuid();
        var stripeDeadline = Now.AddMinutes(45);
        harness.BookingApiMock.Setup(b => b.GetRentalDetailsAsync(stripeBookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingRentalDetailsDto(
                stripeBookingId,
                customerId,
                ownerId,
                Guid.NewGuid(),
                "Confirmed",
                Now.AddDays(1),
                Now.AddDays(3),
                2_000_000m,
                3_000_000m,
                PaymentDeadline: stripeDeadline)));

        var stripeAllowed = await harness.Service.InitiateCheckoutAsync(
            customerId,
            new InitiatePaymentRequest(stripeBookingId, "Stripe", "https://app.test/return"));
        stripeAllowed.IsSuccess.Should().BeTrue();
        capturedRequest!.MaxExpiresAt.Should().Be(stripeDeadline.AddMinutes(-5));
    }

    [Fact]
    public async Task PayPalPreCaptureGuard_WhenBookingAlreadyExpired_ShouldSkipGatewayCapture()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Confirmed", 2_000_000m, 3_000_000m);

        harness.GatewayMock.Setup(g => g.CreateCheckoutSessionAsync(It.IsAny<GatewayCheckoutRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((GatewayCheckoutRequest req, CancellationToken _) =>
                Result.Success(new GatewayCheckoutResult(
                    "https://sandbox.paypal.com/checkoutnow?token=PP-EXP-ORDER-1",
                    string.Empty,
                    req.Now.AddMinutes(15),
                    "PP-EXP-ORDER-1")));

        var checkout = await harness.Service.CreateCheckoutAsync(
            bookingId,
            5_000_000m,
            3_000_000m,
            PaymentMethod.Paypal,
            "https://app.test/return");
        checkout.IsSuccess.Should().BeTrue();

        // Booking expires before PayPal approval/capture callback arrives
        harness.BookingApiMock.Setup(b => b.GetRentalDetailsAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingRentalDetailsDto(
                bookingId,
                customerId,
                ownerId,
                Guid.NewGuid(),
                "Expired",
                Now.AddDays(1),
                Now.AddDays(3),
                2_000_000m,
                3_000_000m)));

        // Direct CapturePayPalOrderAsync call rejects without hitting PayPal capture API
        var directCapture = await harness.Service.CapturePayPalOrderAsync("PP-EXP-ORDER-1", customerId);
        directCapture.IsFailure.Should().BeTrue();
        directCapture.Error.Code.Should().Be("payment.booking_not_payable");

        // CHECKOUT.ORDER.APPROVED webhook skips capture and acknowledges 200 OK
        harness.GatewayMock.Setup(g => g.ParseAndVerifyWebhookAsync(It.IsAny<GatewayRawWebhook>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new GatewayWebhookNotification(
                PaymentMethod.Paypal,
                "PP-EXP-ORDER-1",
                checkout.Value.PaymentId.ToString(),
                0m,
                string.Empty,
                false,
                "CHECKOUT.ORDER.APPROVED",
                "approved-expired",
                OrderIdToCapture: "PP-EXP-ORDER-1")));

        var webhookResult = await harness.Service.HandleGatewayWebhookAsync(
            new GatewayWebhookRequest(
                PaymentMethod.Paypal,
                "approved-expired",
                new Dictionary<string, string>(),
                new Dictionary<string, string>()));
        webhookResult.IsSuccess.Should().BeTrue();

        harness.GatewayMock.Verify(
            g => g.CapturePayPalOrderAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleWebhookAsync_WhenBookingExpiredInScenarioBOrScenarioC_ShouldRecordLatePaymentForRefundIdempotently()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        // Scenario B: Booking = Expired, Payment = Pending
        var bookingScenarioB = Guid.NewGuid();
        var harnessB = CreateHarness(customerId, ownerId, bookingScenarioB, "Confirmed", 2_000_000m, 3_000_000m);
        var checkoutB = await harnessB.Service.CreateCheckoutAsync(
            bookingScenarioB, 5_000_000m, 3_000_000m, PaymentMethod.VNPay, "https://app.test/return");

        harnessB.BookingApiMock.Setup(b => b.GetRentalDetailsAsync(bookingScenarioB, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingRentalDetailsDto(
                bookingScenarioB, customerId, ownerId, Guid.NewGuid(), "Expired",
                Now.AddDays(1), Now.AddDays(3), 2_000_000m, 3_000_000m)));

        var lateRefundsB = new List<LatePaymentRefund>();
        harnessB.RepoMock.Setup(r => r.AddLatePaymentRefund(It.IsAny<LatePaymentRefund>()))
            .Callback<LatePaymentRefund>(r => lateRefundsB.Add(r));
        harnessB.RepoMock.Setup(r => r.GetLatePaymentRefundByTransactionIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string txn, CancellationToken _) => lateRefundsB.SingleOrDefault(x => x.GatewayTransactionId == txn));

        var resB = await harnessB.Service.HandleWebhookAsync(
            new PaymentWebhookRequest("VNP-LATE-B", checkoutB.Value.PaymentId.ToString(), 5_000_000m, "00", "VALID-SIG"));
        resB.IsSuccess.Should().BeTrue();
        lateRefundsB.Should().ContainSingle(r =>
            r.BookingId == bookingScenarioB
            && r.PaymentId == checkoutB.Value.PaymentId
            && r.CustomerId == customerId
            && r.GatewayTransactionId == "VNP-LATE-B"
            && r.Status == LatePaymentRefundStatus.Pending);
        harnessB.Deposits.Should().BeEmpty();
        harnessB.Payments.Single().Status.Should().Be(PaymentStatus.Pending);
        harnessB.WebhookInboxes.Should().ContainSingle(i => i.Id == "VNP-LATE-B");
        harnessB.OutboxMock.Verify(
            o => o.PublishAsync(It.IsAny<LatePaymentReceivedForExpiredBooking>(), It.IsAny<CancellationToken>()),
            Times.Once);
        harnessB.OutboxMock.Verify(
            o => o.PublishAsync(It.IsAny<PaymentSucceeded>(), It.IsAny<CancellationToken>()),
            Times.Never);

        // Retry with same TransactionId is idempotent
        var retryB = await harnessB.Service.HandleWebhookAsync(
            new PaymentWebhookRequest("VNP-LATE-B", checkoutB.Value.PaymentId.ToString(), 5_000_000m, "00", "VALID-SIG"));
        retryB.IsSuccess.Should().BeTrue();
        retryB.Value.Message.Should().Be("Webhook already processed.");
        lateRefundsB.Should().HaveCount(1);

        // Scenario C: Booking = Expired AND BookingExpired consumer already marked Payment = Failed
        var bookingScenarioC = Guid.NewGuid();
        var harnessC = CreateHarness(customerId, ownerId, bookingScenarioC, "Confirmed", 2_000_000m, 3_000_000m);
        var checkoutC = await harnessC.Service.CreateCheckoutAsync(
            bookingScenarioC, 5_000_000m, 3_000_000m, PaymentMethod.Stripe, "https://app.test/return");
        harnessC.Payments.Single().Cancel("Payment deadline expired", Now).IsSuccess.Should().BeTrue();
        harnessC.Payments.Single().Status.Should().Be(PaymentStatus.Failed);

        harnessC.BookingApiMock.Setup(b => b.GetRentalDetailsAsync(bookingScenarioC, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingRentalDetailsDto(
                bookingScenarioC, customerId, ownerId, Guid.NewGuid(), "Expired",
                Now.AddDays(1), Now.AddDays(3), 2_000_000m, 3_000_000m)));

        var lateRefundsC = new List<LatePaymentRefund>();
        harnessC.RepoMock.Setup(r => r.AddLatePaymentRefund(It.IsAny<LatePaymentRefund>()))
            .Callback<LatePaymentRefund>(r => lateRefundsC.Add(r));
        harnessC.RepoMock.Setup(r => r.GetLatePaymentRefundByTransactionIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string txn, CancellationToken _) => lateRefundsC.SingleOrDefault(x => x.GatewayTransactionId == txn));

        // Even when OrderId is BookingId (not PaymentId), Scenario C resolves the Failed payment and records late refund
        var resC = await harnessC.Service.HandleWebhookAsync(
            new PaymentWebhookRequest("pi_late_scenario_c", bookingScenarioC.ToString(), 5_000_000m, "00", "VALID-SIG"));
        resC.IsSuccess.Should().BeTrue();
        lateRefundsC.Should().ContainSingle(r =>
            r.BookingId == bookingScenarioC
            && r.GatewayTransactionId == "pi_late_scenario_c"
            && r.Method == PaymentMethod.Stripe
            && r.Status == LatePaymentRefundStatus.Pending);
        harnessC.Deposits.Should().BeEmpty();
        harnessC.Payments.Single().Status.Should().Be(PaymentStatus.Failed);
        harnessC.OutboxMock.Verify(
            o => o.PublishAsync(It.IsAny<LatePaymentReceivedForExpiredBooking>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task DeductDepositForBookingAsync_ShouldAccumulatePendingDeductionAndKeepHeld()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "InProgress", 2_000_000m, 5_000_000m);

        var deposit = Deposit.Hold(bookingId, Money.Of(5_000_000), Now).Value;
        harness.Deposits.Add(deposit);

        var first = await harness.Service.DeductDepositForBookingAsync(bookingId, 300_000m, "Over km");
        first.IsSuccess.Should().BeTrue();
        deposit.Status.Should().Be(DepositStatus.Held);
        deposit.DeductedAmount.Amount.Should().Be(300_000);

        var second = await harness.Service.DeductDepositForBookingAsync(bookingId, 200_000m, "Late return");
        second.IsSuccess.Should().BeTrue();
        deposit.Status.Should().Be(DepositStatus.Held);
        deposit.DeductedAmount.Amount.Should().Be(500_000);
        deposit.GetRefundedAmount().Amount.Should().Be(0);
    }

    [Fact]
    public void RefundPaymentRequestValidator_WithReasonOver500_ShouldFail()
    {
        var validator = new RefundPaymentRequestValidator();
        var res = validator.Validate(new RefundPaymentRequest(100_000m, new string('x', 501)));
        res.IsValid.Should().BeFalse();
        res.Errors.Should().Contain(e => e.ErrorCode == "payment.refund_reason_too_long");
    }

    [Fact]
    public async Task HandleGatewayWebhookAsync_ShouldReconcilePaymentViaPaymentAttemptLookup()
    {
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var harness = CreateHarness(customerId, ownerId, bookingId, "Confirmed", 2_000_000m, 3_000_000m);

        var checkout = await harness.Service.CreateCheckoutAsync(
            bookingId, 5_000_000m, 3_000_000m, PaymentMethod.Paypal, "https://app.test/return");
        var payment = harness.Payments.Single();
        payment.SetGatewayReferenceId("NEW-ORDER-2");

        var attempt = new PaymentAttempt(
            Guid.CreateVersion7(), payment.Id.Value, PaymentMethod.Paypal, "OLD-ORDER-1", null, null, null, Now);
        harness.RepoMock.Setup(r => r.GetPaymentAttemptByReferenceIdReadOnlyAsync("OLD-ORDER-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(attempt);

        var notification = new GatewayWebhookNotification(
            PaymentMethod.Paypal,
            "PP-CAPTURE-OLD",
            payment.Id.Value.ToString("N"),
            5_000_000m,
            "VND",
            IsSuccess: true,
            ResponseCode: "COMPLETED",
            RawPayloadJson: """{"event_type":"PAYMENT.CAPTURE.COMPLETED"}""",
            OrderIdToCapture: "OLD-ORDER-1");
        harness.GatewayMock.Setup(g => g.ParseAndVerifyWebhookAsync(It.IsAny<GatewayRawWebhook>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(notification));
        harness.GatewayMock.Setup(g => g.CapturePayPalOrderAsync("OLD-ORDER-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(notification with { OrderIdToCapture = null }));

        var res = await harness.Service.HandleGatewayWebhookAsync(
            new GatewayWebhookRequest(PaymentMethod.Paypal, "{}", new Dictionary<string, string>(), new Dictionary<string, string>()));
        res.IsSuccess.Should().BeTrue();
        payment.Status.Should().Be(PaymentStatus.Success);
    }

    private static (
        PaymentsApiService Service,
        List<Payment> Payments,
        List<Deposit> Deposits,
        List<WebhookInbox> WebhookInboxes,
        Mock<IPaymentsRepository> RepoMock,
        Mock<IBookingApi> BookingApiMock,
        Mock<IEventOutbox> OutboxMock,
        Mock<IPaymentGateway> GatewayMock) CreateHarness(
        Guid customerId,
        Guid ownerId,
        Guid bookingId,
        string bookingStatus,
        decimal totalRent,
        decimal depositAmount)
    {
        var payments = new List<Payment>();
        var deposits = new List<Deposit>();
        var inboxes = new List<WebhookInbox>();

        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(x => x.GetUtcNow()).Returns(Now);

        var dbContextMock = new Mock<PaymentsDbContext>(new DbContextOptionsBuilder<PaymentsDbContext>().Options);
        dbContextMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var repoMock = new Mock<IPaymentsRepository>();
        repoMock.Setup(r => r.GetPaymentByIdAsync(It.IsAny<PaymentId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PaymentId id, CancellationToken _) => payments.SingleOrDefault(p => p.Id == id));
        repoMock.Setup(r => r.GetPaymentByIdReadOnlyAsync(It.IsAny<PaymentId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PaymentId id, CancellationToken _) => payments.SingleOrDefault(p => p.Id == id));
        repoMock.Setup(r => r.GetLatestPaymentByBookingIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid bId, CancellationToken _) => payments.Where(p => p.BookingId == bId).OrderByDescending(p => p.CreatedAt).FirstOrDefault());
        repoMock.Setup(r => r.GetPendingPaymentByBookingIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid bId, CancellationToken _) => payments.Where(p => p.BookingId == bId && p.Status == PaymentStatus.Pending).OrderByDescending(p => p.CreatedAt).FirstOrDefault());
        repoMock.Setup(r => r.GetPaymentByGatewayReferenceIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string refId, CancellationToken _) => payments.Where(p => p.GatewayReferenceId == refId).OrderByDescending(p => p.CreatedAt).FirstOrDefault());
        repoMock.Setup(r => r.GetDepositByIdAsync(It.IsAny<DepositId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DepositId id, CancellationToken _) => deposits.SingleOrDefault(d => d.Id == id));
        repoMock.Setup(r => r.GetDepositByBookingIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid bId, CancellationToken _) => deposits.FirstOrDefault(d => d.BookingId == bId));
        repoMock.Setup(r => r.GetPendingRefundsForPaymentAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        repoMock.Setup(r => r.HasWebhookBeenProcessedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string txnId, CancellationToken _) => inboxes.Any(w => w.Id == txnId));
        repoMock.Setup(r => r.AddPayment(It.IsAny<Payment>())).Callback((Payment p) => payments.Add(p));
        repoMock.Setup(r => r.AddDeposit(It.IsAny<Deposit>())).Callback((Deposit d) => deposits.Add(d));
        repoMock.Setup(r => r.AddWebhookInbox(It.IsAny<WebhookInbox>())).Callback((WebhookInbox w) => inboxes.Add(w));

        var bookingApiMock = new Mock<IBookingApi>();
        bookingApiMock.Setup(b => b.GetRentalDetailsAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingRentalDetailsDto(
                bookingId,
                customerId,
                ownerId,
                Guid.NewGuid(),
                bookingStatus,
                Now.AddDays(1),
                Now.AddDays(3),
                totalRent,
                depositAmount)));
        bookingApiMock.Setup(b => b.IsParticipantAsync(bookingId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid actor, CancellationToken _) => actor == customerId || actor == ownerId);
        bookingApiMock.Setup(b => b.MarkPaidAsync(bookingId, It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var gatewayMock = new Mock<IPaymentGateway>();
        gatewayMock.Setup(g => g.CreateCheckoutSessionAsync(
                It.IsAny<GatewayCheckoutRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((GatewayCheckoutRequest req, CancellationToken _) =>
                Result.Success(new GatewayCheckoutResult(
                    $"https://sandbox.gateway/{req.Method}/{req.PaymentId:N}?amount={req.Amount}",
                    $"https://qr.gateway/{req.PaymentId:N}",
                    req.Now.AddMinutes(15),
                    req.PaymentId.ToString("N"))));
        gatewayMock.Setup(g => g.VerifyWebhookSignature(It.IsAny<PaymentWebhookRequest>()))
            .Returns((PaymentWebhookRequest req) => !string.IsNullOrWhiteSpace(req.Signature) && req.Signature != "INVALID");
        gatewayMock.Setup(g => g.VerifyWebhookSignature(It.IsAny<PaymentMethod>(), It.IsAny<PaymentWebhookRequest>()))
            .Returns((PaymentMethod _, PaymentWebhookRequest req) => !string.IsNullOrWhiteSpace(req.Signature) && req.Signature != "INVALID");
        gatewayMock.Setup(g => g.IsWebhookAmountValid(
                It.IsAny<PaymentMethod>(),
                It.IsAny<decimal>(),
                It.IsAny<string>(),
                It.IsAny<decimal>(),
                It.IsAny<string>()))
            .Returns((PaymentMethod _, decimal expectedAmt, string expectedCurr, decimal actualAmt, string actualCurr) =>
                expectedAmt == actualAmt && string.Equals(expectedCurr, actualCurr, StringComparison.OrdinalIgnoreCase));
        gatewayMock.Setup(g => g.RefundAsync(
                It.IsAny<GatewayRefundRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((GatewayRefundRequest req, CancellationToken _) =>
                Result.Success(new GatewayRefundResult($"REF-{req.Method}-{req.PaymentId:N}", req.Amount, Now)));

        var outboxMock = new Mock<IEventOutbox>();
        outboxMock.Setup(o => o.PublishAsync(It.IsAny<PaymentSucceeded>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        outboxMock.Setup(o => o.PublishAsync(It.IsAny<PaymentFailed>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        outboxMock.Setup(o => o.PublishAsync(It.IsAny<PaymentRefunded>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        outboxMock.Setup(o => o.PublishAsync(It.IsAny<LatePaymentReceivedForExpiredBooking>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = new PaymentsApiService(
            dbContextMock.Object,
            repoMock.Object,
            bookingApiMock.Object,
            gatewayMock.Object,
            outboxMock.Object,
            clockMock.Object);

        return (service, payments, deposits, inboxes, repoMock, bookingApiMock, outboxMock, gatewayMock);
    }
}
