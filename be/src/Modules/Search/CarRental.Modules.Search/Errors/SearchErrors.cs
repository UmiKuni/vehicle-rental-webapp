using CarRental.BuildingBlocks.Results;

namespace CarRental.Modules.Search.Errors;

internal static class SearchErrors
{
    public static Error InvalidPaging => Error.Validation("search.invalid_paging", "Page must be at least 1 and page size must be between 1 and 100.");

    public static Error InvalidPriceRange => Error.Validation("search.invalid_price_range", "Price range is invalid.");

    public static Error InvalidLocation => Error.Validation("search.invalid_location", "Latitude and longitude must both be provided, and radiusKm must be greater than zero when specified.");

    public static Error InvalidVehicleType => Error.Validation("search.invalid_vehicle_type", "Vehicle type must be 'Car' or 'Motorbike'.");

    public static Error InvalidTransmission => Error.Validation("search.invalid_transmission", "Transmission must be 'Auto' or 'Manual'.");

    public static Error InvalidDateRange => Error.Validation("search.invalid_date_range", "Both startTime and endTime are required and startTime must be earlier than endTime.");

}
