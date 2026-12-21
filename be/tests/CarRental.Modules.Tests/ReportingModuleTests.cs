using CarRental.Modules.Reporting.Entities;
using FluentAssertions;
using Xunit;

namespace CarRental.Modules.Tests;

public class ReportingModuleTests
{
    // UTC 2026-10-21 03:00:00 -> in UTC+7 is 2026-10-21 10:00:00
    private static readonly DateTimeOffset TodayUtc = new DateTimeOffset(2026, 10, 21, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly TodayBucket = new DateOnly(2026, 10, 21);

    [Fact]
    public void ToBucketDate_ShouldConvertToUtcPlus7Bucket()
    {
        // 2026-10-20 20:00:00 UTC -> in UTC+7 is 2026-10-21 03:00:00 -> Date is 2026-10-21
        var lateNightUtc = new DateTimeOffset(2026, 10, 20, 20, 0, 0, TimeSpan.Zero);
        var bucket = DailyBookingStats.ToBucketDate(lateNightUtc);

        bucket.Should().Be(new DateOnly(2026, 10, 21));
    }

    [Fact]
    public void ApplyBookingRequested_WithMatchingDateBucket_ShouldIncrementTotalBookings()
    {
        var stats = DailyBookingStats.Create(TodayBucket);

        var applied = stats.ApplyBookingRequested(TodayUtc);

        applied.Should().BeTrue();
        stats.TotalBookings.Should().Be(1);
        stats.TotalRevenue.Should().Be(0m);
        stats.CancellationCount.Should().Be(0);
    }

    [Fact]
    public void ApplyBookingRequested_WithDifferentDateBucket_ShouldReturnFalseAndNotIncrement()
    {
        var stats = DailyBookingStats.Create(TodayBucket);
        var yesterdayUtc = TodayUtc.AddDays(-1);

        var applied = stats.ApplyBookingRequested(yesterdayUtc);

        applied.Should().BeFalse();
        stats.TotalBookings.Should().Be(0);
    }

    [Fact]
    public void ApplyBookingCancelled_WithMatchingDateBucket_ShouldIncrementCancellationCount()
    {
        var stats = DailyBookingStats.Create(TodayBucket);

        var applied = stats.ApplyBookingCancelled(TodayUtc);

        applied.Should().BeTrue();
        stats.CancellationCount.Should().Be(1);
    }

    [Fact]
    public void ApplyBookingCancelled_WithDifferentDateBucket_ShouldReturnFalse()
    {
        var stats = DailyBookingStats.Create(TodayBucket);
        var tomorrowUtc = TodayUtc.AddDays(1);

        var applied = stats.ApplyBookingCancelled(tomorrowUtc);

        applied.Should().BeFalse();
        stats.CancellationCount.Should().Be(0);
    }

    [Fact]
    public void ApplyPaymentSucceeded_WithMatchingDateBucket_ShouldAddRevenue()
    {
        var stats = DailyBookingStats.Create(TodayBucket);

        var applied1 = stats.ApplyPaymentSucceeded(1_500_000m, TodayUtc);
        var applied2 = stats.ApplyPaymentSucceeded(800_000m, TodayUtc.AddHours(2));

        applied1.Should().BeTrue();
        applied2.Should().BeTrue();
        stats.TotalRevenue.Should().Be(2_300_000m);
    }

    [Fact]
    public void ApplyPaymentSucceeded_WithZeroOrNegativeAmount_ShouldReturnFalse()
    {
        var stats = DailyBookingStats.Create(TodayBucket);

        var zeroApplied = stats.ApplyPaymentSucceeded(0m, TodayUtc);
        var negativeApplied = stats.ApplyPaymentSucceeded(-100m, TodayUtc);

        zeroApplied.Should().BeFalse();
        negativeApplied.Should().BeFalse();
        stats.TotalRevenue.Should().Be(0m);
    }

    [Fact]
    public void ApplyPaymentSucceeded_WithDifferentDateBucket_ShouldReturnFalse()
    {
        var stats = DailyBookingStats.Create(TodayBucket);
        var yesterdayUtc = TodayUtc.AddDays(-1);

        var applied = stats.ApplyPaymentSucceeded(1_000_000m, yesterdayUtc);

        applied.Should().BeFalse();
        stats.TotalRevenue.Should().Be(0m);
    }

    [Fact]
    public void ProcessedEvent_Create_ShouldInitializeWithEventIdAndTimestamp()
    {
        var eventId = Guid.NewGuid();
        var processedAt = DateTimeOffset.UtcNow;

        var processed = ProcessedEvent.Create(eventId, processedAt);

        processed.Id.Should().Be(eventId);
        processed.EventId.Should().Be(eventId);
        processed.ProcessedAt.Should().Be(processedAt);
    }

    [Fact]
    public void BookingReportProjection_CalculateRevenueBreakdown_ShouldRoundCommissionAndClampRefund()
    {
        var projection = BookingReportProjection.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "51A-12345",
            "Mazda CX-5",
            TodayUtc,
            TodayUtc.AddDays(2),
            2_555m,
            TodayUtc);

        var (gross, commission, net) = projection.CalculateRevenueBreakdown();
        gross.Should().Be(2_555m);
        commission.Should().Be(256m);
        net.Should().Be(2_299m);

        projection.ApplyRefund(1_000m);
        var afterPartial = projection.CalculateRevenueBreakdown();
        afterPartial.GrossRent.Should().Be(1_555m);
        afterPartial.PlatformCommission.Should().Be(156m);
        afterPartial.NetIncome.Should().Be(1_399m);

        projection.ApplyRefund(5_000m);
        var afterOverRefund = projection.CalculateRevenueBreakdown();
        afterOverRefund.GrossRent.Should().Be(0m);
        afterOverRefund.PlatformCommission.Should().Be(0m);
        afterOverRefund.NetIncome.Should().Be(0m);
    }

