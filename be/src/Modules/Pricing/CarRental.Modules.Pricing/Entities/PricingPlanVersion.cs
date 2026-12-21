using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;

namespace CarRental.Modules.Pricing.Entities;

internal class PricingPlanVersion : Entity<Guid>
{
    public Guid VehicleId { get; private set; }
    public string Currency { get; private set; } = Money.DefaultCurrency;
    public string Config { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }

    private PricingPlanVersion() { }

    public PricingPlanVersion(Guid id, Guid vehicleId, string config, DateTimeOffset createdAt, string currency = Money.DefaultCurrency)
    {
        Id = id;
        VehicleId = vehicleId;
        Currency = string.IsNullOrWhiteSpace(currency) ? Money.DefaultCurrency : currency.Trim().ToUpperInvariant();
        Config = config;
        CreatedAt = createdAt;
    }
}
