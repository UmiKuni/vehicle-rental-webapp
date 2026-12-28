using CarRental.Modules.Fleet.Errors;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Redis;
using CarRental.BuildingBlocks.Results;
using CarRental.BuildingBlocks.Storage;
using CarRental.Modules.Fleet.Contracts;
using CarRental.Modules.Fleet.Contracts.Dtos;
using CarRental.Modules.Fleet.Contracts.Enums;
using CarRental.Modules.Fleet.Contracts.Events;
using CarRental.Modules.Fleet.Data;
using CarRental.Modules.Fleet.Entities;
using CarRental.Modules.Users.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CarRental.Modules.Fleet.Services;

public sealed class FleetApiService : IFleetApi
{
    private const string BrandsAllCacheKey = "fleet:brands:all";
    private static readonly TimeSpan ReferenceCacheTtl = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan VehicleSummaryCacheTtl = TimeSpan.FromMinutes(5);

    private readonly FleetDbContext _dbContext;
    private readonly IUsersApi _usersApi;
    private readonly IImageStorage _imageStorage;
    private readonly IEventOutbox _eventOutbox;
    private readonly TimeProvider _clock;
    private readonly ICacheService? _cacheService;

    public FleetApiService(
        FleetDbContext dbContext,
        IUsersApi usersApi,
        IImageStorage imageStorage,
        IEventOutbox eventOutbox,
        TimeProvider clock,
        ICacheService? cacheService = null)
    {
        _dbContext = dbContext;
        _usersApi = usersApi;
        _imageStorage = imageStorage;
        _eventOutbox = eventOutbox;
        _clock = clock;
        _cacheService = cacheService;
    }

    public async Task<Result<VehicleSummaryDto>> GetVehicleSummaryAsync(Guid vehicleId, CancellationToken ct = default)
    {
        if (vehicleId == Guid.Empty)
            return Result.Failure<VehicleSummaryDto>(NotFound());

        var cacheKey = VehicleSummaryCacheKey(vehicleId);
        if (_cacheService is not null)
        {
            var cached = await _cacheService.GetAsync<VehicleSummaryDto>(cacheKey, ct);
            if (cached is not null)
                return Result.Success(cached);
        }

        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure<VehicleSummaryDto>(NotFound());

        var summary = await ToSummaryAsync(vehicle, ct);
        if (_cacheService is not null)
            await _cacheService.SetAsync(cacheKey, summary, VehicleSummaryCacheTtl, ct);

        return Result.Success(summary);
    }

    public async Task<Result<IReadOnlyDictionary<Guid, VehicleSummaryDto>>> GetVehicleSummariesAsync(
        IReadOnlyCollection<Guid> vehicleIds,
        CancellationToken ct = default)
    {
        if (vehicleIds is null || vehicleIds.Count == 0)
            return Result.Success<IReadOnlyDictionary<Guid, VehicleSummaryDto>>(new Dictionary<Guid, VehicleSummaryDto>());

        var distinctIds = vehicleIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (distinctIds.Count == 0)
            return Result.Success<IReadOnlyDictionary<Guid, VehicleSummaryDto>>(new Dictionary<Guid, VehicleSummaryDto>());

        var typedIds = distinctIds.Select(VehicleId.From).ToList();
        var vehicles = await _dbContext.Vehicles.AsNoTracking()
            .Where(v => typedIds.Contains(v.Id))
            .ToListAsync(ct);

        var summaries = await ToSummariesAsync(vehicles, ct);
        return Result.Success<IReadOnlyDictionary<Guid, VehicleSummaryDto>>(
            summaries.ToDictionary(s => s.VehicleId));
    }

    public Task<int> GetVehicleCountAsync(CancellationToken ct = default) =>
        _dbContext.Vehicles.AsNoTracking().CountAsync(ct);

    public Task<Result<IReadOnlyList<VehicleSummaryDto>>> GetPublishedVehiclesAsync(CancellationToken ct = default) =>
        GetPublishedVehiclesAsync(vehicleType: null, ct);

    public async Task<Result<IReadOnlyList<VehicleSummaryDto>>> GetPublishedVehiclesAsync(
        VehicleType? vehicleType,
        CancellationToken ct = default)
    {
        var query = _dbContext.Vehicles.AsNoTracking()
            .Where(v => v.Status == VehicleStatus.Published && !v.HiddenByAdmin);

        if (vehicleType.HasValue)
            query = query.Where(v => v.VehicleType == vehicleType.Value);

        var vehicles = await query
            .OrderBy(v => v.PlateNumber)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<VehicleSummaryDto>>(
            await ToSummariesAsync(vehicles, ct));
    }

