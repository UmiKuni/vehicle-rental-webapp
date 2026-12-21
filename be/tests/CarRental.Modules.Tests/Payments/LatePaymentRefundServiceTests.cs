using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Contracts.Events;
using CarRental.Modules.Payments.Data;
using CarRental.Modules.Payments.Data.Repositories;
using CarRental.Modules.Payments.Entities;
using CarRental.Modules.Payments.Errors;
using CarRental.Modules.Payments.Options;
using CarRental.Modules.Payments.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace CarRental.Modules.Tests.Payments;

public class LatePaymentRefundServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ProcessPendingRefundsOnceAsync_AutomatedGateway_ShouldMarkRefundedAndPublishPaymentRefunded()
    {
        var record = LatePaymentRefund.Record(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            PaymentMethod.VNPay,
            "VNP-LATE-001",
            Money.Of(4_500_000),
            Now.AddHours(-24),
            Now.AddHours(-24),
            "Booking already expired");

        var records = new List<LatePaymentRefund> { record };
        var (worker, gatewayMock, outboxMock, dbMock) = CreateWorker(records, maxAttempts: 3);

        gatewayMock.Setup(g => g.RefundAsync(
                It.Is<GatewayRefundRequest>(r =>
                    r.GatewayTransactionId == "VNP-LATE-001"
                    && r.Amount == 4_500_000m
                    && r.Method == PaymentMethod.VNPay
                    && r.IdempotencyKey == $"late-refund-{record.Id:N}"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new GatewayRefundResult("VNP-REF-999", 4_500_000m, Now)));

        var count = await worker.ProcessPendingRefundsOnceAsync();

        count.Should().Be(1);
        record.Status.Should().Be(LatePaymentRefundStatus.Refunded);
        record.RefundTransactionId.Should().Be("VNP-REF-999");
        record.RefundedAt.Should().Be(Now);
        record.AttemptCount.Should().Be(1);
        record.LastError.Should().BeNull();
        dbMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        outboxMock.Verify(
            o => o.PublishAsync(
                It.Is<PaymentRefunded>(e =>
                    e.BookingId == record.BookingId
                    && e.PaymentId == record.PaymentId
                    && e.RefundedAmount.Amount == 4_500_000
                    && e.IsFullRefund
                    && e.IsLatePaymentRefund
                    && e.RentRefundedAmount != null
                    && e.RentRefundedAmount.Amount == 0
                    && e.EffectiveRentRefundedAmount.Amount == 0),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessPendingRefundsOnceAsync_BankTransfer_ShouldMarkManualReviewRequiredWithoutPublishingAutoRefund()
    {
        var record = LatePaymentRefund.Record(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            PaymentMethod.Transfer,
            "FT-LATE-002",
            Money.Of(3_200_000),
            Now.AddHours(-24),
            Now.AddHours(-24),
            "Booking expired before bank transfer settled");

        var records = new List<LatePaymentRefund> { record };
        var (worker, gatewayMock, outboxMock, dbMock) = CreateWorker(records, maxAttempts: 3);

        gatewayMock.Setup(g => g.RefundAsync(It.IsAny<GatewayRefundRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new GatewayRefundResult("TRF-REF-MANUAL-1", 3_200_000m, Now)));

        var count = await worker.ProcessPendingRefundsOnceAsync();

        count.Should().Be(0);
        record.Status.Should().Be(LatePaymentRefundStatus.ManualReviewRequired);
        record.RefundTransactionId.Should().Be("TRF-REF-MANUAL-1");
        record.AttemptCount.Should().Be(1);
        dbMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        outboxMock.Verify(
            o => o.PublishAsync(It.IsAny<PaymentRefunded>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessPendingRefundsOnceAsync_WhenGatewayFailsRepeatedly_ShouldEscalateToManualReviewAtMaxAttempts()
    {
        var record = LatePaymentRefund.Record(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            PaymentMethod.Stripe,
            "pi_late_fail",
            Money.Of(2_000_000),
            Now.AddHours(-24),
            Now.AddHours(-24),
            "Booking expired");

        var records = new List<LatePaymentRefund> { record };
        var (worker, gatewayMock, outboxMock, _) = CreateWorker(records, maxAttempts: 2);

        gatewayMock.Setup(g => g.RefundAsync(It.IsAny<GatewayRefundRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<GatewayRefundResult>(
                PaymentsErrors.GatewayRequestFailed("Stripe", "HTTP 502: Upstream error")));

        // Attempt 1 -> remains Pending
        (await worker.ProcessPendingRefundsOnceAsync()).Should().Be(0);
        record.Status.Should().Be(LatePaymentRefundStatus.Pending);
        record.AttemptCount.Should().Be(1);
        record.LastError.Should().Contain("HTTP 502");

        // Attempt 2 -> reaches maxAttempts (2) -> ManualReviewRequired
        (await worker.ProcessPendingRefundsOnceAsync()).Should().Be(0);
        record.Status.Should().Be(LatePaymentRefundStatus.ManualReviewRequired);
        record.AttemptCount.Should().Be(2);
        outboxMock.Verify(
            o => o.PublishAsync(It.IsAny<PaymentRefunded>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static (
        LatePaymentRefundService Worker,
        Mock<IPaymentGateway> GatewayMock,
        Mock<IEventOutbox> OutboxMock,
        Mock<PaymentsDbContext> DbMock) CreateWorker(List<LatePaymentRefund> records, int maxAttempts)
    {
        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(x => x.GetUtcNow()).Returns(Now);

        var dbMock = new Mock<PaymentsDbContext>(new DbContextOptionsBuilder<PaymentsDbContext>().Options);
        dbMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var repoMock = new Mock<IPaymentsRepository>();
        repoMock.Setup(r => r.GetPendingLatePaymentRefundsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int max, CancellationToken _) =>
                records.Where(r => r.Status == LatePaymentRefundStatus.Pending && r.AttemptCount < max).ToList());
        repoMock.Setup(r => r.GetLatePaymentRefundByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => records.SingleOrDefault(r => r.Id == id));

        var gatewayMock = new Mock<IPaymentGateway>();
        var outboxMock = new Mock<IEventOutbox>();
        outboxMock.Setup(o => o.PublishAsync(It.IsAny<PaymentRefunded>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var spMock = new Mock<IServiceProvider>();
        spMock.Setup(s => s.GetService(typeof(IPaymentsRepository))).Returns(repoMock.Object);
        spMock.Setup(s => s.GetService(typeof(PaymentsDbContext))).Returns(dbMock.Object);
        spMock.Setup(s => s.GetService(typeof(IPaymentGateway))).Returns(gatewayMock.Object);
        spMock.Setup(s => s.GetService(typeof(IEventOutbox))).Returns(outboxMock.Object);

        var scopeMock = new Mock<IServiceScope>();
        scopeMock.Setup(s => s.ServiceProvider).Returns(spMock.Object);

        var scopeFactoryMock = new Mock<IServiceScopeFactory>();
        scopeFactoryMock.Setup(f => f.CreateScope()).Returns(scopeMock.Object);

        var options = Options.Create(new PaymentGatewayOptions
        {
            LatePaymentRefundIntervalHours = 24,
            LatePaymentRefundMaxAttempts = maxAttempts
        });

        var worker = new LatePaymentRefundService(
            scopeFactoryMock.Object,
            clockMock.Object,
            options,
            NullLogger<LatePaymentRefundService>.Instance);

        return (worker, gatewayMock, outboxMock, dbMock);
    }
}
