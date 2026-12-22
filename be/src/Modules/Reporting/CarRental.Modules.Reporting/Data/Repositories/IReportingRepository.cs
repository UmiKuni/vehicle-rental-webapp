using CarRental.Modules.Reporting.Entities;

namespace CarRental.Modules.Reporting.Data.Repositories;

internal sealed record DashboardProjectionMetrics(
    int ActiveRentals,
    int PendingApprovalBookings,
    int CompletedTripsThisMonth,
    int CohortTotalBookingsThisMonth = 0,
    int CohortCancelledBookingsThisMonth = 0);

internal sealed record OwnerMonthlyRevenueSummary(
    int TotalTrips,
    decimal GrossRevenue,
    decimal PlatformCommissionTotal,
    decimal NetEarnings);

internal interface IReportingRepository
{
    Task<bool> HasEventBeenProcessedAsync(Guid eventId, CancellationToken ct = default);

    Task<bool> TryInsertProcessedEventAsync(Guid eventId, DateTimeOffset processedAt, CancellationToken ct = default) =>
        Task.FromResult(true);

    void MarkEventProcessed(ProcessedEvent processedEvent);

    Task<DailyBookingStats?> GetDailyStatsAsync(DateOnly date, CancellationToken ct = default);

    Task EnsureDailyStatsRowAsync(DateOnly date, CancellationToken ct = default) =>
        Task.CompletedTask;

    void AddDailyStats(DailyBookingStats stats);

    Task<IReadOnlyList<DailyBookingStats>> GetDailyStatsRangeAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default);

    Task<BookingReportProjection?> GetBookingProjectionAsync(Guid bookingId, CancellationToken ct = default);

    void AddBookingProjection(BookingReportProjection projection);

    Task<DashboardProjectionMetrics> GetDashboardMetricsAsync(
        DateTimeOffset monthStartUtc,
        DateTimeOffset monthEndUtc,
        CancellationToken ct = default);

    Task<IReadOnlyList<BookingReportProjection>> GetOwnerTripsInRangeAsync(
        Guid ownerId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken ct = default);

    Task<IReadOnlyList<BookingReportProjection>> GetOwnerTripsPageInRangeAsync(
        Guid ownerId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        int page,
        int pageSize,
        CancellationToken ct = default) =>
        GetOwnerTripsInRangeAsync(ownerId, startUtc, endUtc, ct);

    Task<OwnerMonthlyRevenueSummary?> GetOwnerMonthlySummaryAsync(
        Guid ownerId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken ct = default) =>
        Task.FromResult<OwnerMonthlyRevenueSummary?>(null);
}
