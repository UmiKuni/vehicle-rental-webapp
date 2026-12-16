using System.Net.Http.Json;
using System.Text.Json.Serialization;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Users.Contracts.Dtos;
using CarRental.Modules.Users.Errors;
using Microsoft.Extensions.Options;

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

internal sealed class GoogleOAuthTokenValidator(
    IHttpClientFactory httpClientFactory,
    IOptions<OAuthOptions> options) : IOAuthTokenValidator
{
    private readonly GoogleOAuthOptions _google = options.Value.Google;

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

        var client = httpClientFactory.CreateClient("Users.OAuth");
        using var response = await client.GetAsync(
            $"https://oauth2.googleapis.com/tokeninfo?id_token={Uri.EscapeDataString(idToken)}",
            ct);

        if (!response.IsSuccessStatusCode)
            return Result.Failure<ExternalUserIdentity>(UsersErrors.InvalidOAuthToken);

        var payload = await response.Content.ReadFromJsonAsync<GoogleTokenInfoResponse>(ct);
        if (payload is null ||
            string.IsNullOrWhiteSpace(payload.Sub) ||
            string.IsNullOrWhiteSpace(payload.Email) ||
            !string.Equals(payload.Aud, _google.ClientId, StringComparison.Ordinal))
        {
            return Result.Failure<ExternalUserIdentity>(UsersErrors.InvalidOAuthToken);
        }

        var emailVerified = string.Equals(payload.EmailVerified, "true", StringComparison.OrdinalIgnoreCase);
        return Result.Success(new ExternalUserIdentity(
            "google",
            payload.Sub,
            payload.Email.Trim().ToLowerInvariant(),
            emailVerified,
            payload.Name));
    }

    private async Task<Result<string>> ExchangeCodeForIdTokenAsync(OAuthLoginDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_google.ClientSecret) ||
            string.IsNullOrWhiteSpace(dto.RedirectUri))
            return Result.Failure<string>(UsersErrors.InvalidOAuthToken);

        if (_google.AllowedRedirectUris.Length > 0 &&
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

        var client = httpClientFactory.CreateClient("Users.OAuth");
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

    private sealed class GoogleTokenInfoResponse
    {
        [JsonPropertyName("sub")]
        public string? Sub { get; set; }

        [JsonPropertyName("email")]
        public string? Email { get; set; }

        [JsonPropertyName("email_verified")]
        public string? EmailVerified { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("aud")]
        public string? Aud { get; set; }
    }

    private sealed class GoogleTokenExchangeResponse
    {
        [JsonPropertyName("id_token")]
        public string? IdToken { get; set; }
    }
}