    public async Task<Result<PagedResult<VehicleSummaryDto>>> GetPendingVehiclesAsync(
        int page = 1,
        int pageSize = 20,
        string? search = null,
        string sortBy = "plate",
        string sortDirection = "asc",
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
            return Result.Failure<PagedResult<VehicleSummaryDto>>(
                Error.Validation("fleet.invalid_paging", "Page must be at least 1 and page size must be between 1 and 100."));

        sortBy = sortBy.Trim().ToLowerInvariant();
        sortDirection = sortDirection.Trim().ToLowerInvariant();
        if (sortBy is not ("plate" or "vehicle" or "address"))
            return Result.Failure<PagedResult<VehicleSummaryDto>>(
                Error.Validation("fleet.invalid_sort", "Sort by must be plate, vehicle, or address."));
        if (sortDirection is not ("asc" or "desc"))
            return Result.Failure<PagedResult<VehicleSummaryDto>>(
                Error.Validation("fleet.invalid_sort_direction", "Sort direction must be asc or desc."));

        var query =
            from vehicle in _dbContext.Vehicles.AsNoTracking()
            where vehicle.Status == VehicleStatus.PendingApproval
            join brand in _dbContext.VehicleBrands.AsNoTracking() on vehicle.BrandId equals brand.Id
            join model in _dbContext.VehicleModels.AsNoTracking() on vehicle.ModelId equals model.Id
            select new { Vehicle = vehicle, BrandName = brand.Name, ModelName = model.Name };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(item =>
                item.Vehicle.PlateNumber.ToLower().Contains(term) ||
                item.BrandName.ToLower().Contains(term) ||
                item.ModelName.ToLower().Contains(term) ||
                item.Vehicle.Address.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync(ct);
        IQueryable<Vehicle> orderedVehicles = sortBy switch
        {
            "vehicle" when sortDirection == "desc" => query.OrderByDescending(item => item.BrandName).ThenByDescending(item => item.ModelName).ThenBy(item => item.Vehicle.Id).Select(item => item.Vehicle),
            "vehicle" => query.OrderBy(item => item.BrandName).ThenBy(item => item.ModelName).ThenBy(item => item.Vehicle.Id).Select(item => item.Vehicle),
            "address" when sortDirection == "desc" => query.OrderByDescending(item => item.Vehicle.Address).ThenBy(item => item.Vehicle.Id).Select(item => item.Vehicle),
            "address" => query.OrderBy(item => item.Vehicle.Address).ThenBy(item => item.Vehicle.Id).Select(item => item.Vehicle),
            "plate" when sortDirection == "desc" => query.OrderByDescending(item => item.Vehicle.PlateNumber).ThenBy(item => item.Vehicle.Id).Select(item => item.Vehicle),
            _ => query.OrderBy(item => item.Vehicle.PlateNumber).ThenBy(item => item.Vehicle.Id).Select(item => item.Vehicle)
        };
        var vehicles = await orderedVehicles
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var summaries = await ToSummariesAsync(vehicles, ct, includeAllImages: true);
        return Result.Success(new PagedResult<VehicleSummaryDto>(summaries, totalCount, page, pageSize));
    }

    public async Task<Result<IReadOnlyList<VehicleSummaryDto>>> GetOwnerVehiclesAsync(Guid ownerId, CancellationToken ct = default)
    {
        var vehicles = await _dbContext.Vehicles.AsNoTracking()
            .Where(v => v.OwnerId == ownerId)
            .OrderBy(v => v.PlateNumber)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<VehicleSummaryDto>>(
            await ToSummariesAsync(vehicles, ct));
    }

    public async Task<Result<VehicleSummaryDto>> CreateVehicleAsync(CreateVehicleDto dto, CancellationToken ct = default)
    {
        var ownerResult = await _usersApi.GetCurrentUserAsync(dto.OwnerId, ct);
        if (ownerResult.IsFailure)
        {
            if (ownerResult.Error.Code == "users.not_found")
            {
                return Result.Failure<VehicleSummaryDto>(
                    FleetErrors.OwnerNotFound);
            }

            return Result.Failure<VehicleSummaryDto>(ownerResult.Error);
        }

        if (!string.Equals(ownerResult.Value.Role, "Owner", StringComparison.Ordinal) ||
            !string.Equals(ownerResult.Value.Status, "Active", StringComparison.Ordinal))
        {
            return Result.Failure<VehicleSummaryDto>(
                Error.Forbidden("fleet.owner_not_eligible", "Only active owner accounts can create vehicles."));
        }

        var referenceResult = await ValidateReferencesAsync(dto.BrandId, dto.ModelId, dto.VehicleType, ct);
        if (referenceResult.IsFailure)
            return Result.Failure<VehicleSummaryDto>(referenceResult.Error);

        if (string.IsNullOrWhiteSpace(dto.PlateNumber))
            return Result.Failure<VehicleSummaryDto>(
                FleetErrors.InvalidPlate);

        var normalizedPlateNumber = Vehicle.NormalizePlateNumber(dto.PlateNumber);
        if (await _dbContext.Vehicles.AnyAsync(
                vehicle => vehicle.PlateNumber == normalizedPlateNumber, ct))
        {
            return Result.Failure<VehicleSummaryDto>(
                FleetErrors.PlateDuplicate);
        }

        var locationResult = GeoPoint.Create(dto.Latitude, dto.Longitude);
        if (locationResult.IsFailure)
            return Result.Failure<VehicleSummaryDto>(locationResult.Error);

        var vehicleResult = Vehicle.Create(
            dto.OwnerId,
            dto.PlateNumber,
            dto.BrandId,
            dto.ModelId,
            dto.Transmission,
            dto.Seats,
            locationResult.Value,
            dto.Address,
            dto.VehicleType);
        if (vehicleResult.IsFailure)
            return Result.Failure<VehicleSummaryDto>(vehicleResult.Error);

        var vehicle = vehicleResult.Value;
        await _dbContext.Vehicles.AddAsync(vehicle, ct);
        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (TryGetUniqueConstraintError(exception, out var error))
        {
            return Result.Failure<VehicleSummaryDto>(error);
        }

        return Result.Success(await ToSummaryAsync(vehicle, ct));
    }

    public async Task<Result<VehicleSummaryDto>> UpdateVehicleAsync(Guid vehicleId, Guid ownerId, UpdateVehicleDto dto, CancellationToken ct = default)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure<VehicleSummaryDto>(NotFound());
        var ownershipResult = vehicle.EnsureOwnedBy(ownerId);
        if (ownershipResult.IsFailure)
            return Result.Failure<VehicleSummaryDto>(ownershipResult.Error);

        var referenceResult = await ValidateReferencesAsync(dto.BrandId, dto.ModelId, dto.VehicleType, ct);
        if (referenceResult.IsFailure)
            return Result.Failure<VehicleSummaryDto>(referenceResult.Error);

        var locationResult = GeoPoint.Create(dto.Latitude, dto.Longitude);
        if (locationResult.IsFailure)
            return Result.Failure<VehicleSummaryDto>(locationResult.Error);

        var result = vehicle.UpdateDetails(
            dto.BrandId,
            dto.ModelId,
            dto.Transmission,
            dto.Seats,
            locationResult.Value,
            dto.Address,
            dto.VehicleType);
        if (result.IsFailure)
            return Result.Failure<VehicleSummaryDto>(result.Error);

        Result saveResult;
        if (vehicle.Status == VehicleStatus.Published)
        {
            var publishedEvent = await BuildVehiclePublishedEventAsync(vehicle, ct);
            saveResult = await TrySaveVehicleChangesAsync(ct, publishedEvent);
        }
        else
        {
            saveResult = await TrySaveVehicleChangesAsync(ct);
        }

        if (saveResult.IsFailure)
            return Result.Failure<VehicleSummaryDto>(saveResult.Error);

        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        return Result.Success(await ToSummaryAsync(vehicle, ct));
    }

