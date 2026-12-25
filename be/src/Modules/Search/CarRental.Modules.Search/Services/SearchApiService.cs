using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Redis;
using CarRental.BuildingBlocks.Results;
using CarRental.BuildingBlocks.Storage;
using CarRental.Modules.Availability.Contracts;
using CarRental.Modules.Fleet.Contracts.Enums;
using CarRental.Modules.Search.Contracts;
using CarRental.Modules.Search.Contracts.Dtos;
using CarRental.Modules.Search.Data;
using CarRental.Modules.Search.Entities;
using CarRental.Modules.Search.Errors;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace CarRental.Modules.Search.Services;

public sealed class SearchApiService : ISearchApi
{
    private readonly SearchDbContext _dbContext;
    private readonly ICacheService? _cacheService;
    private readonly IAvailabilityApi? _availabilityApi;
    private readonly IImageStorage? _imageStorage;

    public SearchApiService(
        SearchDbContext dbContext,
        ICacheService? cacheService = null,
        IAvailabilityApi? availabilityApi = null,
        IImageStorage? imageStorage = null)
    {
        _dbContext = dbContext;
        _cacheService = cacheService;
        _availabilityApi = availabilityApi;
        _imageStorage = imageStorage;
    }

    public async Task<Result<PagedVehicleSearchResultDto>> SearchVehiclesAsync(
        VehicleSearchRequest request,
        CancellationToken ct = default)
    {
        if (request.Page < 1 || request.PageSize is < 1 or > 100)
            return Result.Failure<PagedVehicleSearchResultDto>(SearchErrors.InvalidPaging);

        if (request.MinPrice.HasValue && request.MinPrice < 0 ||
            request.MaxPrice.HasValue && request.MaxPrice < 0 ||
            request.MinPrice.HasValue && request.MaxPrice.HasValue && request.MinPrice > request.MaxPrice)
            return Result.Failure<PagedVehicleSearchResultDto>(SearchErrors.InvalidPriceRange);

        GeoPoint? center = null;
        if (request.Latitude.HasValue || request.Longitude.HasValue || request.RadiusKm.HasValue)
        {
            if (!request.Latitude.HasValue || !request.Longitude.HasValue ||
                (request.RadiusKm.HasValue && request.RadiusKm.Value <= 0))
                return Result.Failure<PagedVehicleSearchResultDto>(SearchErrors.InvalidLocation);

            var centerResult = GeoPoint.Create(request.Latitude.Value, request.Longitude.Value);
            if (centerResult.IsFailure)
                return Result.Failure<PagedVehicleSearchResultDto>(centerResult.Error);

            center = centerResult.Value;
        }

        VehicleType? parsedVehicleType = null;
        if (!string.IsNullOrWhiteSpace(request.VehicleType))
        {
            var rawType = request.VehicleType.Trim();
            if (int.TryParse(rawType, out _) ||
                !Enum.TryParse<VehicleType>(rawType, ignoreCase: true, out var parsed) ||
                !Enum.IsDefined(parsed))
            {
                return Result.Failure<PagedVehicleSearchResultDto>(SearchErrors.InvalidVehicleType);
            }

            parsedVehicleType = parsed;
        }

        TransmissionType? parsedTransmission = null;
        if (!string.IsNullOrWhiteSpace(request.Transmission))
        {
            var rawTransmission = request.Transmission.Trim();
            if (int.TryParse(rawTransmission, out _) ||
                !Enum.TryParse<TransmissionType>(rawTransmission, ignoreCase: true, out var parsed) ||
                !Enum.IsDefined(parsed))
            {
                return Result.Failure<PagedVehicleSearchResultDto>(SearchErrors.InvalidTransmission);
            }

            parsedTransmission = parsed;
        }

        DateTimeRange? requestedRange = null;
        if (request.StartTime.HasValue || request.EndTime.HasValue)
        {
            if (!request.StartTime.HasValue || !request.EndTime.HasValue)
                return Result.Failure<PagedVehicleSearchResultDto>(SearchErrors.InvalidDateRange);

            var rangeResult = DateTimeRange.Create(request.StartTime.Value, request.EndTime.Value);
            if (rangeResult.IsFailure)
                return Result.Failure<PagedVehicleSearchResultDto>(SearchErrors.InvalidDateRange);

            requestedRange = rangeResult.Value;
        }

        var useCache = _cacheService is not null && requestedRange is null;
        string? cacheKey = null;
        if (useCache)
        {
            var version = await _cacheService!.GetVersionAsync(SearchCacheKeys.VersionKey, ct);
            cacheKey = SearchCacheKeys.BuildQueryKey(version, request);
            var cached = await _cacheService.GetAsync<PagedVehicleSearchResultDto>(cacheKey, ct);
            if (cached is not null)
                return Result.Success(cached);
        }

        var query = _dbContext.VehicleSearchDocuments
            .AsNoTracking()
            .Where(VehicleSearchDocument.VisibleExpression);

        var isNpgsql = _dbContext.Database.IsNpgsql();

        if (!string.IsNullOrWhiteSpace(request.Brand))
        {
            var brandPattern = request.Brand.Trim();
            query = isNpgsql
                ? query.Where(d => EF.Functions.ILike(d.Brand, $"%{brandPattern}%"))
                : query.Where(d => d.Brand.ToLower().Contains(brandPattern.ToLower()));
        }

        if (!string.IsNullOrWhiteSpace(request.Model))
        {
            var modelPattern = request.Model.Trim();
            query = isNpgsql
                ? query.Where(d => EF.Functions.ILike(d.Model, $"%{modelPattern}%"))
                : query.Where(d => d.Model.ToLower().Contains(modelPattern.ToLower()));
        }

        if (request.Seats.HasValue)
            query = query.Where(d => d.Seats == request.Seats.Value);
        if (parsedTransmission.HasValue)
            query = query.Where(d => d.Transmission == parsedTransmission.Value.ToString());
        if (parsedVehicleType.HasValue)
            query = query.Where(d => d.VehicleType == parsedVehicleType.Value.ToString());
        if (request.MinPrice.HasValue)
            query = query.Where(d => d.PriceFrom >= request.MinPrice.Value);
        if (request.MaxPrice.HasValue)
            query = query.Where(d => d.PriceFrom <= request.MaxPrice.Value);

        if (requestedRange is not null && _availabilityApi is not null)
        {
            var unavailableResult = await _availabilityApi.GetUnavailableVehicleIdsAsync(requestedRange, ct);
            if (unavailableResult.IsFailure)
                return Result.Failure<PagedVehicleSearchResultDto>(unavailableResult.Error);

            if (unavailableResult.Value.Count > 0)
            {
                var busyIds = unavailableResult.Value;
                query = query.Where(d => !busyIds.Contains(d.Id));
            }
        }

        int totalCount;
        List<VehicleSearchResultDto> items;

        if (center is null)
        {
            totalCount = await query.CountAsync(ct);
            var pagedDocs = await query
                .OrderByDescending(d => d.AverageRating ?? 0)
                .ThenBy(d => d.PriceFrom)
                .Skip((request.Page - 1) * request.PageSize)
                .Take(request.PageSize)
                .ToListAsync(ct);

            items = pagedDocs.Select(d => ToDto(d, null)).ToList();
        }
        else if (isNpgsql)
        {
            var centerPoint = new Point(center.Longitude, center.Latitude) { SRID = 4326 };

            var geoQuery = query.Where(d => d.GeoLocation != null);
            if (request.RadiusKm.HasValue)
            {
                var radiusMeters = request.RadiusKm.Value * 1000.0;
                geoQuery = geoQuery.Where(d => d.GeoLocation!.IsWithinDistance(centerPoint, radiusMeters));
            }

            totalCount = await geoQuery.CountAsync(ct);
            var pagedDocs = await geoQuery
                .OrderBy(d => d.GeoLocation!.Distance(centerPoint))
                .ThenByDescending(d => d.AverageRating ?? 0)
                .ThenBy(d => d.PriceFrom)
                .Skip((request.Page - 1) * request.PageSize)
                .Take(request.PageSize)
                .Select(d => new
                {
                    Document = d,
                    DistanceKm = d.GeoLocation!.Distance(centerPoint) / 1000.0
                })
                .ToListAsync(ct);

            items = pagedDocs.Select(x => ToDto(x.Document, x.DistanceKm)).ToList();
        }
        else
        {
            var candidatesQuery = query.Where(d => d.Location != null);
            if (request.RadiusKm.HasValue)
            {
                var bounds = center.GetBoundingBox(request.RadiusKm.Value);
                candidatesQuery = candidatesQuery.Where(d =>
                    d.Location!.Latitude >= bounds.MinLatitude &&
                    d.Location.Latitude <= bounds.MaxLatitude &&
                    d.Location.Longitude >= bounds.MinLongitude &&
                    d.Location.Longitude <= bounds.MaxLongitude);
            }

            var candidates = await candidatesQuery.ToListAsync(ct);

            var matchingQuery = candidates
                .Select(d => new
                {
                    Document = d,
                    DistanceKm = d.Location!.DistanceToInKilometers(center)
                });

            if (request.RadiusKm.HasValue)
            {
                var radius = request.RadiusKm.Value;
                matchingQuery = matchingQuery.Where(item => item.DistanceKm <= radius);
            }

            var matching = matchingQuery
                .OrderBy(item => item.DistanceKm)
                .ThenByDescending(item => item.Document.AverageRating ?? 0)
                .ThenBy(item => item.Document.PriceFrom)
                .ToList();

            totalCount = matching.Count;
            items = matching
                .Skip((request.Page - 1) * request.PageSize)
                .Take(request.PageSize)
                .Select(item => ToDto(item.Document, item.DistanceKm))
                .ToList();
        }

        var resultDto = new PagedVehicleSearchResultDto(
            items,
            request.Page,
            request.PageSize,
            totalCount,
            (int)Math.Ceiling(totalCount / (double)request.PageSize));

        if (useCache && cacheKey is not null)
            await _cacheService!.SetAsync(cacheKey, resultDto, SearchCacheKeys.SearchTtl, ct);

        return Result.Success(resultDto);
    }

    private VehicleSearchResultDto ToDto(
        VehicleSearchDocument document,
        double? distanceKm)
    {
        string? primaryImageUrl = null;
        if (!string.IsNullOrWhiteSpace(document.PrimaryImageKey) && _imageStorage is not null)
        {
            var urlResult = _imageStorage.GetUrl(document.PrimaryImageKey, StorageVisibility.Public);
            if (urlResult.IsSuccess)
                primaryImageUrl = urlResult.Value;
        }

        return new VehicleSearchResultDto(
            document.VehicleId,
            document.Brand,
            document.Model,
            document.Seats,
            document.Transmission,
            document.Location!,
            document.Address,
            document.PriceFrom!.Value,
            document.AverageRating ?? 0,
            document.TotalReviews,
            distanceKm,
            document.VehicleType,
            primaryImageUrl);
    }
}
