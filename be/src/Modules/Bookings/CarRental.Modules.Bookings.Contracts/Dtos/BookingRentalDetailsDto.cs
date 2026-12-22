using CarRental.Modules.Bookings.Contracts.Enums;

namespace CarRental.Modules.Bookings.Contracts.Dtos;

public sealed record BookingRentalDetailsDto(
    Guid BookingId,
    Guid CustomerId,
    Guid OwnerId,
    Guid VehicleId,
    string Status,
    DateTimeOffset StartTime,
    DateTimeOffset EndTime,
    decimal TotalRentAmount,
    decimal SecurityDepositAmount,
    string Purpose = nameof(RentalPurpose.Personal),
    string? PurposeNote = null,
    string VehicleType = "Car",
    DateTimeOffset? PaymentDeadline = null,
    Guid? PaidPaymentId = null,
    int? KmLimitPerDay = null,
    decimal? OverKmFeePerKm = null);

