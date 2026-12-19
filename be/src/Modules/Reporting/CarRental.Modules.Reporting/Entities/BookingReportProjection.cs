using System.Linq.Expressions;
using CarRental.BuildingBlocks.Domain;

namespace CarRental.Modules.Reporting.Entities;

internal static class BookingProjectionStatus
{
    public const string Pending = "Pending";
    public const string Confirmed = "Confirmed";
    public const string Paid = "Paid";
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string Rejected = "Rejected";
    public const string Expired = "Expired";
}

/// <summary>
/// Read-model projection of a booking in the reporting schema so dashboard and owner revenue
/// queries execute locally without cross-schema joins.
/// </summary>
internal sealed class BookingReportProjection : Entity<Guid>
{
    public const decimal PlatformCommissionRate = 0.10m;

    public static Expression<Func<BookingReportProjection, bool>> RevenueEligibleExpression =>
        p => p.Status != BookingProjectionStatus.Cancelled
             && p.Status != BookingProjectionStatus.Rejected
             && p.Status != BookingProjectionStatus.Expired
             && (p.Status == BookingProjectionStatus.Paid
                 || p.Status == BookingProjectionStatus.InProgress
                 || p.Status == BookingProjectionStatus.Completed
                 || p.PaidAmount > 0m);

    public Guid OwnerId { get; private set; }
    public Guid VehicleId { get; private set; }
    public string VehiclePlate { get; private set; } = string.Empty;
    public string VehicleModel { get; private set; } = string.Empty;
    public DateTimeOffset StartTime { get; private set; }
    public DateTimeOffset EndTime { get; private set; }
    public decimal RentAmount { get; private set; }
    public decimal PaidAmount { get; private set; }
    public decimal RefundedAmount { get; private set; }
    public string Status { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    private BookingReportProjection()
    {
    }

    private BookingReportProjection(
        Guid bookingId,
        Guid ownerId,
        Guid vehicleId,
        string vehiclePlate,
        string vehicleModel,
        DateTimeOffset startTime,
        DateTimeOffset endTime,
        decimal rentAmount,
        DateTimeOffset createdAt) : base(bookingId)
    {
        OwnerId = ownerId;
        VehicleId = vehicleId;
        VehiclePlate = vehiclePlate;
        VehicleModel = vehicleModel;
        StartTime = startTime;
        EndTime = endTime;
        RentAmount = rentAmount;
        PaidAmount = 0m;
        RefundedAmount = 0m;
        Status = BookingProjectionStatus.Pending;
        CreatedAt = createdAt;
    }

    public static BookingReportProjection Create(
        Guid bookingId,
        Guid ownerId,
        Guid vehicleId,
        string vehiclePlate,
        string vehicleModel,
        DateTimeOffset startTime,
        DateTimeOffset endTime,
        decimal rentAmount,
        DateTimeOffset createdAt)
    {
        return new BookingReportProjection(
            bookingId,
            ownerId,
            vehicleId,
            vehiclePlate,
            vehicleModel,
            startTime,
            endTime,
            rentAmount,
            createdAt);
    }

    public static BookingReportProjection CreateStub(Guid bookingId, DateTimeOffset timestamp) =>
        new(
            bookingId,
            ownerId: Guid.Empty,
            vehicleId: Guid.Empty,
            vehiclePlate: string.Empty,
            vehicleModel: string.Empty,
            startTime: timestamp,
            endTime: timestamp,
            rentAmount: 0m,
            createdAt: timestamp);

    public void PopulateFromBookingRequested(
        Guid ownerId,
        Guid vehicleId,
        string vehiclePlate,
        string vehicleModel,
        DateTimeOffset startTime,
        DateTimeOffset endTime,
        decimal rentAmount,
        DateTimeOffset createdAt)
    {
        OwnerId = ownerId;
        VehicleId = vehicleId;
        VehiclePlate = vehiclePlate;
        VehicleModel = vehicleModel;
        StartTime = startTime;
        EndTime = endTime;
        RentAmount = rentAmount;
        CreatedAt = createdAt;
    }

    public void SetVehicleInfo(string plate, string model)
    {
        VehiclePlate = plate;
        VehicleModel = model;
    }

    public void MarkConfirmed()
    {
        if (Status == BookingProjectionStatus.Pending)
            Status = BookingProjectionStatus.Confirmed;
    }

    public void MarkPaid(DateTimeOffset paidAt)
    {
        PaidAt ??= paidAt;

        if (Status is BookingProjectionStatus.Pending or BookingProjectionStatus.Confirmed)
            Status = BookingProjectionStatus.Paid;
    }

    public void RecordPayment(decimal amount, DateTimeOffset paidAt)
    {
        if (amount > 0m)
            PaidAmount += amount;

        PaidAt ??= paidAt;

        if (Status is BookingProjectionStatus.Pending or BookingProjectionStatus.Confirmed)
            Status = BookingProjectionStatus.Paid;
    }

    public void ApplyRefund(decimal amount)
    {
        if (amount <= 0m)
            return;

        RefundedAmount += amount;
        PaidAmount = Math.Max(0m, PaidAmount - amount);
    }

    public void MarkInProgress()
    {
        if (Status is BookingProjectionStatus.Pending or BookingProjectionStatus.Confirmed or BookingProjectionStatus.Paid)
            Status = BookingProjectionStatus.InProgress;
    }

    public void MarkCompleted(DateTimeOffset completedAt)
    {
        if (IsTerminal(Status))
            return;

        CompletedAt ??= completedAt;
        Status = BookingProjectionStatus.Completed;
    }

    public void MarkCancelled(DateTimeOffset cancelledAt)
    {
        if (IsTerminal(Status))
            return;

        CancelledAt ??= cancelledAt;
        Status = BookingProjectionStatus.Cancelled;
    }

    public void MarkRejected()
    {
        if (Status != BookingProjectionStatus.Pending)
            return;

        Status = BookingProjectionStatus.Rejected;
    }

    public void MarkExpired()
    {
        if (Status is not (BookingProjectionStatus.Pending or BookingProjectionStatus.Confirmed))
            return;

        Status = BookingProjectionStatus.Expired;
    }

    private static bool IsTerminal(string status) =>
        status is BookingProjectionStatus.Completed
            or BookingProjectionStatus.Cancelled
            or BookingProjectionStatus.Rejected
            or BookingProjectionStatus.Expired;

    public static decimal CalculatePlatformCommission(decimal grossAmount) =>
        Math.Round(Math.Max(0m, grossAmount) * PlatformCommissionRate, 0);

    public (decimal GrossRent, decimal PlatformCommission, decimal NetIncome) CalculateRevenueBreakdown()
    {
        var grossRent = Math.Max(0m, RentAmount - RefundedAmount);
        var commission = CalculatePlatformCommission(grossRent);
        var netIncome = grossRent - commission;
        return (grossRent, commission, netIncome);
    }

    public bool IsRevenueEligible() =>
        Status != BookingProjectionStatus.Cancelled
        && Status != BookingProjectionStatus.Rejected
        && Status != BookingProjectionStatus.Expired
        && (Status is BookingProjectionStatus.Paid
            or BookingProjectionStatus.InProgress
            or BookingProjectionStatus.Completed
            || PaidAmount > 0m);
}
