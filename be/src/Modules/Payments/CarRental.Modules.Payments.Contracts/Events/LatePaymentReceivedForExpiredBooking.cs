using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.Modules.Payments.Contracts.Enums;

namespace CarRental.Modules.Payments.Contracts.Events;

public sealed record LatePaymentReceivedForExpiredBooking(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid BookingId,
    Guid PaymentId,
    Guid CustomerId,
    Money Amount,
    PaymentMethod Method,
    string GatewayTransactionId,
    string Reason) : IntegrationEvent(EventId, OccurredAt);
