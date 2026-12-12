using CarRental.Modules.Users.Contracts.Enums;

namespace CarRental.Modules.Users.Contracts.Dtos;

public sealed record BookingEligibilityDto(
    bool IsEligible,
    string? IneligibilityReason,
    IReadOnlyList<LicenseClass>? VerifiedLicenseClasses = null);
