using System.Security.Claims;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.BuildingBlocks.Validation;
using CarRental.Modules.Audit.Contracts;
using CarRental.Modules.Availability.Contracts;
using CarRental.Modules.Availability.Contracts.Dtos;
using CarRental.Modules.Availability.Contracts.Enums;
using CarRental.Modules.Availability.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace CarRental.Modules.Availability.Endpoints;

public static class AvailabilityEndpoints
{
    public static IEndpointRouteBuilder MapAvailabilityEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/availability")
            .WithTags("Availability");

        group.MapGet("/vehicles/{vehicleId:guid}/check", async (
            Guid vehicleId,
            DateTimeOffset? start,
            DateTimeOffset? end,
            IAvailabilityApi api,
            CancellationToken ct) =>
        {
            var rangeResult = CreateRange(start, end);
            if (rangeResult.IsFailure)
                return rangeResult.ToHttpResult();

            return (await api.CheckVehicleAvailabilityAsync(vehicleId, rangeResult.Value, ct)).ToHttpResult();
        })
        .WithName("CheckVehicleAvailability")
        .WithSummary("Check vehicle availability for a given date range")
        .WithDescription("Checks whether a vehicle is free to be rented within the requested time range or collides with existing bookings/holds/blocks.")
        .Produces<AvailabilityCheckResultDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/vehicles/{vehicleId:guid}/calendar", async (
            Guid vehicleId,
            DateTimeOffset? from,
            DateTimeOffset? to,
            ClaimsPrincipal principal,
            IAvailabilityApi api,
            CancellationToken ct) =>
        {
            Guid? callerId = Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedId)
                ? parsedId
                : null;
            var isAdmin = principal.IsInRole("Admin");
            return (await api.GetCalendarAsync(vehicleId, from, to, callerId, isAdmin, ct)).ToHttpResult();
        })
        .WithName("GetVehicleCalendar")
        .WithSummary("Get vehicle calendar and blocked schedule entries")
        .WithDescription("Retrieves all booked periods, temporary holds, maintenance blocks, and owner-blocked dates for a vehicle within a date range.")
        .Produces<IReadOnlyList<CalendarEntryDto>>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapPost("/vehicles/{vehicleId:guid}/blocks", async (
            Guid vehicleId,
            BlockScheduleRequest request,
            ClaimsPrincipal principal,
            IAvailabilityApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var rangeResult = CreateRange(request.StartTime, request.EndTime);
            if (rangeResult.IsFailure)
                return rangeResult.ToHttpResult();

            var ownerId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "CreateAvailabilityBlock",
                entityName: "AvailabilityBlock",
                getEntityId: entry => entry.Id.ToString(),
                execute: () => api.BlockAsync(
                    vehicleId,
                    ownerId,
                    rangeResult.Value,
                    request.Reason,
                    request.Type ?? CalendarEntryType.OwnerBlocked,
                    ct),
                captureAfterState: entry => new { entry.Id, entry.VehicleId, entry.StartTime, entry.EndTime, entry.Type, entry.Note },
                actorId: ownerId,
                ct: ct);

            return result.ToCreatedHttpResult(_ => $"/api/availability/vehicles/{vehicleId}/calendar");
        })
        .WithValidation<BlockScheduleRequest>()
        .WithName("BlockVehicleSchedule")
        .RequireAuthorization("OwnerOnly")
        .WithSummary("Block vehicle schedule manually")
        .WithDescription("Allows vehicle owners to manually block dates for personal use or scheduled maintenance.")
        .Produces<CalendarEntryDto>(StatusCodes.Status201Created)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/blocks/{blockId:guid}", async (
            Guid blockId,
            ClaimsPrincipal principal,
            IAvailabilityApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "DeleteAvailabilityBlock",
                entityName: "AvailabilityBlock",
                entityId: blockId.ToString(),
                execute: () => api.UnblockAsync(blockId, ownerId, ct),
                captureAfterState: () => new { BlockId = blockId, UnblockedBy = ownerId },
                actorId: ownerId,
                ct: ct);
            return result.ToHttpResult();
        })
        .WithName("UnblockVehicleSchedule")
        .RequireAuthorization("OwnerOnly")
        .WithSummary("Unblock previously blocked schedule")
        .WithDescription("Removes an owner-created block, restoring vehicle availability for bookings.")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static Result<DateTimeRange> CreateRange(DateTimeOffset? start, DateTimeOffset? end)
    {
        if (!start.HasValue || !end.HasValue)
            return AvailabilityErrors.InvalidRange;

        return DateTimeRange.Create(start.Value, end.Value);
    }

    private static Guid GetUserId(ClaimsPrincipal principal)
    {
        var claim = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claim, out var userId)
            ? userId
            : throw new UnauthorizedAccessException("The authenticated user identifier is invalid.");
    }
}
