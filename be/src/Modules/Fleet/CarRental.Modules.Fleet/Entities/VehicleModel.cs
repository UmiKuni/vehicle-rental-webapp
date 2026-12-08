using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Fleet.Errors;

namespace CarRental.Modules.Fleet.Entities;

public class VehicleModel : Entity<Guid>
{
    public Guid BrandId { get; private set; }
    public string Name { get; private set; } = string.Empty;

    private VehicleModel() { }

    private VehicleModel(Guid id, Guid brandId, string name)
    {
        Id = id;
        BrandId = brandId;
        Name = name.Trim();
    }

    public static Result<VehicleModel> Create(Guid id, Guid brandId, string name)
    {
        if (id == Guid.Empty || brandId == Guid.Empty)
            return Result.Failure<VehicleModel>(FleetErrors.InvalidReferenceId);

        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure<VehicleModel>(FleetErrors.InvalidModelName);

        return Result.Success(new VehicleModel(id, brandId, name));
    }

    public Result Update(Guid brandId, string name)
    {
        if (brandId == Guid.Empty)
            return Result.Failure(FleetErrors.InvalidReferenceId);

        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure(FleetErrors.InvalidModelName);

        BrandId = brandId;
        Name = name.Trim();
        return Result.Success();
    }

    public Result EnsureBelongsToBrand(Guid brandId) =>
        brandId != Guid.Empty && BrandId == brandId
            ? Result.Success()
            : Result.Failure(FleetErrors.ModelBrandMismatch);
}