    [Fact]
    public void BookingReportProjection_RevenueEligibility_ShouldMatchExpressionAcrossStatuses()
    {
        var predicate = BookingReportProjection.RevenueEligibleExpression.Compile();

        BookingReportProjection BuildProjection(Action<BookingReportProjection>? mutate = null)
        {
            var p = BookingReportProjection.Create(
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                "51A-99999",
                "Honda Civic",
                TodayUtc,
                TodayUtc.AddDays(1),
                1_000_000m,
                TodayUtc);
            mutate?.Invoke(p);
            return p;
        }

        var pendingUnpaid = BuildProjection();
        var pendingWithPayment = BuildProjection(p => p.RecordPayment(500_000m, TodayUtc));
        pendingWithPayment.MarkPaid(TodayUtc);
        var paid = BuildProjection(p => p.MarkPaid(TodayUtc));
        var inProgress = BuildProjection(p => p.MarkInProgress());
        var completed = BuildProjection(p => p.MarkCompleted(TodayUtc));
        var cancelledAfterPaid = BuildProjection(p =>
        {
            p.RecordPayment(1_000_000m, TodayUtc);
            p.MarkCancelled(TodayUtc);
        });
        var rejected = BuildProjection(p => p.MarkRejected());
        var expired = BuildProjection(p => p.MarkExpired());

        var cases = new (BookingReportProjection Projection, bool Expected)[]
        {
            (pendingUnpaid, false),
            (paid, true),
            (inProgress, true),
            (completed, true),
            (cancelledAfterPaid, false),
            (rejected, false),
            (expired, false)
        };

        foreach (var (projection, expected) in cases)
        {
            projection.IsRevenueEligible().Should().Be(expected);
            predicate(projection).Should().Be(expected);
        }
    }

    [Fact]
    public void DailyBookingStats_KpiFormulas_ShouldComputeConsistentCommissionAndCancellationRate()
    {
        DailyBookingStats.CalculateMonthlyPlatformFee(2_555m).Should().Be(256m);
        DailyBookingStats.CalculateMonthlyPlatformFee(-100m).Should().Be(0m);

        DailyBookingStats.CalculateCancellationRatePercent(0, 0).Should().Be(0m);
        DailyBookingStats.CalculateCancellationRatePercent(1, 3).Should().Be(33.33m);
        DailyBookingStats.CalculateCancellationRatePercent(1, 4).Should().Be(25.00m);
    }

