using CarRental.BuildingBlocks.Domain;

namespace CarRental.Modules.Users.Entities;

public class ExternalLogin : Entity<Guid>
{
    public UserId UserId { get; private set; }
    public string Provider { get; private set; } = string.Empty;
    public string ProviderUserId { get; private set; } = string.Empty;
    public string? Email { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private ExternalLogin() { }

    public ExternalLogin(
        Guid id,
        UserId userId,
        string provider,
        string providerUserId,
        string? email,
        DateTimeOffset createdAt)
    {
        Id = id;
        UserId = userId;
        Provider = provider.Trim().ToLowerInvariant();
        ProviderUserId = providerUserId.Trim();
        Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
        CreatedAt = createdAt;
    }
}
