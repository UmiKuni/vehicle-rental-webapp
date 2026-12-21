using CarRental.Modules.Reporting.Entities;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Modules.Reporting.Data.Repositories;

internal sealed class ReportingRepository(ReportingDbContext db) : IReportingRepository
{
    public Task<bool> HasEventBeenProcessedAsync(Guid eventId, CancellationToken ct = default) =>
        db.ProcessedEvents
            .AsNoTracking()
            .AnyAsync(e => e.Id == eventId, ct);

    public async Task<bool> TryInsertProcessedEventAsync(Guid eventId, DateTimeOffset processedAt, CancellationToken ct = default)
    {
        if (!db.Database.IsRelational())
        {
            if (await HasEventBeenProcessedAsync(eventId, ct))
                return false;

            db.ProcessedEvents.Add(ProcessedEvent.Create(eventId, processedAt));
            return true;
        }

        var affected = await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO reporting.processed_events (event_id, processed_at) VALUES ({eventId}, {processedAt}) ON CONFLICT (event_id) DO NOTHING",
            ct);
        return affected > 0;
    }

    public void MarkEventProcessed(ProcessedEvent processedEvent) =>
        db.ProcessedEvents.Add(processedEvent);

    public Task<DailyBookingStats?> GetDailyStatsAsync(DateOnly date, CancellationToken ct = default) =>
        db.DailyBookingStats
            .SingleOrDefaultAsync(s => s.Id == date, ct);

    public async Task EnsureDailyStatsRowAsync(DateOnly date, CancellationToken ct = default)
    {
        if (!db.Database.IsRelational())
            return;

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO reporting.daily_booking_stats (date, total_bookings, total_revenue, cancellation_count) VALUES ({date}, 0, 0, 0) ON CONFLICT (date) DO NOTHING",
            ct);
    }

    public void AddDailyStats(DailyBookingStats stats) =>
        db.DailyBookingStats.Add(stats);

    public async Task<IReadOnlyList<DailyBookingStats>> GetDailyStatsRangeAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default) =>
        await db.DailyBookingStats
            .AsNoTracking()
            .Where(s => s.Id >= from && s.Id <= to)
            .OrderBy(s => s.Id)
            .ToListAsync(ct);

    public Task<BookingReportProjection?> GetBookingProjectionAsync(Guid bookingId, CancellationToken ct = default) =>
        db.BookingReportProjections
            .SingleOrDefaultAsync(p => p.Id == bookingId, ct);

    public void AddBookingProjection(BookingReportProjection projection) =>
        db.BookingReportProjections.Add(projection);

    public async Task<DashboardProjectionMetrics> GetDashboardMetricsAsync(
        DateTimeOffset monthStartUtc,
        DateTimeOffset monthEndUtc,
        CancellationToken ct = default)
    {
        var activeRentals = await db.BookingReportProjections
            .AsNoTracking()
            .CountAsync(p => p.Status == BookingProjectionStatus.InProgress, ct);

        var pendingBookings = await db.BookingReportProjections
            .AsNoTracking()
            .CountAsync(p => p.Status == BookingProjectionStatus.Pending, ct);

        var completedTrips = await db.BookingReportProjections
            .AsNoTracking()
            .CountAsync(
                p => p.Status == BookingProjectionStatus.Completed
                     && p.CompletedAt.HasValue
                     && p.CompletedAt.Value >= monthStartUtc
                     && p.CompletedAt.Value < monthEndUtc,
                ct);

        var cohortQuery = db.BookingReportProjections
            .AsNoTracking()
            .Where(p => p.OwnerId != Guid.Empty
                        && p.CreatedAt >= monthStartUtc
                        && p.CreatedAt < monthEndUtc);

        var cohortTotal = await cohortQuery.CountAsync(ct);
        var cohortCancelled = await cohortQuery.CountAsync(p => p.Status == BookingProjectionStatus.Cancelled, ct);

        return new DashboardProjectionMetrics(activeRentals, pendingBookings, completedTrips, cohortTotal, cohortCancelled);
    }

    public async Task<IReadOnlyList<BookingReportProjection>> GetOwnerTripsInRangeAsync(
        Guid ownerId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken ct = default) =>
        await db.BookingReportProjections
            .AsNoTracking()
            .Where(p => p.OwnerId == ownerId
                        && p.StartTime >= startUtc
                        && p.StartTime < endUtc)
            .Where(BookingReportProjection.RevenueEligibleExpression)
            .OrderBy(p => p.StartTime)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<BookingReportProjection>> GetOwnerTripsPageInRangeAsync(
        Guid ownerId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        int page,
        int pageSize,
        CancellationToken ct = default) =>
        await db.BookingReportProjections
            .AsNoTracking()
            .Where(p => p.OwnerId == ownerId
                        && p.StartTime >= startUtc
                        && p.StartTime < endUtc)
            .Where(BookingReportProjection.RevenueEligibleExpression)
            .OrderBy(p => p.StartTime)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

    public async Task<OwnerMonthlyRevenueSummary?> GetOwnerMonthlySummaryAsync(
        Guid ownerId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken ct = default)
    {
        var eligible = await db.BookingReportProjections
            .AsNoTracking()
            .Where(p => p.OwnerId == ownerId
                        && p.StartTime >= startUtc
                        && p.StartTime < endUtc)
            .Where(BookingReportProjection.RevenueEligibleExpression)
            .Select(p => new { p.RentAmount, p.RefundedAmount })
            .ToListAsync(ct);

        decimal gross = 0m;
        decimal commission = 0m;
        decimal net = 0m;
        foreach (var item in eligible)
        {
            var g = Math.Max(0m, item.RentAmount - item.RefundedAmount);
            var c = BookingReportProjection.CalculatePlatformCommission(g);
            gross += g;
            commission += c;
            net += g - c;
        }

        return new OwnerMonthlyRevenueSummary(eligible.Count, gross, commission, net);
    }
}
