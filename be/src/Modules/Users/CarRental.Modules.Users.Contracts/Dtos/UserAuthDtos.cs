using System;

namespace CarRental.Modules.Users.Contracts.Dtos;

/// <summary>Credentials used to register a customer account.</summary>
public sealed record RegisterUserDto(
    string Email,
    string Phone,
    string Password,
    string FullName);

/// <summary>Credentials used to authenticate by email or phone.</summary>
public sealed record LoginUserDto(
    string Identifier, // email or phone
    string Password);

/// <summary>Access and refresh tokens issued to an authenticated user.</summary>
public sealed record AuthResultDto(
    Guid UserId,
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);

/// <summary>A refresh token used to obtain a new access-token pair.</summary>
public sealed record RefreshTokenDto(string RefreshToken);

/// <summary>The authenticated user profile and identity.</summary>
public sealed record CurrentUserDto(
    Guid UserId,
    string Email,
    string Phone,
    string FullName,
    string Address,
    string Role,
    bool IsIdVerified = false,
    bool IsDriverLicenseVerified = false,
    bool IsVerified = false,
    bool EmailVerified = false,
    bool HasPassword = true,
    string Status = "Active");

/// <summary>Profile fields to update for a user.</summary>
public sealed record UpdateProfileDto(
    string FullName,
    string Address);

/// <summary>Token submitted to verify a user's email address.</summary>
public sealed record VerifyEmailDto(string Token);

/// <summary>Email address requesting a new email verification link.</summary>
public sealed record ResendVerificationEmailDto(string Email);

/// <summary>Email address requesting a password reset link.</summary>
public sealed record ForgotPasswordDto(string Email);

/// <summary>Token and new password submitted to complete a password reset.</summary>
public sealed record ResetPasswordDto(string Token, string NewPassword);

/// <summary>External OAuth credentials (ID token or authorization code) used to authenticate or link an account.</summary>
public sealed record OAuthLoginDto(
    string? IdToken = null,
    string? Code = null,
    string? RedirectUri = null,
    string? CodeVerifier = null);
