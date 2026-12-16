using CarRental.BuildingBlocks.Messaging;

namespace CarRental.Modules.Users.Contracts.Events;

public sealed record EmailVerificationRequestedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid UserId,
    string Email,
    string FullName,
    string VerificationToken,
    DateTimeOffset ExpiresAt) : IntegrationEvent(EventId, OccurredAt);

public sealed record PasswordResetRequestedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid UserId,
    string Email,
    string FullName,
    string ResetToken,
    DateTimeOffset ExpiresAt) : IntegrationEvent(EventId, OccurredAt);
