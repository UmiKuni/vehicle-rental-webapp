using CarRental.BuildingBlocks.Domain;

namespace CarRental.Modules.Users.Entities;

public enum UserActionTokenType
{
    EmailVerification = 1,
    PasswordReset = 2
}

public class UserActionToken : Entity<Guid>
{
    public UserId UserId { get; private set; }
    public UserActionTokenType Type { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? UsedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsActiveAt(DateTimeOffset now) => UsedAt is null && now < ExpiresAt;

    private UserActionToken() { }

    public UserActionToken(
        Guid id,
        UserId userId,
        UserActionTokenType type,
        string tokenHash,
        DateTimeOffset expiresAt,
        DateTimeOffset createdAt)
    {
        Id = id;
        UserId = userId;
        Type = type;
        TokenHash = tokenHash;
        ExpiresAt = expiresAt;
        CreatedAt = createdAt;
        UsedAt = null;
    }

    public void MarkUsed(DateTimeOffset usedAt)
    {
        UsedAt ??= usedAt;
    }
}
