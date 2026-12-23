using System.Security.Claims;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Audit.Contracts;
using CarRental.Modules.Fleet.Contracts;
using CarRental.Modules.Fleet.Contracts.Dtos;
using CarRental.Modules.Fleet.Contracts.Enums;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace CarRental.Modules.Fleet.Endpoints;

public static class FleetEndpoints
{
    public static IEndpointRouteBuilder MapFleetEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/fleet").WithTags("Fleet");

        group.MapGet("/brands", async (VehicleType? vehicleType, IFleetApi api, CancellationToken ct) =>
            (await api.GetBrandsAsync(vehicleType, ct)).ToHttpResult())
            .Produces<IReadOnlyList<BrandDto>>(StatusCodes.Status200OK);

        group.MapGet("/brands/{brandId:guid}", async (Guid brandId, IFleetApi api, CancellationToken ct) =>
            (await api.GetBrandAsync(brandId, ct)).ToHttpResult())
            .Produces<BrandDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/brands", async (CreateBrandDto dto, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "CreateBrand",
                entityName: "Brand",
                getEntityId: b => b.BrandId.ToString(),
                execute: () => api.CreateBrandAsync(dto, ct),
                captureAfterState: b => new { b.BrandId, b.Name },
                actorId: adminId,
                ct: ct);
            return result.ToCreatedHttpResult(b => $"/api/fleet/brands/{b.BrandId}");
        })
            .RequireAuthorization("AdminOnly")
            .Produces<BrandDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/brands/{brandId:guid}", async (Guid brandId, UpdateBrandDto dto, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "UpdateBrand",
                entityName: "Brand",
                getEntityId: b => b.BrandId.ToString(),
                execute: () => api.UpdateBrandAsync(brandId, dto, ct),
                captureBeforeState: async () => (await api.GetBrandAsync(brandId, ct)).Value,
                captureAfterState: b => new { b.BrandId, b.Name },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("AdminOnly")
            .Produces<BrandDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/brands/{brandId:guid}", async (Guid brandId, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "DeleteBrand",
                entityName: "Brand",
                entityId: brandId.ToString(),
                execute: () => api.DeleteBrandAsync(brandId, ct),
                captureBeforeState: async () => (await api.GetBrandAsync(brandId, ct)).Value,
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/models", async (Guid? brandId, VehicleType? vehicleType, IFleetApi api, CancellationToken ct) =>
            (await api.GetModelsAsync(brandId, vehicleType, ct)).ToHttpResult())
            .Produces<IReadOnlyList<ModelDto>>(StatusCodes.Status200OK);

        group.MapGet("/models/{modelId:guid}", async (Guid modelId, IFleetApi api, CancellationToken ct) =>
            (await api.GetModelAsync(modelId, ct)).ToHttpResult())
            .Produces<ModelDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/models", async (CreateModelDto dto, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "CreateModel",
                entityName: "VehicleModel",
                getEntityId: m => m.ModelId.ToString(),
                execute: () => api.CreateModelAsync(dto, ct),
                captureAfterState: m => new { m.ModelId, m.BrandId, m.Name, m.VehicleType },
                actorId: adminId,
                ct: ct);
            return result.ToCreatedHttpResult(m => $"/api/fleet/models/{m.ModelId}");
        })
            .RequireAuthorization("AdminOnly")
            .Produces<ModelDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/models/{modelId:guid}", async (Guid modelId, UpdateModelDto dto, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "UpdateModel",
                entityName: "VehicleModel",
                getEntityId: m => m.ModelId.ToString(),
                execute: () => api.UpdateModelAsync(modelId, dto, ct),
                captureBeforeState: async () => (await api.GetModelAsync(modelId, ct)).Value,
                captureAfterState: m => new { m.ModelId, m.Name, m.VehicleType },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("AdminOnly")
            .Produces<ModelDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/models/{modelId:guid}", async (Guid modelId, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "DeleteModel",
                entityName: "VehicleModel",
                entityId: modelId.ToString(),
                execute: () => api.DeleteModelAsync(modelId, ct),
                captureBeforeState: async () => (await api.GetModelAsync(modelId, ct)).Value,
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/vehicles", async (VehicleType? vehicleType, IFleetApi api, CancellationToken ct) =>
            (await api.GetPublishedVehiclesAsync(vehicleType, ct)).ToHttpResult())
            .Produces<IReadOnlyList<VehicleSummaryDto>>(StatusCodes.Status200OK);

        group.MapGet("/vehicles/pending", async (
            IFleetApi api,
            CancellationToken ct,
            int page = 1,
            int pageSize = 20,
            string? search = null,
            string sortBy = "plate",
            string sortDirection = "asc") =>
            (await api.GetPendingVehiclesAsync(page, pageSize, search, sortBy, sortDirection, ct)).ToHttpResult())
            .RequireAuthorization("AdminOnly")
            .Produces<PagedResult<VehicleSummaryDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/vehicles/{vehicleId:guid}", async (Guid vehicleId, ClaimsPrincipal principal, IFleetApi api, CancellationToken ct) =>
        {
            var result = await api.GetVehicleSummaryAsync(vehicleId, ct);
            if (result.IsFailure)
                return result.ToHttpResult();

            if (!string.Equals(result.Value.Status, nameof(VehicleStatus.Published), StringComparison.Ordinal))
            {
                var callerId = TryGetUserId(principal);
                var canViewUnpublished = principal.Identity?.IsAuthenticated == true &&
                    (principal.IsInRole("Admin") || (callerId.HasValue && callerId.Value == result.Value.OwnerId));
                if (!canViewUnpublished)
                    return Results.Problem(
                        statusCode: StatusCodes.Status404NotFound,
                        title: "Vehicle not found.",
                        detail: "Vehicle not found.");
            }

            return result.ToHttpResult();
        })
            .Produces<VehicleSummaryDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/owners/{ownerId:guid}/vehicles", async (Guid ownerId, ClaimsPrincipal principal, IFleetApi api, CancellationToken ct) =>
        {
            if (!principal.IsInRole("Admin") && (!principal.IsInRole("Owner") || ownerId != GetUserId(principal)))
                return Results.Forbid();
            return (await api.GetOwnerVehiclesAsync(ownerId, ct)).ToHttpResult();
        })
            .RequireAuthorization()
            .Produces<IReadOnlyList<VehicleSummaryDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/vehicles", async (CreateVehicleDto dto, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "CreateVehicle",
                entityName: "Vehicle",
                getEntityId: v => v.VehicleId.ToString(),
                execute: () => api.CreateVehicleAsync(dto with { OwnerId = ownerId }, ct),
                captureAfterState: v => new { v.VehicleId, v.PlateNumber, v.Status },
                actorId: ownerId,
                ct: ct);
            return result.ToCreatedHttpResult(v => $"/api/fleet/vehicles/{v.VehicleId}");
        })
            .RequireAuthorization("OwnerOnly")
            .Produces<VehicleSummaryDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapPut("/vehicles/{vehicleId:guid}", async (Guid vehicleId, UpdateVehicleDto dto, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "UpdateVehicle",
                entityName: "Vehicle",
                getEntityId: v => v.VehicleId.ToString(),
                execute: () => api.UpdateVehicleAsync(vehicleId, ownerId, dto, ct),
                captureBeforeState: async () => (await api.GetVehicleSummaryAsync(vehicleId, ct)).Value,
                captureAfterState: v => new { v.VehicleId, v.BrandName, v.ModelName, v.Seats, v.Transmission, v.Address, v.Status },
                actorId: ownerId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("OwnerOnly")
            .Produces<VehicleSummaryDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/vehicles/{vehicleId:guid}", async (Guid vehicleId, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "DeleteDraftVehicle",
                entityName: "Vehicle",
                entityId: vehicleId.ToString(),
                execute: () => api.DeleteDraftVehicleAsync(vehicleId, ownerId, ct),
                captureBeforeState: async () => (await api.GetVehicleSummaryAsync(vehicleId, ct)).Value,
                captureAfterState: () => new { Deleted = true },
                actorId: ownerId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("OwnerOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/vehicles/{vehicleId:guid}/submit", async (Guid vehicleId, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "SubmitVehicleForApproval",
                entityName: "Vehicle",
                entityId: vehicleId.ToString(),
                execute: () => api.SubmitForApprovalAsync(vehicleId, ownerId, ct),
                captureBeforeState: async () => (await api.GetVehicleSummaryAsync(vehicleId, ct)).Value,
                captureAfterState: () => new { Status = nameof(VehicleStatus.PendingApproval) },
                actorId: ownerId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("OwnerOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/vehicles/{vehicleId:guid}/approve", async (Guid vehicleId, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "ApproveVehicle",
                entityName: "Vehicle",
                entityId: vehicleId.ToString(),
                execute: () => api.ApproveAsync(vehicleId, adminId, ct),
                captureBeforeState: async () => (await api.GetVehicleSummaryAsync(vehicleId, ct)).Value,
                captureAfterState: () => new { Status = "Approved", ApprovedBy = adminId },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/vehicles/{vehicleId:guid}/reject", async (Guid vehicleId, RejectVehicleDto dto, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "RejectVehicle",
                entityName: "Vehicle",
                entityId: vehicleId.ToString(),
                execute: () => api.RejectAsync(vehicleId, adminId, dto, ct),
                captureBeforeState: async () => (await api.GetVehicleSummaryAsync(vehicleId, ct)).Value,
                captureAfterState: () => new { Status = "Rejected", RejectedBy = adminId, dto.Reason },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/vehicles/{vehicleId:guid}/hide", async (Guid vehicleId, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "HideVehicle",
                entityName: "Vehicle",
                entityId: vehicleId.ToString(),
                execute: () => api.HideAsync(vehicleId, ownerId, ct),
                captureBeforeState: async () => (await api.GetVehicleSummaryAsync(vehicleId, ct)).Value,
                captureAfterState: () => new { Status = nameof(VehicleStatus.Hidden) },
                actorId: ownerId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("OwnerOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/vehicles/{vehicleId:guid}/show", async (Guid vehicleId, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "ShowVehicle",
                entityName: "Vehicle",
                entityId: vehicleId.ToString(),
                execute: () => api.ShowAsync(vehicleId, ownerId, ct),
                captureBeforeState: async () => (await api.GetVehicleSummaryAsync(vehicleId, ct)).Value,
                captureAfterState: () => new { Status = nameof(VehicleStatus.Published) },
                actorId: ownerId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("OwnerOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/vehicles/{vehicleId:guid}/unpublish", async (Guid vehicleId, UnpublishVehicleDto dto, ClaimsPrincipal principal, IFleetApi api, IAuditRecorder auditRecorder, CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "UnpublishVehicle",
                entityName: "Vehicle",
                entityId: vehicleId.ToString(),
                execute: () => api.UnpublishAsync(vehicleId, adminId, dto, ct),
                captureBeforeState: async () => (await api.GetVehicleSummaryAsync(vehicleId, ct)).Value,
                captureAfterState: () => new { Status = nameof(VehicleStatus.Hidden), HiddenByAdmin = true, UnpublishedBy = adminId, dto.Reason },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/vehicles/{vehicleId:guid}/images", async (Guid vehicleId, ClaimsPrincipal principal, IFleetApi api, CancellationToken ct) =>
            (await api.GetVehicleImagesAsync(vehicleId, GetUserId(principal), ct)).ToHttpResult())
            .RequireAuthorization("OwnerOnly")
            .Produces<IReadOnlyList<VehicleImageDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/vehicles/{vehicleId:guid}/images", async (
            Guid vehicleId,
            IFormFile file,
            ClaimsPrincipal principal,
            IFleetApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            await using var stream = file.OpenReadStream();
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "UploadVehicleImage",
                entityName: "Vehicle",
                getEntityId: _ => vehicleId.ToString(),
                execute: () => api.UploadImageAsync(
                    vehicleId,
                    ownerId,
                    stream,
                    file.FileName,
                    file.ContentType,
                    ct),
                captureBeforeState: async () => (await api.GetVehicleImagesAsync(vehicleId, ownerId, ct)).Value,
                captureAfterState: image => new { image.ImageId, image.IsPrimary },
                actorId: ownerId,
                ct: ct);
            return result.ToHttpResult();
        })
        .DisableAntiforgery()
        .RequireAuthorization("OwnerOnly")
        .Produces<VehicleImageDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/vehicles/{vehicleId:guid}/images/{imageId:guid}/primary", async (
            Guid vehicleId,
            Guid imageId,
            ClaimsPrincipal principal,
            IFleetApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "SetPrimaryVehicleImage",
                entityName: "Vehicle",
                entityId: vehicleId.ToString(),
                execute: () => api.SetPrimaryImageAsync(vehicleId, ownerId, imageId, ct),
                captureBeforeState: async () => (await api.GetVehicleImagesAsync(vehicleId, ownerId, ct)).Value,
                captureAfterState: () => new { PrimaryImageId = imageId },
                actorId: ownerId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("OwnerOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/vehicles/{vehicleId:guid}/images/{imageId:guid}", async (
            Guid vehicleId,
            Guid imageId,
            ClaimsPrincipal principal,
            IFleetApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var ownerId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "RemoveVehicleImage",
                entityName: "Vehicle",
                entityId: vehicleId.ToString(),
                execute: () => api.RemoveImageAsync(vehicleId, ownerId, imageId, ct),
                captureBeforeState: async () => (await api.GetVehicleImagesAsync(vehicleId, ownerId, ct)).Value,
                captureAfterState: () => new { RemovedImageId = imageId },
                actorId: ownerId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("OwnerOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static Guid GetUserId(ClaimsPrincipal principal)
    {
        return TryGetUserId(principal)
            ?? throw new UnauthorizedAccessException("The authenticated user identifier is invalid.");
    }

    private static Guid? TryGetUserId(ClaimsPrincipal principal)
    {
        var claim = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claim, out var userId) ? userId : null;
    }
}
