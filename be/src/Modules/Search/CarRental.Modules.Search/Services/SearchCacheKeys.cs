using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CarRental.Modules.Search.Contracts.Dtos;

namespace CarRental.Modules.Search.Services;

internal static class SearchCacheKeys
{
    public const string VersionKey = "search:version";
    public static readonly TimeSpan SearchTtl = TimeSpan.FromSeconds(45);

    public static string BuildQueryKey(long version, VehicleSearchRequest request)
    {
        var minPrice = request.MinPrice?.ToString("G29", CultureInfo.InvariantCulture);
        var maxPrice = request.MaxPrice?.ToString("G29", CultureInfo.InvariantCulture);
        var latitude = request.Latitude.HasValue
            ? Math.Round(request.Latitude.Value, 3, MidpointRounding.AwayFromZero).ToString("F3", CultureInfo.InvariantCulture)
            : null;
        var longitude = request.Longitude.HasValue
            ? Math.Round(request.Longitude.Value, 3, MidpointRounding.AwayFromZero).ToString("F3", CultureInfo.InvariantCulture)
            : null;
        var radiusKm = request.RadiusKm?.ToString("G15", CultureInfo.InvariantCulture);
        var canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"{request.Brand?.Trim().ToLowerInvariant()}|{request.Model?.Trim().ToLowerInvariant()}|{request.Seats}|{request.Transmission?.Trim().ToLowerInvariant()}|{request.VehicleType?.Trim().ToLowerInvariant()}|{minPrice}|{maxPrice}|{latitude}|{longitude}|{radiusKm}|{request.Page}|{request.PageSize}");

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        var queryHash = Convert.ToHexStringLower(hashBytes);
        return $"search:v{version}:{queryHash}";
    }
}
