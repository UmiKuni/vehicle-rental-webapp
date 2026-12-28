using CarRental.BuildingBlocks.Results;

namespace CarRental.Modules.Users.Errors;

internal static class UsersErrors
{
    public static Error InvalidEmail => Error.Validation("users.invalid_email", "Email cannot be empty.");

    public static Error InvalidPhone => Error.Validation("users.invalid_phone", "Phone number cannot be empty.");

    public static Error InvalidPassword => Error.Validation("users.invalid_password", "Password must be at least 8 characters and contain uppercase, lowercase, and digit characters.");

    public static Error Forbidden => Error.Forbidden("users.forbidden", "You are not allowed to perform this action.");

    public static Error CannotBanSelf => Error.Validation("users.cannot_ban_self", "Administrators cannot ban their own account.");

    public static Error CannotBanAdmin => Error.Conflict("users.cannot_ban_admin", "Cannot ban an administrator account.");

    public static Error BannedProfile => Error.Conflict("users.banned", "Cannot update profile of a banned user.");

    public static Error InvalidFullname => Error.Validation("users.invalid_fullname", "Full name cannot be empty.");

    public static Error BannedDocuments => Error.Conflict("users.banned", "Cannot submit documents for a banned user.");

    public static Error InvalidDocument => Error.Validation("users.invalid_document", "Storage key cannot be empty.");

    public static Error BannedOwnerOnboarding => Error.Conflict("users.banned", "Cannot onboard a banned user as owner.");

    public static Error InvalidTaxCode => Error.Validation("users.invalid_tax_code", "Tax code is required for owner onboarding.");

    public static Error InvalidOwnerTaxCode => Error.Validation("users.invalid_tax_code", "Tax code must not exceed 64 characters.");

    public static Error InvalidRoleForOwnerOnboarding => Error.Conflict("users.invalid_role_for_owner_onboarding", "Only Customer accounts can apply to become an owner.");

    public static Error AlreadyOwner => Error.Conflict("users.already_owner", "User already has the Owner role.");

    public static Error OwnerOnboardingPending => Error.Conflict("users.owner_onboarding_pending", "An owner onboarding request is already pending.");

    public static Error InvalidOwnerDocuments => Error.Validation("users.invalid_owner_documents", "Business document keys must not be empty.");

    public static Error OwnerDocumentsLimitExceeded => Error.Validation("users.owner_documents_limit_exceeded", "At most five business documents may be submitted.");

    public static Error OwnerOnboardingNotFound => Error.NotFound("users.owner_onboarding_not_found", "Owner onboarding profile not found.");

    public static Error OwnerRejectReasonRequired => Error.Validation("users.owner_reject_reason_required", "A reason must be provided when rejecting an owner onboarding request.");

    public static Error InvalidOwnerRejectReason => Error.Validation("users.invalid_owner_reject_reason", "The rejection reason must not exceed 500 characters.");

    public static Error BannedOwnerApproval => Error.Conflict("users.banned", "Cannot approve owner onboarding for a banned user.");

    public static Error NoPendingOwnerRequest => Error.Validation("users.no_pending_owner_request", "No pending owner onboarding request found.");

    public static Error DocumentNotFound => Error.NotFound("users.document_not_found", "Identity document not found.");

    public static Error RejectReasonRequired => Error.Validation("users.reject_reason_required", "A reason must be provided when rejecting a document.");

    public static Error InvalidDocumentNumber => Error.Validation("users.invalid_document_number", "National ID (CCCD) number must contain 9 to 12 digits.");

    public static Error InvalidLicenseNumber => Error.Validation("users.invalid_license_number", "Driver's license (GPLX) number must contain 12 digits.");

    public static Error InvalidLicenseClass => Error.Validation("users.invalid_license_class", "A valid driver's license class is required.");

    public static Error DocumentMissing => Error.Validation("users.document_missing", "Document image must be uploaded before submitting verification.");

    public static Error NotFound => Error.NotFound("users.not_found", "User not found");

    public static Error Duplicate => Error.Conflict("users.duplicate", "Email or phone already in use");

    public static Error CredentialsRequired => Error.Unauthorized("users.invalid_credentials", "Identifier and password required");

    public static Error InvalidCredentials => Error.Unauthorized("users.invalid_credentials", "Invalid credentials");

    public static Error BannedAccount => Error.Conflict("users.banned", "This account is unavailable");

    public static Error RefreshTokenRequired => Error.Validation("users.invalid_refresh_token", "Refresh token is required");

    public static Error RefreshTokenExpired => Error.Unauthorized("users.invalid_refresh_token", "Refresh token is invalid or expired");

    public static Error RefreshTokenNotActive => Error.Conflict("users.invalid_refresh_token", "Refresh token is no longer active.");

    public static Error RefreshTokenInvalid => Error.Unauthorized("users.invalid_refresh_token", "Refresh token is invalid");

    public static Error ActionTokenRequired => Error.Validation("users.action_token_required", "Verification or reset token is required.");

    public static Error ActionTokenInvalidOrExpired => Error.Validation("users.invalid_action_token", "The verification or reset token is invalid or has expired.");

    public static Error UnsupportedOAuthProvider => Error.Validation("users.unsupported_oauth_provider", "The specified OAuth provider is not supported.");

    public static Error InvalidOAuthToken => Error.Unauthorized("users.invalid_oauth_token", "The external OAuth token could not be validated.");

    public static Error OAuthEmailNotVerified => Error.Conflict("users.oauth_email_not_verified", "The external provider email address is not verified.");

    public static Error OAuthAccountLinkConflict => Error.Conflict("users.oauth_link_conflict", "An unverified account with this email already exists. Verify your email and link the provider from your account settings.");

    public static Error ExternalLoginAlreadyLinked => Error.Conflict("users.external_login_already_linked", "This external login provider is already linked to an account.");

    public static Error ExternalLoginNotFound => Error.NotFound("users.external_login_not_found", "The specified external login is not linked to this account.");

    public static Error CannotUnlinkLastLoginMethod => Error.Conflict("users.cannot_unlink_last_login", "Cannot unlink the only login method without a password set.");

}
