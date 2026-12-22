using CarRental.Modules.Handover.Errors;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Results;
using CarRental.BuildingBlocks.Storage;
using CarRental.Modules.Handover.Contracts.Enums;

namespace CarRental.Modules.Handover.Entities;

internal class Handover : AggregateRoot<HandoverId>
{
    public static readonly TimeSpan PickupEarlyGraceWindow = TimeSpan.FromHours(2);

    private static readonly PhotoCorner[] MandatoryCorners =
    [
        PhotoCorner.FrontLeft,
        PhotoCorner.FrontRight,
        PhotoCorner.RearLeft,
        PhotoCorner.RearRight,
        PhotoCorner.Dash
    ];

    private readonly List<HandoverPhoto> _photos = new();

    public Guid BookingId { get; private set; }
    public HandoverType Type { get; private set; }
    public DateTimeOffset ServerReceivedAt { get; private set; }
    public HandoverStatus Status { get; private set; }
    public DateTimeOffset? ConfirmedByCustomerAt { get; private set; }
    public DateTimeOffset? ConfirmedByOwnerAt { get; private set; }
    public string? CustomerSignatureToken { get; private set; }
    public string? OwnerSignatureToken { get; private set; }
    public VehicleCondition? Condition { get; private set; }

    public DateTimeOffset? ConfirmedAt =>
        Status == HandoverStatus.Confirmed
            ? (ConfirmedByCustomerAt >= ConfirmedByOwnerAt ? ConfirmedByCustomerAt : ConfirmedByOwnerAt)
            : null;

    public IReadOnlyCollection<HandoverPhoto> Photos => _photos.AsReadOnly();

    private Handover() { }

    private Handover(
        HandoverId id,
        Guid bookingId,
        HandoverType type,
        DateTimeOffset serverNow)
    {
        Id = id;
        BookingId = bookingId;
        Type = type;
        ServerReceivedAt = serverNow;
        Status = HandoverStatus.Draft;
    }

    public static Result<Handover> Start(
        HandoverContext ctx,
        HandoverType type,
        string bookingStatus,
        Guid startedBy,
        DateTimeOffset serverNow)
    {
        if (ctx == null)
            return HandoverErrors.InvalidContext;

        if (!ctx.IsActive)
            return HandoverErrors.InactiveContext;

        if (startedBy != ctx.CustomerId && startedBy != ctx.OwnerId)
            return HandoverErrors.NotParticipant;

        if (type == HandoverType.Pickup && !string.Equals(bookingStatus, "Paid", StringComparison.OrdinalIgnoreCase))
            return HandoverErrors.BookingNotReadyForPickup;

        if (type == HandoverType.Return && !string.Equals(bookingStatus, "InProgress", StringComparison.OrdinalIgnoreCase))
            return HandoverErrors.BookingNotInProgress;

        if (type == HandoverType.Pickup)
        {
            if (serverNow < ctx.StartTime.Subtract(PickupEarlyGraceWindow))
                return HandoverErrors.PickupTooEarly;

            if (serverNow >= ctx.EndTime)
                return HandoverErrors.BookingWindowExpired;
        }

        return new Handover(HandoverId.New(), ctx.BookingId, type, serverNow);
    }

    public static bool TryParseConfirmationRole(string? role, out HandoverConfirmationRole parsed)
    {
        parsed = default;
        var trimmed = role?.Trim();
        if (string.Equals(trimmed, nameof(HandoverConfirmationRole.Customer), StringComparison.OrdinalIgnoreCase))
        {
            parsed = HandoverConfirmationRole.Customer;
            return true;
        }

        if (string.Equals(trimmed, nameof(HandoverConfirmationRole.Owner), StringComparison.OrdinalIgnoreCase))
        {
            parsed = HandoverConfirmationRole.Owner;
            return true;
        }

        return false;
    }

    public const int MaxStorageKeyLength = 500;
    public const int Sha256HexLength = 64;

    public bool HasAnyConfirmation => ConfirmedByCustomerAt.HasValue || ConfirmedByOwnerAt.HasValue;

    public Result EnsureMutable() =>
        Status == HandoverStatus.Draft && !HasAnyConfirmation
            ? Result.Success()
            : HandoverErrors.Immutable;

    public static bool IsValidStorageKeyForBooking(Guid bookingId, string? storageKey)
    {
        if (bookingId == Guid.Empty || string.IsNullOrWhiteSpace(storageKey))
            return false;

        var trimmed = storageKey.Trim();
        if (trimmed.Length > MaxStorageKeyLength)
            return false;

        if (trimmed.Any(c => char.IsWhiteSpace(c) || c is '?' or '#' or '%'))
            return false;

        if (StorageValidation.ValidateStorageKey(trimmed).IsFailure)
            return false;

        var expectedPrefix = $"handover/{bookingId:N}/";
        return trimmed.StartsWith(expectedPrefix, StringComparison.Ordinal);
    }

