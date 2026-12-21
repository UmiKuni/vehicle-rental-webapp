using CarRental.BuildingBlocks.Domain;
using CarRental.Modules.Payments.Contracts.Enums;

namespace CarRental.Modules.Payments.Entities;

internal sealed class PaymentAttempt : Entity<Guid>
{
    public Guid PaymentId { get; private set; }
    public PaymentMethod Method { get; private set; }
    public string GatewayReferenceId { get; private set; } = string.Empty;
    public string? GatewayCurrency { get; private set; }
    public decimal? GatewayAmount { get; private set; }
    public decimal? ExchangeRateSnapshot { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private PaymentAttempt() { }

    public PaymentAttempt(
        Guid id,
        Guid paymentId,
        PaymentMethod method,
        string gatewayReferenceId,
        string? gatewayCurrency,
        decimal? gatewayAmount,
        decimal? exchangeRateSnapshot,
        DateTimeOffset createdAt)
    {
        Id = id;
        PaymentId = paymentId;
        Method = method;
        GatewayReferenceId = gatewayReferenceId.Trim();
        GatewayCurrency = string.IsNullOrWhiteSpace(gatewayCurrency) ? null : gatewayCurrency.Trim().ToUpperInvariant();
        GatewayAmount = gatewayAmount;
        ExchangeRateSnapshot = exchangeRateSnapshot;
        CreatedAt = createdAt;
    }
}
