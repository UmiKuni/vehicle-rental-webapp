using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json.Serialization;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Users.Contracts.Dtos;
using CarRental.Modules.Users.Errors;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace CarRental.Modules.Users.Services;

public sealed record ExternalUserIdentity(
    string Provider,
    string ProviderUserId,
    string Email,
    bool EmailVerified,
    string? FullName);

public interface IOAuthTokenValidator
{
    Task<Result<ExternalUserIdentity>> ValidateAsync(
        string provider,
        OAuthLoginDto dto,
        CancellationToken ct = default);
}

internal sealed class GoogleOAuthTokenValidator : IOAuthTokenValidator
{
    private const string GoogleMetadataAddress = "https://accounts.google.com/.well-known/openid-configuration";
    private static readonly string[] ValidIssuers = ["https://accounts.google.com", "accounts.google.com"];

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly GoogleOAuthOptions _google;
    private readonly IConfigurationManager<OpenIdConnectConfiguration> _configurationManager;

    public GoogleOAuthTokenValidator(
        IHttpClientFactory httpClientFactory,
        IOptions<OAuthOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _google = options.Value.Google;

        var httpClient = _httpClientFactory.CreateClient("Users.OAuth");
        _configurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
            GoogleMetadataAddress,
            new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever(httpClient));
    }

    public async Task<Result<ExternalUserIdentity>> ValidateAsync(
        string provider,
        OAuthLoginDto dto,
        CancellationToken ct = default)
    {
        if (!string.Equals(provider?.Trim(), "google", StringComparison.OrdinalIgnoreCase))
            return Result.Failure<ExternalUserIdentity>(UsersErrors.UnsupportedOAuthProvider);

        if (string.IsNullOrWhiteSpace(_google.ClientId))
            return Result.Failure<ExternalUserIdentity>(UsersErrors.InvalidOAuthToken);

        var idToken = dto.IdToken;
        if (string.IsNullOrWhiteSpace(idToken) && !string.IsNullOrWhiteSpace(dto.Code))
        {
            var exchangeResult = await ExchangeCodeForIdTokenAsync(dto, ct);
            if (exchangeResult.IsFailure)
                return Result.Failure<ExternalUserIdentity>(exchangeResult.Error);

            idToken = exchangeResult.Value;
        }

        if (string.IsNullOrWhiteSpace(idToken))
            return Result.Failure<ExternalUserIdentity>(UsersErrors.InvalidOAuthToken);

        try
        {
            var oidcConfig = await _configurationManager.GetConfigurationAsync(ct);
            var validationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuers = ValidIssuers,
                ValidateAudience = true,
                ValidAudience = _google.ClientId,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                IssuerSigningKeys = oidcConfig.SigningKeys,
                ClockSkew = TimeSpan.FromMinutes(2)
            };

            var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
            var principal = handler.ValidateToken(idToken, validationParameters, out _);

            var sub = principal.FindFirstValue("sub");
            var email = principal.FindFirstValue("email");
            if (string.IsNullOrWhiteSpace(sub) || string.IsNullOrWhiteSpace(email))
                return Result.Failure<ExternalUserIdentity>(UsersErrors.InvalidOAuthToken);

            var emailVerifiedClaim = principal.FindFirstValue("email_verified");
            var emailVerified = string.Equals(emailVerifiedClaim, "true", StringComparison.OrdinalIgnoreCase);
            var fullName = principal.FindFirstValue("name");

            return Result.Success(new ExternalUserIdentity(
                "google",
                sub,
                email.Trim().ToLowerInvariant(),
                emailVerified,
                fullName));
        }
        catch (SecurityTokenException)
        {
            return Result.Failure<ExternalUserIdentity>(UsersErrors.InvalidOAuthToken);
        }
        catch (ArgumentException)
        {
            return Result.Failure<ExternalUserIdentity>(UsersErrors.InvalidOAuthToken);
        }
    }

    private async Task<Result<string>> ExchangeCodeForIdTokenAsync(OAuthLoginDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_google.ClientSecret) ||
            string.IsNullOrWhiteSpace(dto.RedirectUri))
            return Result.Failure<string>(UsersErrors.InvalidOAuthToken);

        if (_google.AllowedRedirectUris.Length == 0 ||
            !_google.AllowedRedirectUris.Contains(dto.RedirectUri, StringComparer.OrdinalIgnoreCase))
            return Result.Failure<string>(UsersErrors.InvalidOAuthToken);

        var form = new Dictionary<string, string>
        {
            ["code"] = dto.Code!,
            ["client_id"] = _google.ClientId,
            ["client_secret"] = _google.ClientSecret,
            ["redirect_uri"] = dto.RedirectUri,
            ["grant_type"] = "authorization_code"
        };

        if (!string.IsNullOrWhiteSpace(dto.CodeVerifier))
            form["code_verifier"] = dto.CodeVerifier;

        var client = _httpClientFactory.CreateClient("Users.OAuth");
        using var response = await client.PostAsync(
            "https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(form),
            ct);

        if (!response.IsSuccessStatusCode)
            return Result.Failure<string>(UsersErrors.InvalidOAuthToken);

        var tokenPayload = await response.Content.ReadFromJsonAsync<GoogleTokenExchangeResponse>(ct);
        if (string.IsNullOrWhiteSpace(tokenPayload?.IdToken))
            return Result.Failure<string>(UsersErrors.InvalidOAuthToken);

        return Result.Success(tokenPayload.IdToken);
    }

    private sealed class GoogleTokenExchangeResponse
    {
        [JsonPropertyName("id_token")]
        public string? IdToken { get; set; }
    }
}
