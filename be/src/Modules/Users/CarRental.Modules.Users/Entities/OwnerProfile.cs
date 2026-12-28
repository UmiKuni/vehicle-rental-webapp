using CarRental.BuildingBlocks.Domain;
using CarRental.Modules.Users.Contracts.Enums;

namespace CarRental.Modules.Users.Entities;

public class OwnerProfile : Entity<UserId>
{
    private List<string> _businessDocKeys = new();

    public UserId UserId => Id;
    public string TaxCode { get; private set; } = string.Empty;
    public OwnerApprovalStatus ApprovalStatus { get; private set; }
    public string? RejectReason { get; private set; }
    public IReadOnlyList<string> BusinessDocKeys => _businessDocKeys.AsReadOnly();

    private OwnerProfile() { }

    internal OwnerProfile(UserId userId, string taxCode, IEnumerable<string> businessDocKeys)
    {
        Id = userId;
        TaxCode = taxCode;
        _businessDocKeys = NormalizeDocumentKeys(businessDocKeys);
        ApprovalStatus = OwnerApprovalStatus.Pending;
        RejectReason = null;
    }

    internal void Resubmit(string taxCode, IEnumerable<string> businessDocKeys)
    {
        TaxCode = taxCode;
        _businessDocKeys = NormalizeDocumentKeys(businessDocKeys);
        ApprovalStatus = OwnerApprovalStatus.Pending;
        RejectReason = null;
    }

    internal void Approve()
    {
        ApprovalStatus = OwnerApprovalStatus.Approved;
        RejectReason = null;
    }

    internal void Reject(string reason)
    {
        ApprovalStatus = OwnerApprovalStatus.Rejected;
        RejectReason = reason;
    }

    private static List<string> NormalizeDocumentKeys(IEnumerable<string> businessDocKeys) =>
        businessDocKeys
            .Select(key => key.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
}
