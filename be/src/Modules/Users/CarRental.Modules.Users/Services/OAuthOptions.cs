namespace CarRental.Modules.Users.Services;

public sealed class OAuthOptions
{
    public const string SectionName = "OAuth";

    public GoogleOAuthOptions Google { get; set; } = new();
}

public sealed class GoogleOAuthOptions
{
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string[] AllowedRedirectUris { get; set; } = [];
}
