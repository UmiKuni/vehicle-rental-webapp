using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Audit.Contracts;
using CarRental.Modules.Users.Contracts;
using CarRental.Modules.Users.Contracts.Dtos;
using CarRental.Modules.Users.Contracts.Enums;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace CarRental.Modules.Users.Endpoints;

public static class UsersEndpoints
{
    public static void MapUsersEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/users").WithTags("Users");

        group.MapPost("/register", async (RegisterUserDto dto, IUsersApi api, CancellationToken ct) =>
        {
            var result = await api.RegisterAsync(dto, ct);
            return result.ToCreatedHttpResult(u => $"/api/users/{u.UserId}/profile");
        })
        .WithName("RegisterUser")
        .WithSummary("Register a customer account.")
        .Produces<AuthResultDto>(StatusCodes.Status201Created)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/login", async (LoginUserDto dto, IUsersApi api, CancellationToken ct) =>
        {
            var result = await api.LoginAsync(dto, ct);
            return result.ToHttpResult();
        })
        .WithName("LoginUser")
        .WithSummary("Authenticate with an email or phone number.")
        .Produces<AuthResultDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapPost("/refresh", async (RefreshTokenDto dto, IUsersApi api, CancellationToken ct) =>
        {
            var result = await api.RefreshAsync(dto.RefreshToken, null, ct);
            return result.ToHttpResult();
        })
        .WithName("RefreshUserToken")
        .WithSummary("Rotate a refresh token and issue a new access token.")
        .Produces<AuthResultDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapPost("/logout", async (
            RefreshTokenDto dto,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var actorId = GetUserId(principal);
            var (jti, expiresAt) = ExtractTokenRevocationInfo(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "LogoutUser",
                entityName: "User",
                entityId: actorId.ToString(),
                execute: () => api.LogoutAsync(actorId, dto.RefreshToken, jti, expiresAt, ct),
                captureAfterState: () => new { LoggedOut = true },
                actorId: actorId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("LogoutUser")
        .RequireAuthorization("UnverifiedUserAllowed")
        .WithSummary("Revoke a refresh token.")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/verify-email", async (VerifyEmailDto dto, IUsersApi api, CancellationToken ct) =>
        {
            var result = await api.VerifyEmailAsync(dto, ct);
            return result.ToHttpResult();
        })
        .WithName("VerifyEmail")
        .WithSummary("Verify a user's email address using a verification token.")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapPost("/resend-verification", async (ResendVerificationEmailDto dto, IUsersApi api, CancellationToken ct) =>
        {
            var result = await api.ResendVerificationEmailAsync(dto, ct);
            return result.ToHttpResult();
        })
        .WithName("ResendVerificationEmail")
        .WithSummary("Request a new email verification link.")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapPost("/forgot-password", async (ForgotPasswordDto dto, IUsersApi api, CancellationToken ct) =>
        {
            var result = await api.ForgotPasswordAsync(dto, ct);
            return result.ToHttpResult();
        })
        .WithName("ForgotPassword")
        .WithSummary("Request a password reset email.")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapPost("/reset-password", async (ResetPasswordDto dto, IUsersApi api, CancellationToken ct) =>
        {
            var result = await api.ResetPasswordAsync(dto, ct);
            return result.ToHttpResult();
        })
        .WithName("ResetPassword")
        .WithSummary("Reset a user's password using a reset token.")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapPost("/oauth/{provider}", async (string provider, OAuthLoginDto dto, IUsersApi api, CancellationToken ct) =>
        {
            var result = await api.LoginWithOAuthAsync(provider, dto, ct);
            return result.ToHttpResult();
        })
        .WithName("OAuthLogin")
        .WithSummary("Authenticate or register using an external OAuth provider.")
        .Produces<AuthResultDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status409Conflict);

        var unverifiedAllowed = group.MapGroup(string.Empty)
            .RequireAuthorization("UnverifiedUserAllowed");

        unverifiedAllowed.MapGet("/me", async (
            ClaimsPrincipal principal,
            IUsersApi api,
            CancellationToken ct) =>
        {
            var result = await api.GetCurrentUserAsync(GetUserId(principal), ct);
            return result.ToHttpResult();
        })
        .WithName("GetCurrentUser")
        .WithSummary("Get the authenticated user profile and identity.")
        .Produces<CurrentUserDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status404NotFound);

        unverifiedAllowed.MapPost("/me/oauth/{provider}", async (
            string provider,
            OAuthLoginDto dto,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var actorId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "LinkOAuthProvider",
                entityName: "User",
                entityId: actorId.ToString(),
                execute: () => api.LinkOAuthProviderAsync(actorId, provider, dto, ct),
                captureAfterState: () => new { Provider = provider },
                actorId: actorId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("LinkMyOAuthProvider")
        .WithSummary("Link an external OAuth provider to the current user account.")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status409Conflict);

        unverifiedAllowed.MapDelete("/me/oauth/{provider}", async (
            string provider,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var actorId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "UnlinkOAuthProvider",
                entityName: "User",
                entityId: actorId.ToString(),
                execute: () => api.UnlinkOAuthProviderAsync(actorId, provider, ct),
                captureAfterState: () => new { Provider = provider, Unlinked = true },
                actorId: actorId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("UnlinkMyOAuthProvider")
        .WithSummary("Unlink an external OAuth provider from the current user account.")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

        unverifiedAllowed.MapGet("/me/verification-status", async (
            ClaimsPrincipal principal,
            IUsersApi api,
            CancellationToken ct) =>
        {
            var result = await api.GetVerificationStatusAsync(GetUserId(principal), ct);
            return result.ToHttpResult();
        })
        .WithName("GetMyVerificationStatus")
        .WithSummary("Get the current user's citizen ID and driver's license verification status.")
        .Produces<UserVerificationStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status404NotFound);

        unverifiedAllowed.MapGet("/{userId:guid}/verification-status", async (
            Guid userId,
            ClaimsPrincipal principal,
            IUsersApi api,
            CancellationToken ct) =>
        {
            if (userId != GetUserId(principal) && !principal.IsInRole("Admin"))
                return Results.Forbid();

            var result = await api.GetVerificationStatusAsync(userId, ct);
            return result.ToHttpResult();
        })
        .WithName("GetUserVerificationStatus")
        .WithSummary("Get a user's citizen ID and driver's license verification status.")
        .Produces<UserVerificationStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound);

        unverifiedAllowed.MapPost("/me/verify-id", async (
            VerifyIdDocumentDto? dto,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var actorId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "VerifyIdentityDocument",
                entityName: "User",
                getEntityId: _ => actorId.ToString(),
                execute: () => api.VerifyIdAsync(actorId, dto, ct),
                captureBeforeState: async () => (await api.GetVerificationStatusAsync(actorId, ct)).Value,
                captureAfterState: res => new { res.IsIdVerified, res.IsVerified },
                actorId: actorId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("VerifyMyId")
        .WithSummary("Submit the current user's citizen ID (CCCD) for administrator review.")
        .Produces<UserVerificationStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

        unverifiedAllowed.MapPost("/{userId:guid}/verify-id", async (
            Guid userId,
            VerifyIdDocumentDto? dto,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var actorId = GetUserId(principal);
            if (userId != actorId && !principal.IsInRole("Admin"))
                return Results.Forbid();

            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "VerifyIdentityDocument",
                entityName: "User",
                getEntityId: _ => userId.ToString(),
                execute: () => api.VerifyIdAsync(userId, dto, ct),
                captureBeforeState: async () => (await api.GetVerificationStatusAsync(userId, ct)).Value,
                captureAfterState: res => new { res.IsIdVerified, res.IsVerified },
                actorId: actorId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("VerifyUserId")
        .WithSummary("Submit a user's citizen ID (CCCD) for administrator review.")
        .Produces<UserVerificationStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

        unverifiedAllowed.MapPost("/me/verify-driver-license", async (
            VerifyDriverLicenseDto? dto,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var actorId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "VerifyDriverLicense",
                entityName: "User",
                getEntityId: _ => actorId.ToString(),
                execute: () => api.VerifyDriverLicenseAsync(actorId, dto, ct),
                captureBeforeState: async () => (await api.GetVerificationStatusAsync(actorId, ct)).Value,
                captureAfterState: res => new { res.IsDriverLicenseVerified, res.IsVerified },
                actorId: actorId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("VerifyMyDriverLicense")
        .WithSummary("Submit the current user's driver's license (GPLX) for administrator review.")
        .Produces<UserVerificationStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

        unverifiedAllowed.MapPost("/me/documents/{type}", async (
        DocumentType type,
        LicenseClass? licenseClass,
        IFormFile file,
        ClaimsPrincipal principal,
        IUsersApi api,
        IAuditRecorder auditRecorder,
        CancellationToken ct) =>
        {
            var actorId = GetUserId(principal);
            await using var stream = file.OpenReadStream();
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "UploadIdentityDocument",
                entityName: "User",
                getEntityId: _ => actorId.ToString(),
                execute: () => api.UploadIdentityDocumentAsync(
                    actorId,
                    type,
                    stream,
                    file.FileName,
                    file.ContentType,
                    licenseClass,
                    ct),
                captureBeforeState: async () => (await api.GetVerificationStatusAsync(actorId, ct)).Value,
                captureAfterState: _ => new { DocumentType = type.ToString(), LicenseClass = licenseClass?.ToString(), FileName = file.FileName },
                actorId: actorId,
                ct: ct);
            return result.ToHttpResult();
        })
        .DisableAntiforgery()
        .WithName("UploadMyIdentityDocument")
        .WithSummary("Upload a private citizen ID or driver's license document.")
        .Produces<UserVerificationStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized);

        unverifiedAllowed.MapPost("/me/owner-onboarding", async (
            [FromForm] string taxCode,
            IFormFileCollection files,
            ClaimsPrincipal principal,
            HttpResponse response,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            response.Headers.CacheControl = "no-store";
            var actorId = GetUserId(principal);
            var documents = files
                .Select(file => new OwnerDocumentUpload(
                    file.OpenReadStream(),
                    file.FileName,
                    file.ContentType))
                .ToList();

            try
            {
                var result = await auditRecorder.ExecuteWithAuditAsync(
                    action: "SubmitOwnerOnboarding",
                    entityName: "OwnerOnboarding",
                    getEntityId: status => status.UserId.ToString(),
                    execute: () => api.SubmitOwnerOnboardingAsync(actorId, taxCode, documents, ct),
                    captureBeforeState: async () =>
                    {
                        var current = await api.GetOwnerOnboardingStatusAsync(actorId, ct);
                        return current.IsSuccess
                            ? new { ApprovalStatus = current.Value.ApprovalStatus.ToString() }
                            : null;
                    },
                    captureAfterState: status => new
                    {
                        ApprovalStatus = status.ApprovalStatus.ToString(),
                        DocumentCount = status.Documents.Count
                    },
                    actorId: actorId,
                    ct: ct);
                return result.ToHttpResult();
            }
            finally
            {
                foreach (var document in documents)
                    await document.Content.DisposeAsync();
            }
        })
        .DisableAntiforgery()
        .WithName("SubmitOwnerOnboarding")
        .WithSummary("Submit or resubmit the current customer's owner onboarding application.")
        .Produces<OwnerOnboardingStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status409Conflict);

        unverifiedAllowed.MapGet("/me/owner-onboarding", async (
            ClaimsPrincipal principal,
            HttpResponse response,
            IUsersApi api,
            CancellationToken ct) =>
        {
            response.Headers.CacheControl = "no-store";
            var result = await api.GetOwnerOnboardingStatusAsync(GetUserId(principal), ct);
            return result.ToHttpResult();
        })
        .WithName("GetMyOwnerOnboarding")
        .WithSummary("Get the current user's owner onboarding status and private document links.")
        .Produces<OwnerOnboardingStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status404NotFound);

        unverifiedAllowed.MapPost("/{userId:guid}/verify-driver-license", async (
            Guid userId,
            VerifyDriverLicenseDto? dto,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var actorId = GetUserId(principal);
            if (userId != actorId && !principal.IsInRole("Admin"))
                return Results.Forbid();

            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "VerifyDriverLicense",
                entityName: "User",
                getEntityId: _ => userId.ToString(),
                execute: () => api.VerifyDriverLicenseAsync(userId, dto, ct),
                captureBeforeState: async () => (await api.GetVerificationStatusAsync(userId, ct)).Value,
                captureAfterState: res => new { res.IsDriverLicenseVerified, res.IsVerified },
                actorId: actorId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("VerifyUserDriverLicense")
        .WithSummary("Submit a user's driver's license (GPLX) for administrator review.")
        .Produces<UserVerificationStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

        unverifiedAllowed.MapPut("/{userId:guid}/profile", async (
            Guid userId,
            UpdateProfileDto dto,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var actorId = GetUserId(principal);
            if (userId != actorId && !principal.IsInRole(UserRole.Admin.ToString()))
                return Results.Forbid();

            if (userId == actorId)
            {
                var selfUpdate = await api.UpdateProfileAsync(userId, dto, ct);
                return selfUpdate.ToHttpResult();
            }

            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "AdminUpdateUserProfile",
                entityName: "User",
                entityId: userId.ToString(),
                execute: () => api.UpdateProfileAsync(userId, dto, ct),
                captureBeforeState: async () => (await api.GetProfileAsync(userId, ct)).Value,
                captureAfterState: () => new { dto.FullName, dto.Address },
                actorId: actorId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("UpdateUserProfile")
        .WithSummary("Update the current user's profile, or another user's profile as an administrator.")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        unverifiedAllowed.MapGet("/{userId:guid}/profile", async (
            Guid userId,
            ClaimsPrincipal principal,
            IUsersApi api,
            CancellationToken ct) =>
        {
            if (userId != GetUserId(principal) && !principal.IsInRole("Admin"))
                return Results.Forbid();

            var result = await api.GetProfileAsync(userId, ct);
            return result.ToHttpResult();
        })
        .WithName("GetUserProfile")
        .Produces<UserProfileDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound);

        unverifiedAllowed.MapGet("/{userId:guid}/public-profile", async (
            Guid userId,
            IUsersApi api,
            CancellationToken ct) =>
        {
            var result = await api.GetPublicProfileAsync(userId, ct);
            return result.ToHttpResult();
        })
        .WithName("GetPublicUserProfile")
        .WithSummary("Get another user's public profile.")
        .Produces<PublicUserProfileDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status404NotFound);

        var authenticated = group.MapGroup(string.Empty)
            .RequireAuthorization("AuthenticatedUser");

        authenticated.MapGet("/eligibility/{userId:guid}", async (
            Guid userId,
            ClaimsPrincipal principal,
            IUsersApi api,
            CancellationToken ct) =>
        {
            if (userId != GetUserId(principal) && !principal.IsInRole("Admin"))
                return Results.Forbid();

            var result = await api.GetBookingEligibilityAsync(userId, ct);
            return result.ToHttpResult();
        })
        .WithName("GetBookingEligibility")
        .Produces<BookingEligibilityDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        authenticated.MapGet("/contact/{userId:guid}", async (
            Guid userId,
            ClaimsPrincipal principal,
            IUsersApi api,
            CancellationToken ct) =>
        {
            if (userId != GetUserId(principal) && !principal.IsInRole("Admin"))
                return Results.Forbid();

            var result = await api.GetContactAsync(userId, ct);
            return result.ToHttpResult();
        })
        .WithName("GetUserContact")
        .Produces<UserContactDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status404NotFound);

        var admin = group.MapGroup(string.Empty)
            .RequireAuthorization("AdminOnly");

        admin.MapGet("/", async (
            IUsersApi api,
            int page = 1,
            int pageSize = 10,
            string? search = null,
            string? role = null,
            string? status = null,
            CancellationToken ct = default) =>
        {
            var result = await api.GetAllUsersAsync(page, pageSize, search, role, status, ct);
            return result.ToHttpResult();
        })
        .WithName("AdminGetAllUsers")
        .WithSummary("Get all users (paginated, Admin only) (mock).")
        .Produces<PagedResult<AdminUserDto>>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden);

        admin.MapGet("/owner-onboarding/pending", async (
            int? page,
            int? pageSize,
            HttpResponse response,
            IUsersApi api,
            CancellationToken ct) =>
        {
            response.Headers.CacheControl = "no-store";
            var result = await api.GetPendingOwnerOnboardingsAsync(page ?? 1, pageSize ?? 20, ct);
            return result.ToHttpResult();
        })
        .WithName("GetPendingOwnerOnboardings")
        .WithSummary("List pending owner onboarding applications for administrator review.")
        .Produces<PagedResult<PendingOwnerOnboardingDto>>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden);

        admin.MapPut("/{userId:guid}/owner-onboarding/review", async (
            Guid userId,
            ReviewOwnerOnboardingDto dto,
            ClaimsPrincipal principal,
            HttpResponse response,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            response.Headers.CacheControl = "no-store";
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "ReviewOwnerOnboarding",
                entityName: "OwnerOnboarding",
                getEntityId: status => status.UserId.ToString(),
                execute: () => api.ReviewOwnerOnboardingAsync(userId, adminId, dto, ct),
                captureBeforeState: async () =>
                {
                    var current = await api.GetOwnerOnboardingStatusAsync(userId, ct);
                    return current.IsSuccess
                        ? new { ApprovalStatus = current.Value.ApprovalStatus.ToString() }
                        : null;
                },
                captureAfterState: status => new
                {
                    ApprovalStatus = status.ApprovalStatus.ToString(),
                    DocumentCount = status.Documents.Count
                },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("ReviewOwnerOnboarding")
        .WithSummary("Approve or reject an owner onboarding application.")
        .Produces<OwnerOnboardingStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

        admin.MapPut("/{userId:guid}/ban", async (
            Guid userId,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "BanUser",
                entityName: "User",
                entityId: userId.ToString(),
                execute: () => api.BanAsync(userId, adminId, ct),
                captureBeforeState: async () => (await api.GetProfileAsync(userId, ct)).Value,
                captureAfterState: () => new { Status = "Banned", BannedBy = adminId },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("BanUser")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        admin.MapPut("/{userId:guid}/unban", async (
            Guid userId,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "UnbanUser",
                entityName: "User",
                entityId: userId.ToString(),
                execute: () => api.UnbanAsync(userId, adminId, ct),
                captureBeforeState: async () => (await api.GetProfileAsync(userId, ct)).Value,
                captureAfterState: () => new { Status = "Active", UnbannedBy = adminId },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("UnbanUser")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        admin.MapGet("/verifications/pending", async (
            IUsersApi api,
            int page = 1,
            int pageSize = 20,
            CancellationToken ct = default) =>
        {
            var result = await api.GetPendingVerificationsAsync(page, pageSize, ct);
            return result.ToHttpResult();
        })
        .WithName("GetPendingVerifications")
        .WithSummary("List pending identity documents awaiting verification review (paginated, Admin only).")
        .Produces<PagedResult<PendingVerificationDto>>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden);

        admin.MapPut("/{userId:guid}/documents/{documentId:guid}/verify", async (
            Guid userId,
            Guid documentId,
            ReviewIdentityDocumentDto dto,
            ClaimsPrincipal principal,
            IUsersApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "ReviewIdentityDocument",
                entityName: "IdentityDocument",
                getEntityId: _ => documentId.ToString(),
                execute: () => api.ReviewIdentityDocumentAsync(userId, documentId, adminId, dto, ct),
                captureBeforeState: async () => (await api.GetVerificationStatusAsync(userId, ct)).Value,
                captureAfterState: res => new { res.IsIdVerified, res.IsDriverLicenseVerified, res.IsVerified },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("ReviewIdentityDocument")
        .WithSummary("Approve or reject a user's uploaded identity document (Admin only).")
        .Produces<UserVerificationStatusDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static Guid GetUserId(ClaimsPrincipal principal)
    {
        var claim = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claim, out var userId)
            ? userId
            : throw new UnauthorizedAccessException("The authenticated user identifier is invalid.");
    }

    private static (string? Jti, DateTimeOffset? ExpiresAt) ExtractTokenRevocationInfo(ClaimsPrincipal principal)
    {
        var jti = principal.FindFirstValue(JwtRegisteredClaimNames.Jti);
        DateTimeOffset? expiresAt = null;
        var expClaim = principal.FindFirstValue(JwtRegisteredClaimNames.Exp);
        if (long.TryParse(expClaim, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expSeconds))
            expiresAt = DateTimeOffset.FromUnixTimeSeconds(expSeconds);

        return (jti, expiresAt);
    }
}
