using CarRental.Modules.Users.Errors;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Users.Contracts.Dtos;
using CarRental.Modules.Users.Contracts.Enums;

namespace CarRental.Modules.Users.Entities;

public class User : AggregateRoot<UserId>
{
    private readonly List<IdentityDocument> _identityDocuments = new();
    private readonly List<ExternalLogin> _externalLogins = new();

    public string Email { get; private set; } = string.Empty;
    public string? Phone { get; private set; }
    public string? PasswordHash { get; private set; }
    public bool EmailVerified { get; private set; }
    public DateTimeOffset? EmailVerifiedAt { get; private set; }
    public UserRole Role { get; private set; }
    public UserStatus Status { get; private set; }

    public bool HasPassword => !string.IsNullOrWhiteSpace(PasswordHash);

    public CustomerProfile? CustomerProfile { get; private set; }
    public OwnerProfile? OwnerProfile { get; private set; }
    public IReadOnlyCollection<IdentityDocument> IdentityDocuments => _identityDocuments.AsReadOnly();
    public IReadOnlyCollection<ExternalLogin> ExternalLogins => _externalLogins.AsReadOnly();

    public bool IsIdVerified => _identityDocuments.Any(
        d => d.Type == DocumentType.CCCD && d.VerificationStatus == DocumentVerificationStatus.Verified);

    public bool IsDriverLicenseVerified => _identityDocuments.Any(
        d => d.Type == DocumentType.GPLX && d.VerificationStatus == DocumentVerificationStatus.Verified);

    public bool IsVerified => IsVerifiedFor(Role, IsIdVerified, IsDriverLicenseVerified);

    public static bool IsVerifiedFor(UserRole role, bool isIdVerified, bool isDriverLicenseVerified) =>
        role == UserRole.Admin || (isIdVerified && isDriverLicenseVerified);

    private User() { }

    private User(UserId id, string email, string? phone, string? passwordHash, bool emailVerified = false, DateTimeOffset? emailVerifiedAt = null)
    {
        Id = id;
        Email = email.Trim().ToLowerInvariant();
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        PasswordHash = string.IsNullOrWhiteSpace(passwordHash) ? null : passwordHash;
        EmailVerified = emailVerified;
        EmailVerifiedAt = emailVerifiedAt;
        Role = UserRole.Customer;
        Status = UserStatus.Active;
    }

    public static Result<User> Register(string email, string phone, string passwordHash)
    {
        var contactValidation = ValidateRegistrationContact(email, phone);
        if (contactValidation.IsFailure)
            return Result.Failure<User>(contactValidation.Error);

        if (string.IsNullOrWhiteSpace(passwordHash))
            return Result.Failure<User>(UsersErrors.InvalidPassword);

        return Result.Success(new User(UserId.New(), email, phone, passwordHash));
    }

    public static Result ValidateRegistrationContact(string email, string phone)
    {
        if (string.IsNullOrWhiteSpace(email))
            return Result.Failure(UsersErrors.InvalidEmail);

        var trimmedEmail = email.Trim();
        if (trimmedEmail.Contains(' ', StringComparison.Ordinal) ||
            !System.Net.Mail.MailAddress.TryCreate(trimmedEmail, out var mailAddress) ||
            !mailAddress.Host.Contains('.', StringComparison.Ordinal))
        {
            return Result.Failure(UsersErrors.InvalidEmail);
        }

        if (string.IsNullOrWhiteSpace(phone))
            return Result.Failure(UsersErrors.InvalidPhone);

        var phoneResult = PhoneNumber.Create(phone);
        if (phoneResult.IsFailure)
            return Result.Failure(phoneResult.Error);

        return Result.Success();
    }

    public static Result ValidatePasswordStrength(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            return Result.Failure(UsersErrors.InvalidPassword);

        var hasUpper = password.Any(char.IsUpper);
        var hasLower = password.Any(char.IsLower);
        var hasDigit = password.Any(char.IsDigit);

        return hasUpper && hasLower && hasDigit
            ? Result.Success()
            : Result.Failure(UsersErrors.InvalidPassword);
    }

