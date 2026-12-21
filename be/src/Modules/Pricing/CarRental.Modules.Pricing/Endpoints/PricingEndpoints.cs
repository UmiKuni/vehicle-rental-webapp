using System.Security.Claims;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.BuildingBlocks.Validation;
using CarRental.Modules.Audit.Contracts;
using CarRental.Modules.Pricing.Contracts;
using CarRental.Modules.Pricing.Contracts.Dtos;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace CarRental.Modules.Pricing.Endpoints;

public static class PricingEndpoints
{
    public static IEndpointRouteBuilder MapPricingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/pricing")
            .WithTags("Pricing");

        group.MapGet("/vehicles/{vehicleId:guid}", async (
            Guid vehicleId,
            IPricingApi api,
            CancellationToken ct) =>
            (await api.GetPricingAsync(vehicleId, ct)).ToHttpResult())
            .WithName("GetVehiclePricing")
            .WithSummary("Get the active pricing configuration for a vehicle")
            .Produces<PricingPlanDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/quotes", async (
            PricingQuoteRequest request,
            IPricingApi api,
            CancellationToken ct) =>
        {
            var periodResult = DateTimeRange.Create(request.StartTime, request.EndTime);
            if (periodResult.IsFailure)
                return periodResult.ToHttpResult();

            return (await api.GetQuoteAsync(request.VehicleId, periodResult.Value, ct)).ToHttpResult();
        })
        .WithValidation<PricingQuoteRequest>()
        .WithName("GetPricingQuote")
        .WithSummary("Calculate a rental quote for a vehicle and period")
        .Produces<QuoteDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/vehicles/{vehicleId:guid}", async (
            Guid vehicleId,
            ConfigurePricingDto request,
            ClaimsPrincipal principal,
            IPricingApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            var dto = request with { OwnerId = ownerId };
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "ConfigurePricing",
                entityName: "VehiclePricing",
                getEntityId: p => p.VehicleId.ToString(),
                execute: () => api.ConfigurePricingAsync(vehicleId, dto, ct),
                captureBeforeState: async () =>
                {
                    var existing = await api.GetPricingAsync(vehicleId, ct);
                    return existing.IsSuccess
                        ? new
                        {
                            existing.Value.VehicleId,
                            Currency = existing.Value.WeekdayRate.Currency,
                            WeekdayRate = existing.Value.WeekdayRate.Amount,
                            WeekendRate = existing.Value.WeekendRate.Amount,
                            HourlyRate = existing.Value.HourlyRate?.Amount,
                            DepositAmount = existing.Value.DepositAmount.Amount,
                            existing.Value.KmLimit,
                            FeeRules = existing.Value.FeeRules.Select(f => new { f.Type, Amount = f.Amount.Amount, f.Amount.Currency }).ToArray()
                        }
                        : null;
                },
                captureAfterState: p => new
                {
                    p.VehicleId,
                    Currency = p.WeekdayRate.Currency,
                    WeekdayRate = p.WeekdayRate.Amount,
                    WeekendRate = p.WeekendRate.Amount,
                    HourlyRate = p.HourlyRate?.Amount,
                    DepositAmount = p.DepositAmount.Amount,
                    p.KmLimit,
                    FeeRules = p.FeeRules.Select(f => new { f.Type, Amount = f.Amount.Amount, f.Amount.Currency }).ToArray()
                },
                actorId: ownerId,
                ct: ct);
            return result.ToHttpResult();
        })
            .WithValidation<ConfigurePricingDto>()
            .WithName("ConfigureVehiclePricing")
            .WithSummary("Configure hourly/daily rental pricing, deposit, fees, kilometre limit, and conditions")
            .Produces<PricingPlanDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization("OwnerOnly");

        return app;
    }

    private static Guid GetUserId(ClaimsPrincipal principal)
    {
        var claim = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claim, out var userId)
            ? userId
            : throw new UnauthorizedAccessException("The authenticated user identifier is invalid.");
    }
}