    public static bool IsValidSha256Hex(string? fileHash)
    {
        if (string.IsNullOrWhiteSpace(fileHash))
            return false;

        var trimmed = fileHash.Trim();
        return trimmed.Length == Sha256HexLength && trimmed.All(Uri.IsHexDigit);
    }

    public Result AddPhoto(PhotoCorner corner, string storageKey, string fileHash, DateTimeOffset clientCapturedAt, DateTimeOffset? serverCreatedAt = null)
    {
        var mutableResult = EnsureMutable();
        if (mutableResult.IsFailure)
            return mutableResult.Error;

        if (!IsValidStorageKeyForBooking(BookingId, storageKey))
            return HandoverErrors.InvalidPhoto;

        if (!IsValidSha256Hex(fileHash))
            return HandoverErrors.MissingHash;

        var trimmedKey = storageKey.Trim();
        var normalizedHash = fileHash.Trim().ToLowerInvariant();
        var existing = _photos.FirstOrDefault(p => p.Corner == corner);
        if (existing != null)
        {
            existing.Replace(trimmedKey, normalizedHash, clientCapturedAt, serverCreatedAt);
            return Result.Success();
        }

        _photos.Add(new HandoverPhoto(
            Guid.CreateVersion7(),
            Id,
            corner,
            trimmedKey,
            normalizedHash,
            clientCapturedAt,
            serverCreatedAt ?? clientCapturedAt));

        return Result.Success();
    }

    public Result SetCondition(int odo, int fuelLevel, string? damageNote)
    {
        var mutableResult = EnsureMutable();
        if (mutableResult.IsFailure)
            return mutableResult.Error;

        if (odo < 0)
            return HandoverErrors.InvalidOdometer;

        if (fuelLevel < 0 || fuelLevel > 100)
            return HandoverErrors.InvalidFuel;

        var trimmedNote = damageNote?.Trim();
        if (trimmedNote is { Length: > 1000 })
            return HandoverErrors.DamageNoteTooLong;

        if (Condition is null)
        {
            Condition = new VehicleCondition(Id, odo, fuelLevel, trimmedNote);
        }
        else
        {
            Condition.Update(odo, fuelLevel, trimmedNote);
        }

        return Result.Success();
    }

    public Result Confirm(
        Guid actorId,
        HandoverConfirmationRole role,
        Guid customerId,
        Guid ownerId,
        DateTimeOffset now,
        int? pickupOdometer = null,
        string? signatureToken = null)
    {
        if (actorId != customerId && actorId != ownerId)
            return HandoverErrors.NotParticipant;

        var expectedActorId = role == HandoverConfirmationRole.Customer ? customerId : ownerId;
        if (actorId != expectedActorId)
            return HandoverErrors.RoleMismatch;

        if (Status != HandoverStatus.Draft)
            return HandoverErrors.AlreadyConfirmed;

        if ((role == HandoverConfirmationRole.Customer && ConfirmedByCustomerAt.HasValue)
            || (role == HandoverConfirmationRole.Owner && ConfirmedByOwnerAt.HasValue))
        {
            return HandoverErrors.AlreadyConfirmed;
        }

        var trimmedToken = string.IsNullOrWhiteSpace(signatureToken) ? null : signatureToken.Trim();
        if (trimmedToken is { Length: > 256 })
            return HandoverErrors.SignatureTokenTooLong;

        if (Condition == null)
            return HandoverErrors.MissingCondition;

        if (Type == HandoverType.Return && pickupOdometer.HasValue && Condition.Odometer < pickupOdometer.Value)
            return HandoverErrors.OdometerDecreased(Condition.Odometer, pickupOdometer.Value);

        foreach (var corner in MandatoryCorners)
        {
            if (!_photos.Any(p => p.Corner == corner))
                return HandoverErrors.MissingMandatoryPhoto(corner);
        }

        if (role == HandoverConfirmationRole.Customer)
        {
            ConfirmedByCustomerAt = now;
            CustomerSignatureToken = trimmedToken;
        }
        else
        {
            ConfirmedByOwnerAt = now;
            OwnerSignatureToken = trimmedToken;
        }

        if (ConfirmedByCustomerAt.HasValue && ConfirmedByOwnerAt.HasValue)
        {
            Status = HandoverStatus.Confirmed;
        }

        return Result.Success();
    }

    public int? CalculateDrivenDistanceKm(int? pickupOdometer)
    {
        if (Type != HandoverType.Return || Condition is null || !pickupOdometer.HasValue)
            return null;

        return Condition.Odometer - pickupOdometer.Value;
    }

    public decimal? CalculateOverKmFee(
        HandoverContext context,
        int? pickupOdometer,
        int kmLimitPerDay,
        decimal overKmRate)
    {
        if (Type != HandoverType.Return || context is null)
            return null;

        var drivenKm = CalculateDrivenDistanceKm(pickupOdometer);
        if (!drivenKm.HasValue)
            return null;

        var days = context.GetBillableDays();
        var allowedKm = Math.Max(0, kmLimitPerDay) * days;
        var overKm = Math.Max(0, drivenKm.Value - allowedKm);
        return overKm * Math.Max(0m, overKmRate);
    }
}
