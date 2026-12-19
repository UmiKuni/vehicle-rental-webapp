using CarRental.Modules.Fleet.Errors;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Fleet.Contracts.Enums;

namespace CarRental.Modules.Fleet.Entities;

public class Vehicle : AggregateRoot<VehicleId>
{
    private readonly List<VehicleImage> _images = new();
    private readonly List<VehicleApproval> _approvals = new();

    public Guid OwnerId { get; private set; }
    public string PlateNumber { get; private set; } = string.Empty;
    public Guid BrandId { get; private set; }
    public Guid ModelId { get; private set; }
    public TransmissionType Transmission { get; private set; }
    public VehicleType VehicleType { get; private set; }
    public int Seats { get; private set; }
    public VehicleStatus Status { get; private set; }
    public GeoPoint Location { get; private set; } = default!;
    public string Address { get; private set; } = string.Empty;
    public bool HiddenByAdmin { get; private set; }

    public IReadOnlyCollection<VehicleImage> Images => _images.AsReadOnly();
    public IReadOnlyCollection<VehicleApproval> Approvals => _approvals.AsReadOnly();

    private Vehicle() { }

    private Vehicle(
        VehicleId id,
        Guid ownerId,
        string plateNumber,
        Guid brandId,
        Guid modelId,
        TransmissionType transmission,
        int seats,
        GeoPoint location,
        string address,
        VehicleType vehicleType)
    {
        Id = id;
        OwnerId = ownerId;
        PlateNumber = NormalizePlateNumber(plateNumber);
        BrandId = brandId;
        ModelId = modelId;
        Transmission = transmission;
        VehicleType = vehicleType;
        Seats = seats;
        Location = location;
        Address = address.Trim();
        Status = VehicleStatus.Draft;
        HiddenByAdmin = false;
    }

    public static Result<Vehicle> Create(
        Guid ownerId,
        string plateNumber,
        Guid brandId,
        Guid modelId,
        TransmissionType transmission,
        int seats,
        GeoPoint location,
        string address,
        VehicleType vehicleType = VehicleType.Car)
    {
        if (ownerId == Guid.Empty)
            return Result.Failure<Vehicle>(FleetErrors.InvalidOwner);

        if (string.IsNullOrWhiteSpace(plateNumber))
            return Result.Failure<Vehicle>(FleetErrors.InvalidPlate);

        if (plateNumber.Trim().Length > 32)
            return Result.Failure<Vehicle>(FleetErrors.PlateTooLong);

        if (brandId == Guid.Empty || modelId == Guid.Empty)
            return Result.Failure<Vehicle>(FleetErrors.InvalidReferenceId);

        if (!Enum.IsDefined(vehicleType))
            return Result.Failure<Vehicle>(FleetErrors.InvalidVehicleType);

        if (!IsValidSeats(vehicleType, seats))
            return Result.Failure<Vehicle>(FleetErrors.InvalidSeats);

        if (!Enum.IsDefined(transmission))
            return Result.Failure<Vehicle>(FleetErrors.InvalidTransmission);

        if (location == null)
            return Result.Failure<Vehicle>(FleetErrors.InvalidLocation);

        if (string.IsNullOrWhiteSpace(address))
            return Result.Failure<Vehicle>(FleetErrors.InvalidAddress);

        return Result.Success(new Vehicle(VehicleId.New(), ownerId, plateNumber, brandId, modelId, transmission, seats, location, address, vehicleType));
    }

    public static string NormalizePlateNumber(string plateNumber) =>
        plateNumber.Trim().ToUpperInvariant();

    public Result EnsureOwnedBy(Guid ownerId) =>
        ownerId != Guid.Empty && OwnerId == ownerId
            ? Result.Success()
            : Result.Failure(FleetErrors.OwnerRequired);

    public Result UpdateDetails(
        Guid brandId,
        Guid modelId,
        TransmissionType transmission,
        int seats,
        GeoPoint location,
        string address,
        VehicleType vehicleType = VehicleType.Car)
    {
        if (Status is VehicleStatus.PendingApproval or VehicleStatus.Published)
            return Result.Failure(FleetErrors.CannotEditInCurrentState);

        if (!Enum.IsDefined(vehicleType))
            return Result.Failure(FleetErrors.InvalidVehicleType);

        if (!IsValidSeats(vehicleType, seats))
            return Result.Failure(FleetErrors.InvalidSeats);

        if (!Enum.IsDefined(transmission))
            return Result.Failure(FleetErrors.InvalidTransmission);

        if (location == null)
            return Result.Failure(FleetErrors.InvalidLocation);

        if (string.IsNullOrWhiteSpace(address))
            return Result.Failure(FleetErrors.InvalidAddress);

        BrandId = brandId;
        ModelId = modelId;
        Transmission = transmission;
        VehicleType = vehicleType;
        Seats = seats;
        Location = location;
        Address = address.Trim();

        return Result.Success();
    }