    public static Result<User> RegisterExternal(
        string email,
        string? fullName,
        bool emailVerified,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(email))
            return Result.Failure<User>(UsersErrors.InvalidEmail);

        var user = new User(
            UserId.New(),
            email,
            phone: null,
            passwordHash: null,
            emailVerified: emailVerified,
            emailVerifiedAt: emailVerified ? now : null);

        if (!string.IsNullOrWhiteSpace(fullName))
        {
            user.CustomerProfile = new CustomerProfile(user.Id, fullName.Trim(), string.Empty);
        }

        return Result.Success(user);
    }

    public static Result<User> RegisterAdmin(string email, string phone, string passwordHash)
    {
        var result = Register(email, phone, passwordHash);
        if (result.IsFailure)
            return result;

        result.Value.Role = UserRole.Admin;
        return result;
    }

    public Result MarkEmailVerified(DateTimeOffset verifiedAt)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedAccount);

        if (!EmailVerified)
        {
            EmailVerified = true;
            EmailVerifiedAt = verifiedAt;
        }

        return Result.Success();
    }

    public Result SetPassword(string passwordHash)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedAccount);

        if (string.IsNullOrWhiteSpace(passwordHash))
            return Result.Failure(UsersErrors.InvalidPassword);

        PasswordHash = passwordHash;
        return Result.Success();
    }

    public Result<ExternalLogin> LinkExternalLogin(string provider, string providerUserId, string? email, DateTimeOffset now)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure<ExternalLogin>(UsersErrors.BannedAccount);

        var normalizedProvider = provider.Trim().ToLowerInvariant();
        if (_externalLogins.Any(x => x.Provider == normalizedProvider))
            return Result.Failure<ExternalLogin>(UsersErrors.ExternalLoginAlreadyLinked);

        var login = new ExternalLogin(Guid.CreateVersion7(), Id, normalizedProvider, providerUserId, email, now);
        _externalLogins.Add(login);
        return Result.Success(login);
    }

    public Result UnlinkExternalLogin(string provider)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedAccount);

        var normalizedProvider = provider.Trim().ToLowerInvariant();
        var existing = _externalLogins.FirstOrDefault(x => x.Provider == normalizedProvider);
        if (existing is null)
            return Result.Failure(UsersErrors.ExternalLoginNotFound);

        if (!HasPassword && _externalLogins.Count <= 1)
            return Result.Failure(UsersErrors.CannotUnlinkLastLoginMethod);

        _externalLogins.Remove(existing);
        return Result.Success();
    }

    public Result UpdateProfile(string fullName, string address)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedProfile);

        if (string.IsNullOrWhiteSpace(fullName))
            return Result.Failure(UsersErrors.InvalidFullname);

        if (CustomerProfile == null)
        {
            CustomerProfile = new CustomerProfile(Id, fullName.Trim(), address?.Trim() ?? string.Empty);
        }
        else
        {
            CustomerProfile.Update(fullName.Trim(), address?.Trim() ?? string.Empty);
        }

        return Result.Success();
    }

    public Result UpdateVerificationProfile(string? fullName, string? address)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedProfile);

        if (string.IsNullOrWhiteSpace(fullName) && CustomerProfile is not null)
            return Result.Success();

        var resolvedFullName = string.IsNullOrWhiteSpace(fullName)
            ? "Verified Customer"
            : fullName.Trim();
        var resolvedAddress = address ?? CustomerProfile?.Address ?? string.Empty;

        return UpdateProfile(resolvedFullName, resolvedAddress);
    }

    public Result AddIdentityDocument(DocumentType type, string storageKey, LicenseClass? licenseClass = null)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedDocuments);

        if (string.IsNullOrWhiteSpace(storageKey))
            return Result.Failure(UsersErrors.InvalidDocument);

        if (type == DocumentType.GPLX && licenseClass.HasValue && !Enum.IsDefined(licenseClass.Value))
            return Result.Failure(UsersErrors.InvalidLicenseClass);

        var normalizedKey = storageKey.Trim();
        var effectiveClass = type == DocumentType.GPLX ? licenseClass : null;
        var existing = FindMatchingDocument(type, effectiveClass);
        if (existing is null)
        {
            _identityDocuments.Add(new IdentityDocument(Guid.CreateVersion7(), Id, type, normalizedKey, effectiveClass));
        }
        else
        {
            existing.UpdateStorageKey(normalizedKey);
        }

        return Result.Success();
    }

    public Result SubmitIdentityDocument(
        DocumentType type,
        string? storageKey,
        LicenseClass? licenseClass = null,
        string? documentNumber = null)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedDocuments);

        if (type == DocumentType.GPLX && licenseClass.HasValue && !Enum.IsDefined(licenseClass.Value))
            return Result.Failure(UsersErrors.InvalidLicenseClass);

        var effectiveClass = type == DocumentType.GPLX ? licenseClass : null;
        var normalizedNumber = string.IsNullOrWhiteSpace(documentNumber) ? null : documentNumber.Trim();

        if (!string.IsNullOrWhiteSpace(storageKey))
        {
            var normalizedKey = storageKey.Trim();
            if (type == DocumentType.GPLX && effectiveClass.HasValue)
            {
                var exactMatch = _identityDocuments.FirstOrDefault(d => d.Type == DocumentType.GPLX && d.LicenseClass == effectiveClass);
                if (exactMatch is not null)
                {
                    exactMatch.UpdateStorageKey(normalizedKey, normalizedNumber);
                    return Result.Success();
                }

                var unclassified = _identityDocuments.FirstOrDefault(d => d.Type == DocumentType.GPLX && d.LicenseClass == null);
                if (unclassified is not null)
                {
                    unclassified.UpdateStorageKeyAndLicenseClass(normalizedKey, effectiveClass, normalizedNumber);
                    return Result.Success();
                }

                _identityDocuments.Add(new IdentityDocument(Guid.CreateVersion7(), Id, DocumentType.GPLX, normalizedKey, effectiveClass, normalizedNumber));
                return Result.Success();
            }

            var addResult = AddIdentityDocument(type, normalizedKey, effectiveClass);
            if (addResult.IsSuccess && normalizedNumber is not null)
            {
                FindMatchingDocument(type, effectiveClass)?.UpdateDocumentNumber(normalizedNumber);
            }
            return addResult;
        }

        if (type == DocumentType.GPLX && effectiveClass.HasValue)
        {
            var exactMatch = _identityDocuments.FirstOrDefault(d => d.Type == DocumentType.GPLX && d.LicenseClass == effectiveClass);
            if (exactMatch is not null)
            {
                if (exactMatch.VerificationStatus == DocumentVerificationStatus.Rejected)
                    return Result.Failure(UsersErrors.DocumentMissing);

                if (normalizedNumber is not null)
                    exactMatch.UpdateDocumentNumber(normalizedNumber);
                return Result.Success();
            }

            var unclassified = _identityDocuments.FirstOrDefault(d => d.Type == DocumentType.GPLX && d.LicenseClass == null);
            if (unclassified is not null)
            {
                if (unclassified.VerificationStatus == DocumentVerificationStatus.Rejected)
                    return Result.Failure(UsersErrors.DocumentMissing);

                unclassified.SetLicenseClass(effectiveClass);
                if (normalizedNumber is not null)
                    unclassified.UpdateDocumentNumber(normalizedNumber);
                return Result.Success();
            }

            return Result.Failure(UsersErrors.DocumentMissing);
        }

        var existingDoc = _identityDocuments.FirstOrDefault(document => document.Type == type);
        if (existingDoc is null || existingDoc.VerificationStatus == DocumentVerificationStatus.Rejected)
            return Result.Failure(UsersErrors.DocumentMissing);

        if (normalizedNumber is not null)
            existingDoc.UpdateDocumentNumber(normalizedNumber);

        return Result.Success();
    }

    public Result VerifyDocumentByTypeMock(DocumentType type, string? storageKey = null, LicenseClass? licenseClass = null)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedDocuments);

        if (type == DocumentType.GPLX && licenseClass.HasValue && !Enum.IsDefined(licenseClass.Value))
            return Result.Failure(UsersErrors.InvalidLicenseClass);

        var effectiveClass = type == DocumentType.GPLX ? licenseClass : null;
        var effectiveKey = string.IsNullOrWhiteSpace(storageKey)
            ? effectiveClass.HasValue
                ? $"mock/{type.ToString().ToLowerInvariant()}/{effectiveClass.Value.ToString().ToLowerInvariant()}/{Id.Value:N}.jpg"
                : $"mock/{type.ToString().ToLowerInvariant()}/{Id.Value:N}.jpg"
            : storageKey.Trim();

        var existing = FindMatchingDocument(type, effectiveClass);
        if (existing is null)
        {
            var doc = new IdentityDocument(Guid.CreateVersion7(), Id, type, effectiveKey, effectiveClass);
            doc.Verify(true, null);
            _identityDocuments.Add(doc);
        }
        else
        {
            existing.UpdateStorageKey(effectiveKey);
            existing.Verify(true, null);
        }

        return Result.Success();
    }

    internal IdentityDocument? FindMatchingDocument(DocumentType type, LicenseClass? licenseClass = null)
    {
        if (type != DocumentType.GPLX)
            return _identityDocuments.FirstOrDefault(d => d.Type == type);

        if (licenseClass.HasValue)
            return _identityDocuments.FirstOrDefault(d => d.Type == DocumentType.GPLX && d.LicenseClass == licenseClass.Value);

        return _identityDocuments.FirstOrDefault(d => d.Type == DocumentType.GPLX && d.LicenseClass == null)
               ?? _identityDocuments.FirstOrDefault(d => d.Type == DocumentType.GPLX);
    }

    public Result SubmitOwnerOnboarding(string taxCode, IEnumerable<string>? businessDocKeys = null)
    {
        var validationResult = ValidateOwnerOnboardingSubmission(taxCode);
        if (validationResult.IsFailure)
            return validationResult;

        var normalizedDocumentKeys = (businessDocKeys ?? Array.Empty<string>())
            .Select(key => key?.Trim() ?? string.Empty)
            .ToList();
        if (normalizedDocumentKeys.Any(string.IsNullOrWhiteSpace))
            return Result.Failure(UsersErrors.InvalidOwnerDocuments);

        normalizedDocumentKeys = normalizedDocumentKeys
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (normalizedDocumentKeys.Count > 5)
            return Result.Failure(UsersErrors.OwnerDocumentsLimitExceeded);

        var normalizedTaxCode = taxCode.Trim();
        if (OwnerProfile == null)
        {
            OwnerProfile = new OwnerProfile(Id, normalizedTaxCode, normalizedDocumentKeys);
        }
        else
        {
            if (OwnerProfile.ApprovalStatus != OwnerApprovalStatus.Rejected)
                return Result.Failure(UsersErrors.OwnerOnboardingPending);

            OwnerProfile.Resubmit(normalizedTaxCode, normalizedDocumentKeys);
        }

        return Result.Success();
    }

    public Result ValidateOwnerOnboardingSubmission(string taxCode)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedOwnerOnboarding);

        if (Role == UserRole.Owner)
            return Result.Failure(UsersErrors.AlreadyOwner);

        if (Role != UserRole.Customer)
            return Result.Failure(UsersErrors.InvalidRoleForOwnerOnboarding);

        if (string.IsNullOrWhiteSpace(taxCode))
            return Result.Failure(UsersErrors.InvalidTaxCode);

        if (taxCode.Trim().Length > 64)
            return Result.Failure(UsersErrors.InvalidOwnerTaxCode);

        if (OwnerProfile is not null && OwnerProfile.ApprovalStatus != OwnerApprovalStatus.Rejected)
            return Result.Failure(UsersErrors.OwnerOnboardingPending);

        return Result.Success();
    }

    public Result ApproveOwner(Guid adminId)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedOwnerApproval);

        if (OwnerProfile == null || OwnerProfile.ApprovalStatus != OwnerApprovalStatus.Pending)
            return Result.Failure(UsersErrors.NoPendingOwnerRequest);

        OwnerProfile.Approve();
        Role = UserRole.Owner;

        return Result.Success();
    }

    public Result RejectOwner(Guid adminId, string reason)
    {
        if (Status == UserStatus.Banned)
            return Result.Failure(UsersErrors.BannedOwnerApproval);

        if (OwnerProfile == null || OwnerProfile.ApprovalStatus != OwnerApprovalStatus.Pending)
            return Result.Failure(UsersErrors.NoPendingOwnerRequest);

        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure(UsersErrors.OwnerRejectReasonRequired);

        var normalizedReason = reason.Trim();
        if (normalizedReason.Length > 500)
            return Result.Failure(UsersErrors.InvalidOwnerRejectReason);

        OwnerProfile.Reject(normalizedReason);
        return Result.Success();
    }

    public Result VerifyDocument(Guid docId, Guid adminId, bool ok, string? reason = null)
    {
        var doc = _identityDocuments.FirstOrDefault(d => d.Id == docId);
        if (doc == null)
            return Result.Failure(UsersErrors.DocumentNotFound);

        return doc.Verify(ok, reason);
    }

    public Result EnsureCanAuthenticate() =>
        Status == UserStatus.Banned
            ? Result.Failure(UsersErrors.BannedAccount)
            : Result.Success();

    public Result Ban(Guid adminId, string reason)
    {
        if (adminId == Guid.Empty || Id.Value == adminId)
            return Result.Failure(UsersErrors.CannotBanSelf);

        if (Role == UserRole.Admin)
            return Result.Failure(UsersErrors.CannotBanAdmin);

        Status = UserStatus.Banned;
        return Result.Success();
    }

    public Result Unban(Guid adminId)
    {
        Status = UserStatus.Active;
        return Result.Success();
    }

    public BookingEligibilityDto GetBookingEligibility()
    {
        if (Status == UserStatus.Banned)
            return new BookingEligibilityDto(false, "User account is banned.", []);

        if (CustomerProfile == null || string.IsNullOrWhiteSpace(CustomerProfile.FullName))
            return new BookingEligibilityDto(false, "Customer profile with full name is required.", []);

        var hasVerifiedCccd = _identityDocuments.Any(d => d.Type == DocumentType.CCCD && d.VerificationStatus == DocumentVerificationStatus.Verified);
        if (!hasVerifiedCccd)
            return new BookingEligibilityDto(false, "Verified citizen identity document (CCCD) is required.", []);

        var verifiedGplxDocs = _identityDocuments
            .Where(d => d.Type == DocumentType.GPLX && d.VerificationStatus == DocumentVerificationStatus.Verified)
            .ToList();
        if (verifiedGplxDocs.Count == 0)
            return new BookingEligibilityDto(false, "Verified driver license (GPLX) is required.", []);

        var verifiedClasses = verifiedGplxDocs
            .Where(d => d.LicenseClass.HasValue)
            .Select(d => d.LicenseClass!.Value)
            .Distinct()
            .ToArray();

        return new BookingEligibilityDto(true, null, verifiedClasses.Length > 0 ? verifiedClasses : null);
    }
}