    [Fact]
    public void ReportingDateRange_And_BillingPeriod_ShouldEnforceWindowAndTimezonePolicies()
    {
        // 2026-10-31 18:00:00 UTC -> 2026-11-01 01:00:00 UTC+7
        var vnMonthRolloverUtc = new DateTimeOffset(2026, 10, 31, 18, 0, 0, TimeSpan.Zero);

        var defaultRange = ReportingDateRange.Create(null, null, vnMonthRolloverUtc);
        defaultRange.IsSuccess.Should().BeTrue();
        defaultRange.Value.StartDate.Should().Be(new DateOnly(2026, 10, 26));
        defaultRange.Value.EndDate.Should().Be(new DateOnly(2026, 11, 1));

        ReportingDateRange.Create(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 5), vnMonthRolloverUtc)
            .Error.Code.Should().Be("reporting.invalid_date_range");

        ReportingDateRange.Create(new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 2), vnMonthRolloverUtc)
            .Error.Code.Should().Be("reporting.range_too_large");

        ReportingDateRange.Create(new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1), vnMonthRolloverUtc)
            .IsSuccess.Should().BeTrue();

        var currentPeriod = ReportingBillingPeriod.CurrentFor(vnMonthRolloverUtc);
        currentPeriod.Year.Should().Be(2026);
        currentPeriod.Month.Should().Be(11);

        var (startUtc, endUtc, startDate, endDate) = currentPeriod.ToUtcRange();
        startUtc.Should().Be(new DateTimeOffset(2026, 10, 31, 17, 0, 0, TimeSpan.Zero));
        endUtc.Should().Be(new DateTimeOffset(2026, 11, 30, 17, 0, 0, TimeSpan.Zero));
        startDate.Should().Be(new DateOnly(2026, 11, 1));
        endDate.Should().Be(new DateOnly(2026, 11, 30));

        ReportingBillingPeriod.Create(13, 2026, vnMonthRolloverUtc).Error.Code.Should().Be("reporting.invalid_period");
        ReportingBillingPeriod.Create(1, 1999, vnMonthRolloverUtc).Error.Code.Should().Be("reporting.invalid_period");
    }

    [Fact]
    public void ApplyPaymentRefunded_CrossDayWithoutSameDayRevenue_ShouldAllowNegativeNetTotal()
    {
        var day1 = DailyBookingStats.Create(new DateOnly(2026, 11, 1));
        var day2 = DailyBookingStats.Create(new DateOnly(2026, 11, 2));

        day1.ApplyPaymentSucceeded(5_000_000m, new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.FromHours(7))).Should().BeTrue();
        day2.ApplyPaymentRefunded(5_000_000m, new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.FromHours(7))).Should().BeTrue();

        day1.TotalRevenue.Should().Be(5_000_000m);
        day2.TotalRevenue.Should().Be(-5_000_000m);
        (day1.TotalRevenue + day2.TotalRevenue).Should().Be(0m);
    }

    [Fact]
    public void BookingReportProjection_TerminalStatuses_ShouldNotBeOverwrittenByOutOfOrderEvents()
    {
        var completed = BookingReportProjection.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "51A-11111",
            "Mazda 3",
            TodayUtc,
            TodayUtc.AddDays(2),
            2_000_000m,
            TodayUtc);
        completed.MarkCompleted(TodayUtc.AddDays(2));

        completed.MarkExpired();
        completed.MarkRejected();
        completed.MarkCancelled(TodayUtc.AddDays(3));

        completed.Status.Should().Be(BookingProjectionStatus.Completed);

        var paid = BookingReportProjection.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "51A-22222",
            "Honda City",
            TodayUtc,
            TodayUtc.AddDays(1),
            1_000_000m,
            TodayUtc);
        paid.MarkPaid(TodayUtc);
        paid.MarkExpired();
        paid.MarkRejected();

        paid.Status.Should().Be(BookingProjectionStatus.Paid);
    }
}
