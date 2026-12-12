using CarRental.BuildingBlocks.Domain.ValueObjects;

namespace CarRental.Modules.Bookings.Entities;

internal readonly record struct CancellationOutcome(
    Money TotalPaid,
    Money PenaltyAmount,
    Money RefundableAmount,
    string EffectiveReason);
