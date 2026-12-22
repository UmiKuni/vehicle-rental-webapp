using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Users.Errors;
using CarRental.Modules.Users.Contracts.Enums;
using System.Text.RegularExpressions;

namespace CarRental.Modules.Users.Entities;

public class IdentityDocument : Entity<Guid>
{
    public UserId UserId { get; private set; }
    public DocumentType Type { get; private set; }
    public string StorageKey { get; private set; } = string.Empty;
    public DocumentVerificationStatus VerificationStatus { get; private set; }
    public string? RejectReason { get; private set; }
    public LicenseClass? LicenseClass { get; private set; }
    public string? DocumentNumber { get; private set; }

    private IdentityDocument() { }

    internal IdentityDocument(
        Guid id,
        UserId userId,
        DocumentType type,
        string storageKey,
        LicenseClass? licenseClass = null,
        string? documentNumber = null)
    {
        Id = id;
        UserId = userId;
        Type = type;
        StorageKey = storageKey;
        VerificationStatus = DocumentVerificationStatus.Pending;
        RejectReason = null;
        LicenseClass = type == DocumentType.GPLX ? licenseClass : null;
        DocumentNumber = string.IsNullOrWhiteSpace(documentNumber) ? null : documentNumber.Trim();
    }

    internal Result Verify(bool ok, string? reason)
    {
        if (!ok && string.IsNullOrWhiteSpace(reason))
            return Result.Failure(UsersErrors.RejectReasonRequired);

        VerificationStatus = ok ? DocumentVerificationStatus.Verified : DocumentVerificationStatus.Rejected;
        RejectReason = ok ? null : reason!.Trim();
        return Result.Success();
    }

    public static Result ValidateNumber(
        DocumentType type,
        string? number,
        LicenseClass? licenseClass = null)
    {
        if (string.IsNullOrWhiteSpace(number))
            return Result.Success();

        var value = number.Trim();
        var isValid = type switch
        {
            DocumentType.CCCD => Regex.IsMatch(value, @"^\d{9,12}$"),
            DocumentType.GPLX => licenseClass == Contracts.Enums.LicenseClass.IDP
                ? Regex.IsMatch(value, @"^[A-Za-z0-9-]{5,30}$")
                : Regex.IsMatch(value, @"^\d{12}$"),
            _ => true
        };

        if (isValid)
            return Result.Success();

        return Result.Failure(type == DocumentType.CCCD
            ? UsersErrors.InvalidDocumentNumber
            : UsersErrors.InvalidLicenseNumber);
    }

    internal void UpdateStorageKey(string storageKey, string? documentNumber = null)
    {
        StorageKey = storageKey;
        if (!string.IsNullOrWhiteSpace(documentNumber))
            DocumentNumber = documentNumber.Trim();
        VerificationStatus = DocumentVerificationStatus.Pending;
        RejectReason = null;
    }

    internal void UpdateStorageKeyAndLicenseClass(string storageKey, LicenseClass? licenseClass, string? documentNumber = null)
    {
        StorageKey = storageKey;
        LicenseClass = Type == DocumentType.GPLX ? licenseClass : null;
        if (!string.IsNullOrWhiteSpace(documentNumber))
            DocumentNumber = documentNumber.Trim();
        VerificationStatus = DocumentVerificationStatus.Pending;
        RejectReason = null;
    }

    internal void UpdateDocumentNumber(string documentNumber)
    {
        if (!string.IsNullOrWhiteSpace(documentNumber))
            DocumentNumber = documentNumber.Trim();
    }

    internal void SetLicenseClass(LicenseClass? licenseClass)
    {
        LicenseClass = Type == DocumentType.GPLX ? licenseClass : null;
        VerificationStatus = DocumentVerificationStatus.Pending;
        RejectReason = null;
    }
}
