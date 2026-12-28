using System;
using System.Collections.Generic;
using System.IO;
using CarRental.Modules.Users.Contracts.Enums;

namespace CarRental.Modules.Users.Contracts.Dtos;

/// <summary>Private owner business document and its short-lived access URL.</summary>
public sealed record OwnerDocumentDto(string StorageKey, string AccessUrl);

/// <summary>The current user's owner onboarding application and documents.</summary>
public sealed record OwnerOnboardingStatusDto(
    Guid UserId,
    string TaxCode,
    OwnerApprovalStatus ApprovalStatus,
    string? RejectReason,
    IReadOnlyList<OwnerDocumentDto> Documents);

/// <summary>An owner application awaiting administrative review.</summary>
public sealed record PendingOwnerOnboardingDto(
    Guid UserId,
    string Email,
    string Phone,
    string FullName,
    string TaxCode,
    OwnerApprovalStatus ApprovalStatus,
    IReadOnlyList<OwnerDocumentDto> Documents);

/// <summary>Administrative decision for an owner onboarding application.</summary>
public sealed record ReviewOwnerOnboardingDto(bool Approved, string? RejectReason = null);

/// <summary>A streamed document supplied with an owner onboarding application.</summary>
public sealed record OwnerDocumentUpload(Stream Content, string FileName, string ContentType);