    private static bool IsValidSeats(VehicleType vehicleType, int seats) => vehicleType switch
    {
        VehicleType.Car => seats is >= 2 and <= 16,
        VehicleType.Motorbike => seats is >= 1 and <= 2,
        _ => false
    };

    public Result<Guid> AddImage(string storageKey)
    {
        if (Status is VehicleStatus.PendingApproval or VehicleStatus.Published)
            return Result.Failure<Guid>(FleetErrors.CannotEditInCurrentState);

        if (string.IsNullOrWhiteSpace(storageKey))
            return Result.Failure<Guid>(FleetErrors.InvalidImage);

        bool isPrimary = _images.Count == 0;
        var imageId = Guid.CreateVersion7();
        _images.Add(new VehicleImage(imageId, Id, storageKey.Trim(), isPrimary));

        return Result.Success(imageId);
    }

    public Result<string> RemoveImage(Guid imageId)
    {
        if (Status is VehicleStatus.PendingApproval or VehicleStatus.Published)
            return Result.Failure<string>(FleetErrors.CannotEditInCurrentState);

        var image = _images.FirstOrDefault(i => i.Id == imageId);
        if (image == null)
            return Result.Failure<string>(FleetErrors.ImageNotFound);
        if (Status != VehicleStatus.Draft && _images.Count <= 3)
            return Result.Failure<string>(FleetErrors.InsufficientImages);

        bool wasPrimary = image.IsPrimary;
        var storageKey = image.StorageKey;
        _images.Remove(image);

        if (wasPrimary && _images.Count > 0)
        {
            _images[0].SetPrimary(true);
        }

        return Result.Success(storageKey);
    }

    public Result SetPrimaryImage(Guid imageId)
    {
        if (Status is VehicleStatus.PendingApproval or VehicleStatus.Published)
            return Result.Failure(FleetErrors.CannotEditInCurrentState);

        var target = _images.FirstOrDefault(i => i.Id == imageId);
        if (target == null)
            return Result.Failure(FleetErrors.ImageNotFound);

        foreach (var img in _images)
        {
            img.SetPrimary(img.Id == imageId);
        }

        return Result.Success();
    }

    public Result SubmitForApproval()
    {
        if (Status != VehicleStatus.Draft && !(Status == VehicleStatus.Hidden && HiddenByAdmin))
            return Result.Failure(FleetErrors.OnlyDraftCanSubmit);

        if (!_images.Any(i => i.IsPrimary))
            return Result.Failure(FleetErrors.MissingPrimaryImage);

        if (_images.Count < 3)
            return Result.Failure(FleetErrors.InsufficientImages);

        Status = VehicleStatus.PendingApproval;
        return Result.Success();
    }

    public Result Approve(Guid adminId, DateTimeOffset now)
    {
        if (Status != VehicleStatus.PendingApproval)
            return Result.Failure(FleetErrors.OnlyPendingCanApprove);

        Status = VehicleStatus.Published;
        HiddenByAdmin = false;
        _approvals.Add(new VehicleApproval(Guid.CreateVersion7(), Id, adminId, ApprovalDecision.Approved, null, now));

        return Result.Success();
    }

    public Result Reject(Guid adminId, string reason, DateTimeOffset now)
    {
        if (Status != VehicleStatus.PendingApproval)
            return Result.Failure(FleetErrors.OnlyPendingCanReject);

        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure(FleetErrors.RejectReasonRequired);

        Status = VehicleStatus.Draft;
        _approvals.Add(new VehicleApproval(Guid.CreateVersion7(), Id, adminId, ApprovalDecision.Rejected, reason.Trim(), now));

        return Result.Success();
    }

    public Result Unpublish(Guid adminId, string reason, DateTimeOffset now)
    {
        if (Status != VehicleStatus.Published)
            return Result.Failure(FleetErrors.OnlyPublishedCanUnpublish);

        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure(FleetErrors.RejectReasonRequired);

        Status = VehicleStatus.Hidden;
        HiddenByAdmin = true;
        _approvals.Add(new VehicleApproval(Guid.CreateVersion7(), Id, adminId, ApprovalDecision.Rejected, $"Unpublished by admin: {reason.Trim()}", now));

        return Result.Success();
    }

    public Result Hide()
    {
        if (Status != VehicleStatus.Published)
            return Result.Failure(FleetErrors.OnlyPublishedCanHide);

        Status = VehicleStatus.Hidden;
        return Result.Success();
    }

    public Result Show()
    {
        if (Status != VehicleStatus.Hidden)
            return Result.Failure(FleetErrors.OnlyHiddenCanShow);

        if (HiddenByAdmin)
            return Result.Failure(FleetErrors.HiddenByAdmin);

        Status = VehicleStatus.Published;
        return Result.Success();
    }
}
