using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Fleet.Contracts.Enums;
using CarRental.Modules.Fleet.Errors;

namespace CarRental.Modules.Fleet.Entities;

public class VehicleModel : Entity<Guid>
{
    public Guid BrandId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public VehicleType VehicleType { get; private set; }

    private VehicleModel() { }

    private VehicleModel(Guid id, Guid brandId, string name, VehicleType vehicleType)
    {
        Id = id;
        BrandId = brandId;
        Name = name.Trim();
        VehicleType = vehicleType;
    }

    public static Result<VehicleModel> Create(
        Guid id,
        Guid brandId,
        string name,
        VehicleType vehicleType = VehicleType.Car)
    {
        if (id == Guid.Empty || brandId == Guid.Empty)
            return Result.Failure<VehicleModel>(FleetErrors.InvalidReferenceId);

        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure<VehicleModel>(FleetErrors.InvalidModelName);

        if (!Enum.IsDefined(vehicleType))
            return Result.Failure<VehicleModel>(FleetErrors.InvalidVehicleType);

        return Result.Success(new VehicleModel(id, brandId, name, vehicleType));
    }

    public Result Update(Guid brandId, string name, VehicleType vehicleType = VehicleType.Car)
    {
        if (brandId == Guid.Empty)
            return Result.Failure(FleetErrors.InvalidReferenceId);

        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure(FleetErrors.InvalidModelName);

        if (!Enum.IsDefined(vehicleType))
            return Result.Failure(FleetErrors.InvalidVehicleType);

        BrandId = brandId;
        Name = name.Trim();
        VehicleType = vehicleType;
        return Result.Success();
    }

    public Result EnsureBelongsToBrand(Guid brandId) =>
        brandId != Guid.Empty && BrandId == brandId
            ? Result.Success()
            : Result.Failure(FleetErrors.ModelBrandMismatch);

    public Result EnsureMatchesVehicleType(VehicleType vehicleType) =>
        VehicleType == vehicleType
            ? Result.Success()
            : Result.Failure(FleetErrors.ModelVehicleTypeMismatch);
}
