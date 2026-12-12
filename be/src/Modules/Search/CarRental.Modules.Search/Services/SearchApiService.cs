using CarRental.Modules.Fleet.Contracts.Enums;
using CarRental.Modules.Search.Errors;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Redis;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Search.Contracts;
using CarRental.Modules.Search.Contracts.Dtos;
using CarRental.Modules.Search.Data;
using CarRental.Modules.Search.Entities;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Modules.Search.Services;

public sealed class SearchApiService : ISearchApi
{
    private readonly SearchDbContext _dbContext;
    private readonly ICacheService? _cacheService;

    public SearchApiService(SearchDbContext dbContext, ICacheService? cacheService = null)
    {
        _dbContext = dbContext;
        _cacheService = cacheService;
    }

    public async Task<Result<PagedVehicleSearchResultDto>> SearchVehiclesAsync(
        VehicleSearchRequest request,
        CancellationToken ct = default)
    {
        if (request.Page < 1 || request.PageSize is < 1 or > 100)
            return Result.Failure<PagedVehicleSearchResultDto>(
                SearchErrors.InvalidPaging);

        if (request.MinPrice.HasValue && request.MinPrice < 0 ||
            request.MaxPrice.HasValue && request.MaxPrice < 0 ||
            request.MinPrice.HasValue && request.MaxPrice.HasValue && request.MinPrice > request.MaxPrice)
            return Result.Failure<PagedVehicleSearchResultDto>(
                SearchErrors.InvalidPriceRange);

        GeoPoint? center = null;
        if (request.Latitude.HasValue || request.Longitude.HasValue || request.RadiusKm.HasValue)
        {
            if (!request.Latitude.HasValue || !request.Longitude.HasValue ||
                !request.RadiusKm.HasValue || request.RadiusKm <= 0)
                return Result.Failure<PagedVehicleSearchResultDto>(
                    SearchErrors.InvalidLocation);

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

        string? cacheKey = null;
        if (_cacheService is not null)
        {
            var version = await _cacheService.GetVersionAsync(SearchCacheKeys.VersionKey, ct);
            cacheKey = SearchCacheKeys.BuildQueryKey(version, request);
            var cached = await _cacheService.GetAsync<PagedVehicleSearchResultDto>(cacheKey, ct);
            if (cached is not null)
                return Result.Success(cached);
        }

        var query = _dbContext.VehicleSearchDocuments
            .AsNoTracking()
            .Where(VehicleSearchDocument.VisibleExpression);

        if (!string.IsNullOrWhiteSpace(request.Brand))
            query = query.Where(d => d.Brand.ToLower().Contains(request.Brand.Trim().ToLower()));
        if (!string.IsNullOrWhiteSpace(request.Model))
            query = query.Where(d => d.Model.ToLower().Contains(request.Model.Trim().ToLower()));
        if (request.Seats.HasValue)
            query = query.Where(d => d.Seats == request.Seats.Value);
        if (!string.IsNullOrWhiteSpace(request.Transmission))
            query = query.Where(d => d.Transmission == request.Transmission.Trim());
        if (parsedVehicleType.HasValue)
            query = query.Where(d => d.VehicleType == parsedVehicleType.Value.ToString());
        if (request.MinPrice.HasValue)
            query = query.Where(d => d.PriceFrom >= request.MinPrice.Value);
        if (request.MaxPrice.HasValue)
            query = query.Where(d => d.PriceFrom <= request.MaxPrice.Value);

        if (center is not null)
        {
            var radius = request.RadiusKm!.Value;
            var bounds = center.GetBoundingBox(radius);
            query = query.Where(d =>
                d.Location != null &&
                d.Location.Latitude >= bounds.MinLatitude &&
                d.Location.Latitude <= bounds.MaxLatitude &&
                d.Location.Longitude >= bounds.MinLongitude &&
                d.Location.Longitude <= bounds.MaxLongitude);
        }

        var documents = await query
            .OrderByDescending(d => d.AverageRating ?? 0)
            .ThenBy(d => d.PriceFrom)
            .ToListAsync(ct);

        var matchingVehicles = documents
            .Select(d => new
            {
                Document = d,
                DistanceKm = center is null ? 0 : d.Location!.DistanceToInKilometers(center)
            })
            .Where(item => center is null || item.DistanceKm <= request.RadiusKm)
            .ToList();

        var results = center is null
            ? matchingVehicles
            : matchingVehicles
                .OrderBy(item => item.DistanceKm)
                .ThenByDescending(item => item.Document.AverageRating ?? 0)
                .ThenBy(item => item.Document.PriceFrom)
                .ToList();

        var totalCount = results.Count;
        var items = results
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(item => ToDto(item.Document, item.DistanceKm))
            .ToList();

        var resultDto = new PagedVehicleSearchResultDto(
            items,
            request.Page,
            request.PageSize,
            totalCount,
            (int)Math.Ceiling(totalCount / (double)request.PageSize));

        if (_cacheService is not null && cacheKey is not null)
            await _cacheService.SetAsync(cacheKey, resultDto, SearchCacheKeys.SearchTtl, ct);

        return Result.Success(resultDto);
    }

    private static VehicleSearchResultDto ToDto(
        Entities.VehicleSearchDocument document,
        double distanceKm) =>
        new(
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
            document.VehicleType);
}
