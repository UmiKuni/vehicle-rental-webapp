using CarRental.BuildingBlocks.Redis;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Fleet.Contracts;
using CarRental.Modules.Reporting.Contracts;
using CarRental.Modules.Reporting.Contracts.Dtos;
using CarRental.Modules.Reporting.Data.Repositories;
using CarRental.Modules.Reporting.Entities;
using CarRental.Modules.Reporting.Errors;
using CarRental.Modules.Users.Contracts;

namespace CarRental.Modules.Reporting.Services;

internal sealed class ReportingQueryService(
    IReportingRepository repository,
    IUsersApi usersApi,
    IFleetApi fleetApi,
    TimeProvider clock,
    ICacheService? cacheService = null) : IReportingQueries
{
    public async Task<Result<AdminDashboardStatsDto>> GetDashboardStatsAsync(CancellationToken ct = default)
    {
        var period = ReportingBillingPeriod.CurrentFor(clock.GetUtcNow());
        var cacheKey = ReportingCacheKeys.AdminDashboard(period.Year, period.Month);
        if (cacheService is not null)
        {
            var cached = await cacheService.GetAsync<AdminDashboardStatsDto>(cacheKey, ct);
            if (cached is not null)
                return cached;
        }

        var (monthStartUtc, monthEndUtc, monthStartDate, monthEndDate) = period.ToUtcRange();

        var totalUsers = await GetTotalUsersSafeAsync(ct);
        var totalVehicles = await GetTotalVehiclesSafeAsync(ct);
        var projectionMetrics = await repository.GetDashboardMetricsAsync(monthStartUtc, monthEndUtc, ct);
        var monthlyStats = await repository.GetDailyStatsRangeAsync(monthStartDate, monthEndDate, ct);

        var totalRevenueThisMonth = monthlyStats.Sum(s => s.TotalRevenue);
        var totalPlatformFee = DailyBookingStats.CalculateMonthlyPlatformFee(totalRevenueThisMonth);
        var totalBookings = monthlyStats.Sum(s => s.TotalBookings);
        var totalCancelled = monthlyStats.Sum(s => s.CancellationCount);
        var cancellationRate = DailyBookingStats.CalculateCancellationRatePercent(totalCancelled, totalBookings);

        var dto = new AdminDashboardStatsDto(
            TotalUsers: totalUsers,
            TotalVehicles: totalVehicles,
            ActiveRentals: projectionMetrics.ActiveRentals,
            PendingApprovalBookings: projectionMetrics.PendingApprovalBookings,
            TotalRevenueThisMonth: totalRevenueThisMonth,
            TotalPlatformFeeCollected: totalPlatformFee,
            CompletedTripsThisMonth: projectionMetrics.CompletedTripsThisMonth,
            CancellationRatePercentage: cancellationRate);

        if (cacheService is not null)
            await cacheService.SetAsync(cacheKey, dto, ReportingCacheKeys.CacheTtl, ct);

        return dto;
    }

    public async Task<Result<IReadOnlyList<DailyBookingStatsDto>>> GetDailyStatsAsync(
        DateOnly? from,
        DateOnly? to,
        CancellationToken ct = default)
    {
        var rangeResult = ReportingDateRange.Create(from, to, clock.GetUtcNow());
        if (rangeResult.IsFailure)
            return rangeResult.Error;

        var range = rangeResult.Value;
        var existingStats = await repository.GetDailyStatsRangeAsync(range.StartDate, range.EndDate, ct);

        return Result.Success<IReadOnlyList<DailyBookingStatsDto>>(
            BuildDailyStatsSeries(range.StartDate, range.EndDate, existingStats));
    }

    public async Task<Result<OwnerRevenueReportDto>> GetOwnerRevenueAsync(
        Guid ownerId,
        int? month,
        int? year,
        CancellationToken ct = default)
    {
        if (ownerId == Guid.Empty)
            return ReportingErrors.InvalidOwner;

        var periodResult = ReportingBillingPeriod.Create(month, year, clock.GetUtcNow());
        if (periodResult.IsFailure)
            return periodResult.Error;

        var period = periodResult.Value;
        var cacheKey = ReportingCacheKeys.OwnerRevenue(ownerId, period.Year, period.Month);
        if (cacheService is not null)
        {
            var cached = await cacheService.GetAsync<OwnerRevenueReportDto>(cacheKey, ct);
            if (cached is not null)
                return cached;
        }

        var (startUtc, endUtc, _, _) = period.ToUtcRange();

        var projections = await repository.GetOwnerTripsInRangeAsync(ownerId, startUtc, endUtc, ct);
        var trips = projections.Select(MapTripRevenueItem).ToList();

        var dto = new OwnerRevenueReportDto(
            OwnerId: ownerId,
            Month: period.Month,
            Year: period.Year,
            TotalTrips: trips.Count,
            GrossRevenue: trips.Sum(t => t.GrossRent),
            PlatformCommissionTotal: trips.Sum(t => t.PlatformCommission),
            NetEarnings: trips.Sum(t => t.NetIncome),
            Trips: trips);

        if (cacheService is not null)
            await cacheService.SetAsync(cacheKey, dto, ReportingCacheKeys.CacheTtl, ct);

        return dto;
    }

    private static IReadOnlyList<DailyBookingStatsDto> BuildDailyStatsSeries(
        DateOnly startDate,
        DateOnly endDate,
        IReadOnlyList<DailyBookingStats> existingStats)
    {
        var byDate = existingStats.ToDictionary(s => s.Date);
        var series = new List<DailyBookingStatsDto>(endDate.DayNumber - startDate.DayNumber + 1);

        for (var date = startDate; date <= endDate; date = date.AddDays(1))
        {
            series.Add(byDate.TryGetValue(date, out var stat)
                ? new DailyBookingStatsDto(stat.Date, stat.TotalBookings, stat.TotalRevenue, stat.CancellationCount)
                : new DailyBookingStatsDto(date, TotalBookings: 0, TotalRevenue: 0m, CancellationCount: 0));
        }

        return series;
    }

    private static OwnerTripRevenueItemDto MapTripRevenueItem(BookingReportProjection projection)
    {
        var (grossRent, commission, netIncome) = projection.CalculateRevenueBreakdown();

        return new OwnerTripRevenueItemDto(
            BookingId: projection.Id,
            VehiclePlate: projection.VehiclePlate,
            VehicleModel: projection.VehicleModel,
            StartDate: projection.StartTime,
            EndDate: projection.EndTime,
            GrossRent: grossRent,
            PlatformCommission: commission,
            NetIncome: netIncome);
    }

    private async Task<int> GetTotalUsersSafeAsync(CancellationToken ct)
    {
        try
        {
            var result = await usersApi.GetAllUsersAsync(page: 1, pageSize: 1, ct: ct);
            return result.IsSuccess ? result.Value.TotalCount : 0;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return 0;
        }
    }

    private async Task<int> GetTotalVehiclesSafeAsync(CancellationToken ct)
    {
        try
        {
            var result = await fleetApi.GetPublishedVehiclesAsync(ct);
            return result.IsSuccess ? result.Value.Count : 0;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return 0;
        }
    }
}
