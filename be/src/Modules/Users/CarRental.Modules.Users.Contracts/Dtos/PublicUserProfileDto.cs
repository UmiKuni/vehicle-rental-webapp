namespace CarRental.Modules.Users.Contracts.Dtos;

public sealed record PublicUserProfileDto(
    Guid UserId,
    string FullName);