    public async Task<Result> DeleteDraftVehicleAsync(Guid vehicleId, Guid ownerId, CancellationToken ct = default)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure(NotFound());

        var ownershipResult = vehicle.EnsureOwnedBy(ownerId);
        if (ownershipResult.IsFailure)
            return ownershipResult;

        if (vehicle.Status != VehicleStatus.Draft)
            return Result.Failure(FleetErrors.OnlyDraftCanDelete);

        var imageKeys = vehicle.Images.Select(i => i.StorageKey).ToList();
        _dbContext.Vehicles.Remove(vehicle);

        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Result.Failure(FleetErrors.VehicleHasBookings);
        }

        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        foreach (var key in imageKeys)
        {
            try
            {
                await _imageStorage.DeleteAsync(key, StorageVisibility.Public, CancellationToken.None);
            }
            catch
            {
                // Best-effort cleanup after DB delete
            }
        }

        return Result.Success();
    }

    public Task<Result> SubmitForApprovalAsync(Guid vehicleId, Guid ownerId, CancellationToken ct = default) =>
        ExecuteOwnerVehicleActionAsync(vehicleId, ownerId, vehicle => vehicle.SubmitForApproval(), ct);

    public async Task<Result> ApproveAsync(Guid vehicleId, Guid adminId, CancellationToken ct = default)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure(NotFound());

        var result = vehicle.Approve(adminId, _clock.GetUtcNow());
        if (result.IsFailure)
            return result;

        var publishedEvent = await BuildVehiclePublishedEventAsync(vehicle, ct);
        var saveResult = await TrySaveVehicleChangesAsync(ct, publishedEvent);
        if (saveResult.IsFailure)
            return saveResult;
        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        return Result.Success();
    }

    public Task<Result> RejectAsync(Guid vehicleId, Guid adminId, RejectVehicleDto dto, CancellationToken ct = default) =>
        ExecuteVehicleActionAsync(vehicleId, vehicle => vehicle.Reject(adminId, dto.Reason, _clock.GetUtcNow()), ct);

    public async Task<Result> HideAsync(Guid vehicleId, Guid ownerId, CancellationToken ct = default)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure(NotFound());
        if (vehicle.OwnerId != ownerId)
            return Result.Failure(FleetErrors.OwnerRequired);

        var result = vehicle.Hide();
        if (result.IsFailure)
            return result;

        var unpublishedEvent = new VehicleUnpublished(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            vehicle.Id.Value,
            vehicle.OwnerId,
            "Hidden by owner.");

        var saveResult = await TrySaveVehicleChangesAsync(ct, unpublishedEvent);
        if (saveResult.IsFailure)
            return saveResult;
        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        return Result.Success();
    }

    public async Task<Result> ShowAsync(Guid vehicleId, Guid ownerId, CancellationToken ct = default)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure(NotFound());
        if (vehicle.OwnerId != ownerId)
            return Result.Failure(FleetErrors.OwnerRequired);

        var result = vehicle.Show();
        if (result.IsFailure)
            return result;

        var publishedEvent = await BuildVehiclePublishedEventAsync(vehicle, ct);
        var saveResult = await TrySaveVehicleChangesAsync(ct, publishedEvent);
        if (saveResult.IsFailure)
            return saveResult;
        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        return Result.Success();
    }

    public async Task<Result> UnpublishAsync(Guid vehicleId, Guid adminId, UnpublishVehicleDto dto, CancellationToken ct = default)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure(NotFound());

        var result = vehicle.Unpublish(adminId, dto.Reason, _clock.GetUtcNow());
        if (result.IsFailure)
            return result;

        var unpublishedEvent = new VehicleUnpublished(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            vehicle.Id.Value,
            vehicle.OwnerId,
            dto.Reason);

        var saveResult = await TrySaveVehicleChangesAsync(ct, unpublishedEvent);
        if (saveResult.IsFailure)
            return saveResult;
        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        return Result.Success();
    }

    public async Task<Result<VehicleImageDto>> UploadImageAsync(
        Guid vehicleId,
        Guid ownerId,
        Stream content,
        string fileName,
        string contentType,
        CancellationToken ct = default)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure<VehicleImageDto>(NotFound());
        var ownershipResult = vehicle.EnsureOwnedBy(ownerId);
        if (ownershipResult.IsFailure)
            return Result.Failure<VehicleImageDto>(ownershipResult.Error);

        var uploadResult = await _imageStorage.UploadAsync(
            new UploadRequest(
                content,
                fileName,
                contentType,
                $"vehicles/{vehicleId:N}",
                StorageVisibility.Public),
            ct);
        if (uploadResult.IsFailure)
            return Result.Failure<VehicleImageDto>(uploadResult.Error);

        var addResult = vehicle.AddImage(uploadResult.Value.StorageKey);
        if (addResult.IsFailure)
        {
            await _imageStorage.DeleteAsync(uploadResult.Value.StorageKey, StorageVisibility.Public, ct);
            return Result.Failure<VehicleImageDto>(addResult.Error);
        }

        var saveResult = await TrySaveVehicleChangesAsync(ct);
        if (saveResult.IsFailure)
        {
            await _imageStorage.DeleteAsync(uploadResult.Value.StorageKey, StorageVisibility.Public, CancellationToken.None);
            return Result.Failure<VehicleImageDto>(saveResult.Error);
        }
        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        var urlResult = _imageStorage.GetUrl(uploadResult.Value.StorageKey, StorageVisibility.Public);
        if (urlResult.IsFailure)
            return Result.Failure<VehicleImageDto>(urlResult.Error);

        return Result.Success(new VehicleImageDto(
            addResult.Value,
            uploadResult.Value.StorageKey,
            urlResult.Value,
            vehicle.Images.Single(image => image.Id == addResult.Value).IsPrimary));
    }

    public async Task<Result> RemoveImageAsync(
        Guid vehicleId,
        Guid ownerId,
        Guid imageId,
        CancellationToken ct = default)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure(NotFound());
        var ownershipResult = vehicle.EnsureOwnedBy(ownerId);
        if (ownershipResult.IsFailure)
            return Result.Failure(ownershipResult.Error);

        var result = vehicle.RemoveImage(imageId);
        if (result.IsFailure)
            return Result.Failure(result.Error);

        var saveResult = await TrySaveVehicleChangesAsync(ct);
        if (saveResult.IsFailure)
            return saveResult;
        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        try
        {
            await _imageStorage.DeleteAsync(result.Value, StorageVisibility.Public, CancellationToken.None);
        }
        catch
        {
            // DB deletion already committed; storage cleanup failure should not fail the HTTP response.
        }

        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<VehicleImageDto>>> GetVehicleImagesAsync(
        Guid vehicleId, Guid ownerId, CancellationToken ct = default)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure<IReadOnlyList<VehicleImageDto>>(NotFound());
        var ownershipResult = vehicle.EnsureOwnedBy(ownerId);
        if (ownershipResult.IsFailure)
            return Result.Failure<IReadOnlyList<VehicleImageDto>>(ownershipResult.Error);

        var images = new List<VehicleImageDto>();
        foreach (var image in vehicle.Images.OrderByDescending(image => image.IsPrimary))
        {
            var urlResult = _imageStorage.GetUrl(image.StorageKey, StorageVisibility.Public);
            if (urlResult.IsFailure)
                return Result.Failure<IReadOnlyList<VehicleImageDto>>(urlResult.Error);
            images.Add(new VehicleImageDto(image.Id, image.StorageKey, urlResult.Value, image.IsPrimary));
        }

        return Result.Success<IReadOnlyList<VehicleImageDto>>(images);
    }

    public async Task<Result> SetPrimaryImageAsync(
        Guid vehicleId, Guid ownerId, Guid imageId, CancellationToken ct = default)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure(NotFound());
        var ownershipResult = vehicle.EnsureOwnedBy(ownerId);
        if (ownershipResult.IsFailure)
            return Result.Failure(ownershipResult.Error);

        var result = vehicle.SetPrimaryImage(imageId);
        if (result.IsFailure)
            return result;

        var saveResult = await TrySaveVehicleChangesAsync(ct);
        if (saveResult.IsFailure)
            return saveResult;
        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        return Result.Success();
    }

    public Task<Result<IReadOnlyList<BrandDto>>> GetBrandsAsync(CancellationToken ct = default) =>
        GetBrandsAsync(vehicleType: null, ct);

    public async Task<Result<IReadOnlyList<BrandDto>>> GetBrandsAsync(
        VehicleType? vehicleType,
        CancellationToken ct = default)
    {
        var cacheKey = BrandsCacheKey(vehicleType);
        if (_cacheService is not null)
        {
            var cached = await _cacheService.GetAsync<List<BrandDto>>(cacheKey, ct);
            if (cached is not null)
                return Result.Success<IReadOnlyList<BrandDto>>(cached);
        }

        var query = _dbContext.VehicleBrands.AsNoTracking();
        if (vehicleType.HasValue)
        {
            query = query.Where(brand =>
                _dbContext.VehicleModels.Any(model =>
                    model.BrandId == brand.Id && model.VehicleType == vehicleType.Value));
        }

        var brands = await query
            .OrderBy(brand => brand.Name)
            .Select(brand => new BrandDto(brand.Id, brand.Name))
            .ToListAsync(ct);

        if (_cacheService is not null)
            await _cacheService.SetAsync(cacheKey, brands, ReferenceCacheTtl, ct);

        return Result.Success<IReadOnlyList<BrandDto>>(brands);
    }

    public async Task<Result<BrandDto>> GetBrandAsync(Guid brandId, CancellationToken ct = default)
    {
        var brand = await _dbContext.VehicleBrands.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == brandId, ct);
        return brand is null
            ? Result.Failure<BrandDto>(BrandNotFound())
            : Result.Success(new BrandDto(brand.Id, brand.Name));
    }

    public async Task<Result<BrandDto>> CreateBrandAsync(CreateBrandDto dto, CancellationToken ct = default)
    {
        var createResult = VehicleBrand.Create(Guid.CreateVersion7(), dto.Name ?? string.Empty);
        if (createResult.IsFailure)
            return Result.Failure<BrandDto>(createResult.Error);
        var brand = createResult.Value;

        var normalizedBrand = brand.Name.ToLowerInvariant();
        var exists = await _dbContext.VehicleBrands.AnyAsync(item => item.Name.ToLower() == normalizedBrand, ct);
        if (exists)
            return Result.Failure<BrandDto>(FleetErrors.BrandDuplicate);

        await _dbContext.VehicleBrands.AddAsync(brand, ct);
        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (TryGetUniqueConstraintError(ex, out var error))
        {
            return Result.Failure<BrandDto>(error);
        }
        await InvalidateBrandsCacheAsync(ct);
        return Result.Success(new BrandDto(brand.Id, brand.Name));
    }

    public async Task<Result<BrandDto>> UpdateBrandAsync(Guid brandId, UpdateBrandDto dto, CancellationToken ct = default)
    {
        var brand = await _dbContext.VehicleBrands.FirstOrDefaultAsync(item => item.Id == brandId, ct);
        if (brand is null)
            return Result.Failure<BrandDto>(BrandNotFound());

        var candidateResult = VehicleBrand.Create(brandId, dto.Name ?? string.Empty);
        if (candidateResult.IsFailure)
            return Result.Failure<BrandDto>(candidateResult.Error);
        var name = candidateResult.Value.Name;

        var normalizedName = name.ToLowerInvariant();
        var duplicate = await _dbContext.VehicleBrands
            .AnyAsync(item => item.Id != brandId && item.Name.ToLower() == normalizedName, ct);
        if (duplicate)
            return Result.Failure<BrandDto>(FleetErrors.BrandDuplicate);

        var updateResult = brand.UpdateName(name);
        if (updateResult.IsFailure)
            return Result.Failure<BrandDto>(updateResult.Error);
        var affectedVehicles = await _dbContext.Vehicles
            .AsNoTracking()
            .Where(vehicle => vehicle.BrandId == brandId)
            .ToListAsync(ct);

        var publishedVehicles = affectedVehicles
            .Where(vehicle => vehicle.Status == VehicleStatus.Published)
            .ToList();

        var publishedEvents = new List<IIntegrationEvent>(publishedVehicles.Count);
        if (publishedVehicles.Count > 0)
        {
            var modelIds = publishedVehicles.Select(v => v.ModelId).Distinct().ToList();
            var modelNames = await _dbContext.VehicleModels
                .AsNoTracking()
                .Where(m => modelIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, m => m.Name, ct);

            foreach (var vehicle in publishedVehicles)
            {
                publishedEvents.Add(await BuildVehiclePublishedEventAsync(
                    vehicle,
                    ct,
                    brandNameOverride: brand.Name,
                    modelNameOverride: modelNames[vehicle.ModelId]));
            }
        }

        try
        {
            await _eventOutbox.SaveChangesAndPublishRangeAsync(_dbContext, publishedEvents, ct);
        }
        catch (DbUpdateException ex) when (TryGetUniqueConstraintError(ex, out var error))
        {
            return Result.Failure<BrandDto>(error);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<BrandDto>(FleetErrors.ConcurrencyConflict);
        }

        await InvalidateBrandsCacheAsync(ct);
        await InvalidateVehicleSummariesAsync(affectedVehicles, ct);
        return Result.Success(new BrandDto(brand.Id, brand.Name));
    }

    public async Task<Result> DeleteBrandAsync(Guid brandId, CancellationToken ct = default)
    {
        var brand = await _dbContext.VehicleBrands.FirstOrDefaultAsync(item => item.Id == brandId, ct);
        if (brand is null)
            return Result.Failure(BrandNotFound());

        if (await _dbContext.VehicleModels.AnyAsync(model => model.BrandId == brandId, ct))
            return Result.Failure(FleetErrors.BrandHasModels);
        if (await _dbContext.Vehicles.AnyAsync(vehicle => vehicle.BrandId == brandId, ct))
            return Result.Failure(FleetErrors.BrandHasVehicles);

        _dbContext.VehicleBrands.Remove(brand);
        await _dbContext.SaveChangesAsync(ct);
        await InvalidateBrandsCacheAsync(ct);
        return Result.Success();
    }

    public Task<Result<IReadOnlyList<ModelDto>>> GetModelsAsync(Guid? brandId = null, CancellationToken ct = default) =>
        GetModelsAsync(brandId, vehicleType: null, ct);

    public async Task<Result<IReadOnlyList<ModelDto>>> GetModelsAsync(
        Guid? brandId,
        VehicleType? vehicleType,
        CancellationToken ct = default)
    {
        var cacheKey = ModelsCacheKey(brandId, vehicleType);
        if (_cacheService is not null)
        {
            var cached = await _cacheService.GetAsync<List<ModelDto>>(cacheKey, ct);
            if (cached is not null)
                return Result.Success<IReadOnlyList<ModelDto>>(cached);
        }

        IQueryable<VehicleModel> query = _dbContext.VehicleModels.AsNoTracking();
        if (brandId.HasValue)
            query = query.Where(model => model.BrandId == brandId.Value);
        if (vehicleType.HasValue)
            query = query.Where(model => model.VehicleType == vehicleType.Value);

        var models = await query.OrderBy(model => model.Name)
            .Select(model => new ModelDto(model.Id, model.BrandId, model.Name, model.VehicleType))
            .ToListAsync(ct);

        if (_cacheService is not null)
            await _cacheService.SetAsync(cacheKey, models, ReferenceCacheTtl, ct);

        return Result.Success<IReadOnlyList<ModelDto>>(models);
    }

    public async Task<Result<ModelDto>> GetModelAsync(Guid modelId, CancellationToken ct = default)
    {
        var model = await _dbContext.VehicleModels.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == modelId, ct);
        return model is null
            ? Result.Failure<ModelDto>(ModelNotFound())
            : Result.Success(new ModelDto(model.Id, model.BrandId, model.Name, model.VehicleType));
    }

    public async Task<Result<ModelDto>> CreateModelAsync(CreateModelDto dto, CancellationToken ct = default)
    {
        var referenceResult = await ValidateBrandAsync(dto.BrandId, ct);
        if (referenceResult.IsFailure)
            return Result.Failure<ModelDto>(referenceResult.Error);

        var createResult = VehicleModel.Create(Guid.CreateVersion7(), dto.BrandId, dto.Name ?? string.Empty, dto.VehicleType);
        if (createResult.IsFailure)
            return Result.Failure<ModelDto>(createResult.Error);
        var model = createResult.Value;

        var normalizedModel = model.Name.ToLowerInvariant();
        var exists = await _dbContext.VehicleModels
            .AnyAsync(item => item.BrandId == dto.BrandId && item.Name.ToLower() == normalizedModel, ct);
        if (exists)
            return Result.Failure<ModelDto>(FleetErrors.ModelDuplicate);

        await _dbContext.VehicleModels.AddAsync(model, ct);
        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (TryGetUniqueConstraintError(ex, out var error))
        {
            return Result.Failure<ModelDto>(error);
        }
        await InvalidateModelsCacheAsync(model.BrandId, ct: ct);
        await InvalidateBrandsCacheAsync(ct);
        return Result.Success(new ModelDto(model.Id, model.BrandId, model.Name, model.VehicleType));
    }

    public async Task<Result<ModelDto>> UpdateModelAsync(Guid modelId, UpdateModelDto dto, CancellationToken ct = default)
    {
        var model = await _dbContext.VehicleModels.FirstOrDefaultAsync(item => item.Id == modelId, ct);
        if (model is null)
            return Result.Failure<ModelDto>(ModelNotFound());

        var referenceResult = await ValidateBrandAsync(dto.BrandId, ct);
        if (referenceResult.IsFailure)
            return Result.Failure<ModelDto>(referenceResult.Error);

        var candidateResult = VehicleModel.Create(modelId, dto.BrandId, dto.Name ?? string.Empty, dto.VehicleType);
        if (candidateResult.IsFailure)
            return Result.Failure<ModelDto>(candidateResult.Error);
        var name = candidateResult.Value.Name;

        var normalizedModelName = name.ToLowerInvariant();
        var duplicate = await _dbContext.VehicleModels
            .AnyAsync(item => item.Id != modelId && item.BrandId == dto.BrandId && item.Name.ToLower() == normalizedModelName, ct);
        if (duplicate)
            return Result.Failure<ModelDto>(FleetErrors.ModelDuplicate);

        var affectedVehicles = await _dbContext.Vehicles
            .Where(vehicle => vehicle.ModelId == modelId)
            .ToListAsync(ct);

        if (model.VehicleType != dto.VehicleType && affectedVehicles.Count > 0)
            return Result.Failure<ModelDto>(Error.Conflict("fleet.model_in_use", "Model vehicle type cannot be changed while vehicles reference it."));

        var previousBrandId = model.BrandId;
        var updateResult = model.Update(dto.BrandId, name, dto.VehicleType);
        if (updateResult.IsFailure)
            return Result.Failure<ModelDto>(updateResult.Error);

        foreach (var vehicle in affectedVehicles)
        {
            var updateVehicleResult = vehicle.UpdateDetails(
                dto.BrandId,
                modelId,
                vehicle.Transmission,
                vehicle.Seats,
                vehicle.Location,
                vehicle.Address,
                vehicle.VehicleType);
            if (updateVehicleResult.IsFailure)
                return Result.Failure<ModelDto>(updateVehicleResult.Error);
        }
        var publishedVehicles = affectedVehicles
            .Where(vehicle => vehicle.Status == VehicleStatus.Published)
            .ToList();

        var publishedEvents = new List<IIntegrationEvent>(publishedVehicles.Count);
        if (publishedVehicles.Count > 0)
        {
            var brand = await _dbContext.VehicleBrands
                .AsNoTracking()
                .SingleAsync(b => b.Id == dto.BrandId, ct);

            foreach (var vehicle in publishedVehicles)
            {
                publishedEvents.Add(await BuildVehiclePublishedEventAsync(
                    vehicle,
                    ct,
                    brandNameOverride: brand.Name,
                    modelNameOverride: model.Name));
            }
        }

        await _eventOutbox.SaveChangesAndPublishRangeAsync(_dbContext, publishedEvents, ct);
        await InvalidateModelsCacheAsync(dto.BrandId, previousBrandId, ct);
        await InvalidateBrandsCacheAsync(ct);
        await InvalidateVehicleSummariesAsync(affectedVehicles, ct);
        return Result.Success(new ModelDto(model.Id, model.BrandId, model.Name, model.VehicleType));
    }

    public async Task<Result> DeleteModelAsync(Guid modelId, CancellationToken ct = default)
    {
        var model = await _dbContext.VehicleModels.FirstOrDefaultAsync(item => item.Id == modelId, ct);
        if (model is null)
            return Result.Failure(ModelNotFound());
        if (await _dbContext.Vehicles.AnyAsync(vehicle => vehicle.ModelId == modelId, ct))
            return Result.Failure(FleetErrors.ModelInUse);

        var brandId = model.BrandId;
        _dbContext.VehicleModels.Remove(model);
        await _dbContext.SaveChangesAsync(ct);
        await InvalidateModelsCacheAsync(brandId, ct: ct);
        await InvalidateBrandsCacheAsync(ct);
        return Result.Success();
    }

    private async Task<Result> ValidateBrandAsync(Guid brandId, CancellationToken ct) =>
        await _dbContext.VehicleBrands.AnyAsync(brand => brand.Id == brandId, ct)
            ? Result.Success()
            : Result.Failure(BrandNotFound());

    private async Task<Result> ExecuteVehicleActionAsync(
        Guid vehicleId,
        Func<Vehicle, Result> action,
        CancellationToken ct)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure(NotFound());

        var result = action(vehicle);
        if (result.IsFailure)
            return result;

        var saveResult = await TrySaveVehicleChangesAsync(ct);
        if (saveResult.IsFailure)
            return saveResult;
        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        return Result.Success();
    }

    private static string VehicleSummaryCacheKey(Guid vehicleId) => $"fleet:v4:vehicle:summary:{vehicleId:D}";

    private static string BrandsCacheKey(VehicleType? vehicleType) =>
        vehicleType.HasValue ? $"fleet:brands:{vehicleType.Value}" : BrandsAllCacheKey;

    private static string ModelsCacheKey(Guid? brandId, VehicleType? vehicleType)
    {
        var brandPart = brandId.HasValue ? brandId.Value.ToString("D") : "all";
        var typePart = vehicleType.HasValue ? vehicleType.Value.ToString() : "all";
        return $"fleet:models:{brandPart}:{typePart}";
    }

    private async Task InvalidateVehicleSummaryAsync(Guid vehicleId, CancellationToken ct)
    {
        if (_cacheService is not null)
            await _cacheService.RemoveAsync(VehicleSummaryCacheKey(vehicleId), ct);
    }

    private async Task InvalidateBrandsCacheAsync(CancellationToken ct)
    {
        if (_cacheService is null)
            return;

        await _cacheService.RemoveAsync(BrandsAllCacheKey, ct);
        foreach (var type in Enum.GetValues<VehicleType>())
        {
            await _cacheService.RemoveAsync(BrandsCacheKey(type), ct);
        }
    }

    private async Task InvalidateModelsCacheAsync(Guid brandId, Guid? previousBrandId = null, CancellationToken ct = default)
    {
        if (_cacheService is null)
            return;

        await InvalidateModelsKeysForBrandAsync(null, ct);
        await InvalidateModelsKeysForBrandAsync(brandId, ct);
        if (previousBrandId.HasValue && previousBrandId.Value != brandId)
            await InvalidateModelsKeysForBrandAsync(previousBrandId.Value, ct);
    }

    private async Task InvalidateModelsKeysForBrandAsync(Guid? brandId, CancellationToken ct)
    {
        await _cacheService!.RemoveAsync(ModelsCacheKey(brandId, null), ct);
        foreach (var type in Enum.GetValues<VehicleType>())
        {
            await _cacheService.RemoveAsync(ModelsCacheKey(brandId, type), ct);
        }
    }
    
    private async Task<Result> ExecuteOwnerVehicleActionAsync(
        Guid vehicleId,
        Guid ownerId,
        Func<Vehicle, Result> action,
        CancellationToken ct)
    {
        var vehicle = await FindVehicleAsync(vehicleId, ct);
        if (vehicle is null)
            return Result.Failure(NotFound());
        var ownershipResult = vehicle.EnsureOwnedBy(ownerId);
        if (ownershipResult.IsFailure)
            return Result.Failure(ownershipResult.Error);

        var result = action(vehicle);
        if (result.IsFailure)
            return result;

        var saveResult = await TrySaveVehicleChangesAsync(ct);
        if (saveResult.IsFailure)
            return saveResult;
        await InvalidateVehicleSummaryAsync(vehicleId, ct);
        return Result.Success();
    }

    private async Task<Result> TrySaveVehicleChangesAsync(
        CancellationToken ct,
        IIntegrationEvent? integrationEvent = null)
    {
        try
        {
            if (integrationEvent is null)
            {
                await _dbContext.SaveChangesAsync(ct);
            }
            else
            {
                await _eventOutbox.SaveChangesAndPublishRangeAsync(_dbContext, [integrationEvent], ct);
            }

            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(FleetErrors.ConcurrencyConflict);
        }
    }

    private async Task<VehiclePublished> BuildVehiclePublishedEventAsync(
        Vehicle vehicle,
        CancellationToken ct,
        string? brandNameOverride = null,
        string? modelNameOverride = null)
    {
        var brandName = brandNameOverride ?? (await _dbContext.VehicleBrands.AsNoTracking()
            .SingleAsync(item => item.Id == vehicle.BrandId, ct)).Name;
        var modelName = modelNameOverride ?? (await _dbContext.VehicleModels.AsNoTracking()
            .SingleAsync(item => item.Id == vehicle.ModelId, ct)).Name;

        var primaryImageKey = vehicle.Images.FirstOrDefault(image => image.IsPrimary)?.StorageKey
            ?? await _dbContext.VehicleImages
                .AsNoTracking()
                .Where(image => image.VehicleId == vehicle.Id && image.IsPrimary)
                .Select(image => image.StorageKey)
                .FirstOrDefaultAsync(ct);

        return new VehiclePublished(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            vehicle.Id.Value,
            vehicle.OwnerId,
            brandName,
            modelName,
            vehicle.Seats,
            vehicle.Transmission.ToString(),
            vehicle.Location,
            vehicle.Address,
            vehicle.VehicleType.ToString(),
            primaryImageKey);
    }

    private async Task InvalidateVehicleSummariesAsync(
        IEnumerable<Vehicle> vehicles,
        CancellationToken ct)
    {
        foreach (var vehicle in vehicles)
        {
            await InvalidateVehicleSummaryAsync(vehicle.Id.Value, ct);
        }
    }

    private Task<Vehicle?> FindVehicleAsync(Guid vehicleId, CancellationToken ct) =>
        _dbContext.Vehicles.FirstOrDefaultAsync(
            vehicle => vehicle.Id == VehicleId.From(vehicleId), ct);

    private async Task<Result> ValidateReferencesAsync(
        Guid brandId,
        Guid modelId,
        VehicleType vehicleType,
        CancellationToken ct)
    {
        var brandExists = await _dbContext.VehicleBrands
            .AnyAsync(brand => brand.Id == brandId, ct);
        if (!brandExists)
            return Result.Failure(FleetErrors.BrandNotFound);

        var model = await _dbContext.VehicleModels
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == modelId, ct);
        if (model is null)
            return Result.Failure(FleetErrors.ModelNotFound);

        var brandResult = model.EnsureBelongsToBrand(brandId);
        if (brandResult.IsFailure)
            return brandResult;

        var typeResult = model.EnsureMatchesVehicleType(vehicleType);
        if (typeResult.IsFailure)
            return typeResult;

        return Result.Success();
    }

    private async Task<IReadOnlyList<VehicleSummaryDto>> ToSummariesAsync(
        IReadOnlyList<Vehicle> vehicles,
        CancellationToken ct,
        bool includeAllImages = false)
    {
        var brandIds = vehicles.Select(vehicle => vehicle.BrandId).Distinct().ToArray();
        var modelIds = vehicles.Select(vehicle => vehicle.ModelId).Distinct().ToArray();
        var brands = await _dbContext.VehicleBrands.AsNoTracking()
            .Where(brand => brandIds.Contains(brand.Id))
            .ToDictionaryAsync(brand => brand.Id, ct);
        var models = await _dbContext.VehicleModels.AsNoTracking()
            .Where(model => modelIds.Contains(model.Id))
            .ToDictionaryAsync(model => model.Id, ct);

        return vehicles.Select(vehicle => ToSummary(
            vehicle,
            brands.TryGetValue(vehicle.BrandId, out var brand) ? brand.Name : string.Empty,
            models.TryGetValue(vehicle.ModelId, out var model) ? model.Name : string.Empty,
            includeAllImages)).ToArray();
    }

    private async Task<VehicleSummaryDto> ToSummaryAsync(Vehicle vehicle, CancellationToken ct)
    {
        var brand = await _dbContext.VehicleBrands.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == vehicle.BrandId, ct);
        var model = await _dbContext.VehicleModels.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == vehicle.ModelId, ct);
        return ToSummary(vehicle, brand?.Name ?? string.Empty, model?.Name ?? string.Empty);
    }

    private VehicleSummaryDto ToSummary(Vehicle vehicle, string brandName, string modelName, bool includeAllImages = false)
    {
        var primaryImageKey = vehicle.Images.FirstOrDefault(image => image.IsPrimary)?.StorageKey;
        string? primaryImageUrl = null;
        if (primaryImageKey is not null)
        {
            var imageUrlResult = _imageStorage.GetUrl(primaryImageKey, StorageVisibility.Public);
            if (imageUrlResult.IsSuccess)
                primaryImageUrl = imageUrlResult.Value;
        }

        var imageUrls = new List<string>();
        if (includeAllImages || (vehicle.Status == VehicleStatus.Published && !vehicle.HiddenByAdmin))
        {
            foreach (var image in vehicle.Images.OrderByDescending(image => image.IsPrimary).ThenBy(image => image.Id))
            {
                if (image.IsPrimary && primaryImageUrl is not null)
                {
                    imageUrls.Add(primaryImageUrl);
                    continue;
                }

                var imageUrlResult = _imageStorage.GetUrl(image.StorageKey, StorageVisibility.Public);
                if (imageUrlResult.IsSuccess)
                    imageUrls.Add(imageUrlResult.Value);
            }
        }

        return new VehicleSummaryDto(
            vehicle.Id.Value,
            vehicle.OwnerId,
            vehicle.Status.ToString(),
            vehicle.BrandId,
            brandName,
            vehicle.ModelId,
            modelName,
            vehicle.PlateNumber,
            vehicle.Transmission.ToString(),
            vehicle.Seats,
            primaryImageKey,
            vehicle.Location,
            vehicle.Address,
            vehicle.VehicleType.ToString())
        {
            PrimaryImageUrl = primaryImageUrl,
            ImageUrls = imageUrls
        };
    }

    private static Error NotFound() =>
        Error.NotFound("fleet.not_found", "Vehicle not found.");

    private static Error BrandNotFound() =>
        Error.NotFound("fleet.brand_not_found", "Vehicle brand was not found.");

    private static Error ModelNotFound() =>
        Error.NotFound("fleet.model_not_found", "Vehicle model was not found.");

    private static bool TryGetUniqueConstraintError(
        DbUpdateException exception,
        out Error error)
    {
        if (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgresException)
        {
            error = postgresException.ConstraintName switch
            {
                "IX_vehicles_plate_number" => FleetErrors.PlateDuplicate,
                "IX_vehicle_brands_normalized_name" => FleetErrors.BrandDuplicate,
                "IX_vehicle_models_brand_id_normalized_name" => FleetErrors.ModelDuplicate,
                _ => Error.None
            };

            return error != Error.None;
        }

        error = Error.None;
        return false;
    }
}
