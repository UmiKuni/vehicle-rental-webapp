using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Reporting.Errors;

namespace CarRental.Modules.Reporting.Entities;

internal sealed record ReportingDateRange
{
    public const int DefaultWindowDays = 7;
    public const int MaxSpanDays = 365;

    public DateOnly StartDate { get; }
    public DateOnly EndDate { get; }

    private ReportingDateRange(DateOnly startDate, DateOnly endDate)
    {
        StartDate = startDate;
        EndDate = endDate;
    }

    public static Result<ReportingDateRange> Create(DateOnly? from, DateOnly? to, DateTimeOffset utcNow)
    {
        var today = DailyBookingStats.ToBucketDate(utcNow);
        var startDate = from ?? today.AddDays(-(DefaultWindowDays - 1));
        var endDate = to ?? today;

        if (endDate < startDate)
            return ReportingErrors.InvalidDateRange;

        if (endDate.DayNumber - startDate.DayNumber > MaxSpanDays)
            return ReportingErrors.RangeTooLarge;

        return new ReportingDateRange(startDate, endDate);
    }
}
