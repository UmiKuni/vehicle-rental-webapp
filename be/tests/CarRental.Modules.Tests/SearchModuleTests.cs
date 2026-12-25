using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.Modules.Search.Contracts.Dtos;
using CarRental.Modules.Search.Entities;
using CarRental.Modules.Search.Services;
using FluentAssertions;
using Xunit;

namespace CarRental.Modules.Tests;

public class SearchModuleTests
{
    private static readonly Guid VehicleId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly GeoPoint HanoiLocation = GeoPoint.Create(21.0285, 105.8542).Value;

    [Fact]
    public void ApplyPublished_ShouldSetProperties_AndMarkAsPublished()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);

        var applied = doc.ApplyPublished("Toyota", "Vios", 5, "Automatic", HanoiLocation, "Hoan Kiem, Hanoi", Now);

        applied.Should().BeTrue();
        doc.IsPublished.Should().BeTrue();
        doc.Brand.Should().Be("Toyota");
        doc.Model.Should().Be("Vios");
        doc.Seats.Should().Be(5);
        doc.Transmission.Should().Be("Automatic");
        doc.VehicleType.Should().Be("Car");
        doc.Location.Should().Be(HanoiLocation);
        doc.Address.Should().Be("Hoan Kiem, Hanoi");
        doc.LastFleetEventAt.Should().Be(Now);

        var bikeDoc = VehicleSearchDocument.Create(Guid.NewGuid());
        bikeDoc.ApplyPublished("Honda", "Vision", 2, "Auto", HanoiLocation, "Ba Dinh, Hanoi", Now, "Motorbike").Should().BeTrue();
        bikeDoc.VehicleType.Should().Be("Motorbike");
    }

    [Fact]
    public void ApplyPublished_WithStaleEvent_ShouldBeIgnored()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);
        doc.ApplyPublished("Toyota", "Vios", 5, "Automatic", HanoiLocation, "Hoan Kiem, Hanoi", Now);

        var staleResult = doc.ApplyPublished("Honda", "City", 5, "Manual", HanoiLocation, "Old Address", Now.AddMinutes(-5));

        staleResult.Should().BeFalse();
        doc.Brand.Should().Be("Toyota");
        doc.Model.Should().Be("Vios");
        doc.Transmission.Should().Be("Automatic");
    }

    [Fact]
    public void ApplyPublished_WithNewerEvent_ShouldOverwriteExistingData()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);
        doc.ApplyPublished("Toyota", "Vios", 5, "Automatic", HanoiLocation, "Old Address", Now);

        var newerTime = Now.AddHours(1);
        var newerLocation = GeoPoint.Create(10.7769, 106.7009).Value;
        var updated = doc.ApplyPublished("Toyota", "Camry", 5, "Automatic", newerLocation, "District 1, HCMC", newerTime);

        updated.Should().BeTrue();
        doc.Model.Should().Be("Camry");
        doc.Location.Should().Be(newerLocation);
        doc.Address.Should().Be("District 1, HCMC");
        doc.LastFleetEventAt.Should().Be(newerTime);
    }

    [Fact]
    public void ApplyUnpublished_ShouldMarkAsUnpublished()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);
        doc.ApplyPublished("Toyota", "Vios", 5, "Automatic", HanoiLocation, "Hoan Kiem, Hanoi", Now);

        var unpublishResult = doc.ApplyUnpublished(Now.AddMinutes(10));

        unpublishResult.Should().BeTrue();
        doc.IsPublished.Should().BeFalse();
        doc.LastFleetEventAt.Should().Be(Now.AddMinutes(10));
    }

    [Fact]
    public void ApplyUnpublished_WithStaleEvent_ShouldBeIgnored()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);
        doc.ApplyPublished("Toyota", "Vios", 5, "Automatic", HanoiLocation, "Hoan Kiem, Hanoi", Now);

        var staleResult = doc.ApplyUnpublished(Now.AddMinutes(-10));

        staleResult.Should().BeFalse();
        doc.IsPublished.Should().BeTrue();
    }

    [Fact]
    public void ApplyPrice_ShouldUpdatePriceFrom()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);

        var applied = doc.ApplyPrice(750_000m, Now);

        applied.Should().BeTrue();
        doc.PriceFrom.Should().Be(750_000m);
        doc.LastPricingEventAt.Should().Be(Now);
    }

    [Fact]
    public void ApplyPrice_WithStaleEvent_ShouldBeIgnored()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);
        doc.ApplyPrice(750_000m, Now);

        var stale = doc.ApplyPrice(600_000m, Now.AddMinutes(-10));

        stale.Should().BeFalse();
        doc.PriceFrom.Should().Be(750_000m);
    }

    [Fact]
    public void ApplyRating_ShouldUpdateRatingAndReviews()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);

        var applied = doc.ApplyRating(4.85m, 24, Now);

        applied.Should().BeTrue();
        doc.AverageRating.Should().Be(4.85m);
        doc.TotalReviews.Should().Be(24);
        doc.LastRatingEventAt.Should().Be(Now);
    }

    [Fact]
    public void ApplyRating_WithStaleEvent_ShouldBeIgnored()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);
        doc.ApplyRating(4.85m, 24, Now);

        var stale = doc.ApplyRating(3.5m, 5, Now.AddMinutes(-15));

        stale.Should().BeFalse();
        doc.AverageRating.Should().Be(4.85m);
        doc.TotalReviews.Should().Be(24);
    }

    [Fact]
    public void IsVisible_ShouldBeTrue_OnlyWhenPublishedAndPriceFromNotNull()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);
        doc.ApplyPublished("Mazda", "CX-5", 5, "Automatic", HanoiLocation, "Ba Dinh, Hanoi", Now);
        doc.ApplyPrice(900_000m, Now);

        doc.IsVisible.Should().BeTrue();
    }

    [Fact]
    public void IsVisible_ShouldBeFalse_WhenPublishedButPriceIsNull()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);
        doc.ApplyPublished("Mazda", "CX-5", 5, "Automatic", HanoiLocation, "Ba Dinh, Hanoi", Now);

        doc.IsVisible.Should().BeFalse();
    }

    [Fact]
    public void IsVisible_ShouldBeFalse_WhenUnpublishedEvenIfPriceExists()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);
        doc.ApplyPublished("Mazda", "CX-5", 5, "Automatic", HanoiLocation, "Ba Dinh, Hanoi", Now);
        doc.ApplyPrice(900_000m, Now);
        doc.ApplyUnpublished(Now.AddMinutes(5));

        doc.IsVisible.Should().BeFalse();
    }

    [Fact]
    public void VisibleExpression_ShouldMatchDomainVisibility()
    {
        var doc = VehicleSearchDocument.Create(VehicleId);
        doc.ApplyPublished("Mazda", "CX-5", 5, "Automatic", HanoiLocation, "Ba Dinh, Hanoi", Now);

        VehicleSearchDocument.VisibleExpression.Compile()(doc).Should().Be(doc.IsVisible);

        doc.ApplyPrice(900_000m, Now);
        VehicleSearchDocument.VisibleExpression.Compile()(doc).Should().Be(doc.IsVisible);
    }

    // =========================================================================
    // SearchApiService Input Validation Tests
    // =========================================================================

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task SearchVehicles_WithInvalidPaging_ShouldFail(int page, int pageSize)
    {
        var service = new SearchApiService(null!);
        var request = new VehicleSearchRequest(Page: page, PageSize: pageSize);

        var result = await service.SearchVehiclesAsync(request);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("search.invalid_paging");
    }

    [Fact]
    public async Task SearchVehicles_WithNegativeMinPrice_ShouldFail()
    {
        var service = new SearchApiService(null!);
        var request = new VehicleSearchRequest(MinPrice: -100);

        var result = await service.SearchVehiclesAsync(request);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("search.invalid_price_range");
    }

    [Fact]
    public async Task SearchVehicles_WithMinPriceGreaterThanMaxPrice_ShouldFail()
    {
        var service = new SearchApiService(null!);
        var request = new VehicleSearchRequest(MinPrice: 1_000_000, MaxPrice: 500_000);

        var result = await service.SearchVehiclesAsync(request);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("search.invalid_price_range");
    }

    [Fact]
    public async Task SearchVehicles_WithIncompleteLocation_ShouldFail()
    {
        var service = new SearchApiService(null!);

        // Latitude provided without longitude
        var req1 = new VehicleSearchRequest(Latitude: 10.7769);
        var res1 = await service.SearchVehiclesAsync(req1);
        res1.IsSuccess.Should().BeFalse();
        res1.Error.Code.Should().Be("search.invalid_location");

        // Longitude provided without latitude
        var req2 = new VehicleSearchRequest(Longitude: 106.7009);
        var res2 = await service.SearchVehiclesAsync(req2);
        res2.IsSuccess.Should().BeFalse();
        res2.Error.Code.Should().Be("search.invalid_location");

        // Radius without coordinates
        var req3 = new VehicleSearchRequest(RadiusKm: 10);
        var res3 = await service.SearchVehiclesAsync(req3);
        res3.IsSuccess.Should().BeFalse();
        res3.Error.Code.Should().Be("search.invalid_location");

        // Coordinates with zero radius
        var req4 = new VehicleSearchRequest(Latitude: 10.7769, Longitude: 106.7009, RadiusKm: 0);
        var res4 = await service.SearchVehiclesAsync(req4);
        res4.IsSuccess.Should().BeFalse();
        res4.Error.Code.Should().Be("search.invalid_location");

        // Coordinates with negative radius
        var req5 = new VehicleSearchRequest(Latitude: 10.7769, Longitude: 106.7009, RadiusKm: -5);
        var res5 = await service.SearchVehiclesAsync(req5);
        res5.IsSuccess.Should().BeFalse();
        res5.Error.Code.Should().Be("search.invalid_location");
    }

    [Fact]
    public async Task SearchVehicles_WithOutOfRangeCoordinates_ShouldFail()
    {
        var service = new SearchApiService(null!);
        var request = new VehicleSearchRequest(Latitude: 95.0, Longitude: 106.7009, RadiusKm: 10);

        var result = await service.SearchVehiclesAsync(request);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("geopoint.invalid_latitude");
    }

    // =========================================================================
    // SearchCacheKeys Tests
    // =========================================================================

    [Fact]
    public void SearchCacheKeys_BuildQueryKey_ShouldBeDeterministicAndVersionScoped()
    {
        var req1 = new VehicleSearchRequest(Brand: " Toyota ", Model: "Vios", Seats: 5, Page: 1, PageSize: 20);
        var req2 = new VehicleSearchRequest(Brand: "toyota", Model: " vios ", Seats: 5, Page: 1, PageSize: 20);

        var keyV0A = SearchCacheKeys.BuildQueryKey(0, req1);
        var keyV0B = SearchCacheKeys.BuildQueryKey(0, req2);
        var keyV1 = SearchCacheKeys.BuildQueryKey(1, req1);

        keyV0A.Should().Be(keyV0B);
        keyV0A.Should().StartWith("search:v0:");
        keyV1.Should().StartWith("search:v1:");
        keyV1.Should().NotBe(keyV0A);
    }

    [Theory]
    [InlineData("Truck")]
    [InlineData("0")]
    [InlineData("1")]
    public async Task SearchVehicles_WithInvalidVehicleType_ShouldFail(string invalidType)
    {
        var service = new SearchApiService(null!);
        var request = new VehicleSearchRequest(VehicleType: invalidType);

        var result = await service.SearchVehiclesAsync(request);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("search.invalid_vehicle_type");
    }

    [Fact]
    public void SearchCacheKeys_BuildQueryKey_ShouldSeparateCarAndMotorbikeAndNormalizeCase()
    {
        var carReq = new VehicleSearchRequest(VehicleType: "Car", Page: 1, PageSize: 20);
        var bikeReqLower = new VehicleSearchRequest(VehicleType: "motorbike", Page: 1, PageSize: 20);
        var bikeReqTrimmed = new VehicleSearchRequest(VehicleType: " Motorbike ", Page: 1, PageSize: 20);

        var carKey = SearchCacheKeys.BuildQueryKey(0, carReq);
        var bikeKey1 = SearchCacheKeys.BuildQueryKey(0, bikeReqLower);
        var bikeKey2 = SearchCacheKeys.BuildQueryKey(0, bikeReqTrimmed);

        carKey.Should().NotBe(bikeKey1);
        bikeKey1.Should().Be(bikeKey2);
    }

    [Fact]
    public void SearchCacheKeys_BuildQueryKey_ShouldRoundCoordinatesAndIncludeRadius()
    {
        var jitterA = new VehicleSearchRequest(Latitude: 10.77691, Longitude: 106.70091, RadiusKm: 25, Page: 1, PageSize: 20);
        var jitterB = new VehicleSearchRequest(Latitude: 10.77689, Longitude: 106.70089, RadiusKm: 25, Page: 1, PageSize: 20);
        var moved = new VehicleSearchRequest(Latitude: 10.780, Longitude: 106.701, RadiusKm: 25, Page: 1, PageSize: 20);
        var noRadius = new VehicleSearchRequest(Latitude: 10.77691, Longitude: 106.70091, RadiusKm: null, Page: 1, PageSize: 20);

        var keyA = SearchCacheKeys.BuildQueryKey(0, jitterA);
        var keyB = SearchCacheKeys.BuildQueryKey(0, jitterB);
        var keyMoved = SearchCacheKeys.BuildQueryKey(0, moved);
        var keyNoRadius = SearchCacheKeys.BuildQueryKey(0, noRadius);

        keyA.Should().Be(keyB);
        keyMoved.Should().NotBe(keyA);
        keyNoRadius.Should().NotBe(keyA);
    }
}
