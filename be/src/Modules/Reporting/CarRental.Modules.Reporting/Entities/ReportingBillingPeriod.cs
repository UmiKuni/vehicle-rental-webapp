using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Reporting.Errors;

namespace CarRental.Modules.Reporting.Entities;

internal sealed record ReportingBillingPeriod
{
    public const int MinYear = 2000;
    public const int MaxYear = 2100;

    public int Year { get; }
    public int Month { get; }

    private ReportingBillingPeriod(int year, int month)
    {
        Year = year;
        Month = month;
    }

    public static ReportingBillingPeriod CurrentFor(DateTimeOffset utcNow)
    {
        var vnNow = utcNow.ToOffset(DailyBookingStats.PlatformTimeZoneOffset);
        return new ReportingBillingPeriod(vnNow.Year, vnNow.Month);
    }

    public static Result<ReportingBillingPeriod> Create(int? month, int? year, DateTimeOffset utcNow)
    {
        var current = CurrentFor(utcNow);
        var targetMonth = month ?? current.Month;
        var targetYear = year ?? current.Year;

        if (targetMonth < 1 || targetMonth > 12 || targetYear < MinYear || targetYear > MaxYear)
            return ReportingErrors.InvalidPeriod;

        return new ReportingBillingPeriod(targetYear, targetMonth);
    }

    public (DateTimeOffset StartUtc, DateTimeOffset EndUtc, DateOnly StartDate, DateOnly EndDate) ToUtcRange()
    {
        var startVn = new DateTimeOffset(Year, Month, 1, 0, 0, 0, DailyBookingStats.PlatformTimeZoneOffset);
        var startDate = new DateOnly(Year, Month, 1);
        var endDate = startDate.AddMonths(1).AddDays(-1);
        return (startVn.ToUniversalTime(), startVn.AddMonths(1).ToUniversalTime(), startDate, endDate);
    }
}
