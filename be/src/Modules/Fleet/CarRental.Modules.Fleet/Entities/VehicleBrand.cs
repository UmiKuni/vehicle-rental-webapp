using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Fleet.Errors;

namespace CarRental.Modules.Fleet.Entities;

public class VehicleBrand : Entity<Guid>
{
    public string Name { get; private set; } = string.Empty;

    private VehicleBrand() { }

    private VehicleBrand(Guid id, string name)
    {
        Id = id;
        Name = name.Trim();
    }

    public static Result<VehicleBrand> Create(Guid id, string name)
    {
        if (id == Guid.Empty)
            return Result.Failure<VehicleBrand>(FleetErrors.InvalidReferenceId);

        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure<VehicleBrand>(FleetErrors.InvalidBrandName);

        return Result.Success(new VehicleBrand(id, name));
    }

    public Result UpdateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure(FleetErrors.InvalidBrandName);

        Name = name.Trim();
        return Result.Success();
    }
}
