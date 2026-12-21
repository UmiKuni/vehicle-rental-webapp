using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Audit.Contracts.Dtos;
using CarRental.Modules.Audit.Data.Repositories;
using CarRental.Modules.Audit.Entities;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace CarRental.Modules.Audit.Endpoints;

public static class AuditEndpoints
{
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/audit")
            .WithTags("Audit")
            .RequireAuthorization("AdminOnly");

        group.MapGet("/", async (
            IAuditLogRepository repository,
            int page = 1,
            int pageSize = 10,
            Guid? actorId = null,
            string? entityName = null,
            string? entityId = null,
            string? action = null,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            CancellationToken ct = default) =>
        {
            if (page < 1 || pageSize is < 1 or > 100)
            {
                return Result.Failure<PagedResult<AuditLogEntryDto>>(
                    Error.Validation("audit.invalid_paging", "Page must be >= 1 and pageSize must be between 1 and 100."))
                    .ToHttpResult();
            }

            if (from.HasValue && to.HasValue && from.Value > to.Value)
            {
                return Result.Failure<PagedResult<AuditLogEntryDto>>(
                    Error.Validation("audit.invalid_date_range", "'from' must be less than or equal to 'to'."))
                    .ToHttpResult();
            }

            var (items, totalCount) =
                await repository.GetPagedAsync(
                    page,
                    pageSize,
                    actorId,
                    entityName,
                    entityId,
                    action,
                    from,
                    to,
                    ct);

            return Results.Ok(new PagedResult<AuditLogEntryDto>(
                items.Select(ToDto).ToList(),
                totalCount,
                page,
                pageSize));
        })
        .WithName("GetPagedAuditEntries")
        .WithSummary("Get audit entries paged with optional filters")
        .Produces<PagedResult<AuditLogEntryDto>>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/{id:guid}", async (
            Guid id,
            IAuditLogRepository repository,
            CancellationToken ct) =>
        {
            var entry = await repository.GetByIdAsync(id, ct);
            return entry is null
                ? Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Audit entry not found.",
                    detail: $"Audit entry '{id}' was not found.")
                : Results.Ok(ToDto(entry));
        })
        .WithName("GetAuditEntry")
        .WithSummary("Get an audit entry by ID")
        .Produces<AuditLogEntryDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/entity/{entityName}/{entityId}", async (
            string entityName,
            string entityId,
            IAuditLogRepository repository,
            int page = 1,
            int pageSize = 20,
            CancellationToken ct = default) =>
        {
            if (string.IsNullOrWhiteSpace(entityName) || string.IsNullOrWhiteSpace(entityId))
            {
                return Result.Failure<PagedResult<AuditLogEntryDto>>(
                    Error.Validation("audit.invalid_entity", "Entity name and entity ID must not be empty."))
                    .ToHttpResult();
            }

            if (page < 1 || pageSize is < 1 or > 100)
            {
                return Result.Failure<PagedResult<AuditLogEntryDto>>(
                    Error.Validation("audit.invalid_paging", "Page must be >= 1 and pageSize must be between 1 and 100."))
                    .ToHttpResult();
            }

            var (items, totalCount) = await repository.GetPagedAsync(
                page,
                pageSize,
                entityName: entityName.Trim(),
                entityId: entityId.Trim(),
                ct: ct);

            return Results.Ok(new PagedResult<AuditLogEntryDto>(
                items.Select(ToDto).ToList(),
                totalCount,
                page,
                pageSize));
        })
        .WithName("GetAuditHistoryByEntity")
        .WithSummary("Get audit history for an entity")
        .Produces<PagedResult<AuditLogEntryDto>>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/actor/{actorId:guid}", async (
            Guid actorId,
            IAuditLogRepository repository,
            int page = 1,
            int pageSize = 20,
            CancellationToken ct = default) =>
        {
            if (actorId == Guid.Empty)
            {
                return Result.Failure<PagedResult<AuditLogEntryDto>>(
                    Error.Validation("audit.empty_actor_id", "Actor ID must not be empty."))
                    .ToHttpResult();
            }

            if (page < 1 || pageSize is < 1 or > 100)
            {
                return Result.Failure<PagedResult<AuditLogEntryDto>>(
                    Error.Validation("audit.invalid_paging", "Page must be >= 1 and pageSize must be between 1 and 100."))
                    .ToHttpResult();
            }

            var (items, totalCount) = await repository.GetPagedAsync(
                page,
                pageSize,
                actorId: actorId,
                ct: ct);

            return Results.Ok(new PagedResult<AuditLogEntryDto>(
                items.Select(ToDto).ToList(),
                totalCount,
                page,
                pageSize));
        })
        .WithName("GetAuditHistoryByActor")
        .WithSummary("Get audit history for an actor")
        .Produces<PagedResult<AuditLogEntryDto>>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        return app;
    }

    private static AuditLogEntryDto ToDto(AuditLogEntry entry) =>
        new(
            entry.Id,
            entry.Timestamp,
            entry.ActorId,
            entry.IpAddress,
            entry.Action,
            entry.EntityName,
            entry.EntityId,
            entry.BeforeState,
            entry.AfterState);
}
