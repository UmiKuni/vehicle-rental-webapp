using CarRental.BuildingBlocks.Domain;
using CarRental.Modules.Handover.Contracts.Enums;

namespace CarRental.Modules.Handover.Entities;

internal class HandoverPhoto : Entity<Guid>
{
    public HandoverId HandoverId { get; private set; }
    public PhotoCorner Corner { get; private set; }
    public string StorageKey { get; private set; } = string.Empty;
    public string FileHash { get; private set; } = string.Empty;
    public DateTimeOffset ClientCapturedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private HandoverPhoto() { }

    public HandoverPhoto(
        Guid id,
        HandoverId handoverId,
        PhotoCorner corner,
        string storageKey,
        string fileHash,
        DateTimeOffset clientCapturedAt,
        DateTimeOffset? createdAt = null)
    {
        Id = id;
        HandoverId = handoverId;
        Corner = corner;
        StorageKey = storageKey;
        FileHash = fileHash;
        ClientCapturedAt = clientCapturedAt;
        CreatedAt = createdAt ?? clientCapturedAt;
    }

    public void Replace(string storageKey, string fileHash, DateTimeOffset clientCapturedAt, DateTimeOffset? updatedAt = null)
    {
        StorageKey = storageKey;
        FileHash = fileHash;
        ClientCapturedAt = clientCapturedAt;
        if (updatedAt.HasValue)
            CreatedAt = updatedAt.Value;
    }
}
