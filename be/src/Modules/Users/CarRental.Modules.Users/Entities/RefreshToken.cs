using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Users.Errors;

namespace CarRental.Modules.Users.Entities;

public class RefreshToken : Entity<Guid>
{
    public UserId UserId { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public Guid? ReplacedByTokenId { get; private set; }
    public string? DeviceInfo { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsActiveAt(DateTimeOffset now) => RevokedAt == null && now < ExpiresAt;

    private RefreshToken() { }

    public RefreshToken(
        Guid id,
        UserId userId,
        string tokenHash,
        DateTimeOffset expiresAt,
        string? deviceInfo,
        DateTimeOffset createdAt)
    {
        Id = id;
        UserId = userId;
        TokenHash = tokenHash;
        ExpiresAt = expiresAt;
        DeviceInfo = deviceInfo;
        CreatedAt = createdAt;
        RevokedAt = null;
        ReplacedByTokenId = null;
    }

    public Result Revoke(Guid? replacedByTokenId, DateTimeOffset revokedAt)
    {
        if (!IsActiveAt(revokedAt))
            return Result.Failure(UsersErrors.RefreshTokenNotActive);

        RevokedAt = revokedAt;
        ReplacedByTokenId = replacedByTokenId;
        return Result.Success();
    }
}
