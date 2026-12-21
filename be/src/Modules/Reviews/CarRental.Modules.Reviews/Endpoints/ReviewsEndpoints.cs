using System.Security.Claims;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Audit.Contracts;
using CarRental.Modules.Reviews.Contracts;
using CarRental.Modules.Reviews.Contracts.Dtos;
using CarRental.Modules.Reviews.Contracts.Enums;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;

namespace CarRental.Modules.Reviews.Endpoints;

public static class ReviewsEndpoints
{
    public static IEndpointRouteBuilder MapReviewsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reviews").WithTags("Reviews");

        group.MapPost("/bookings/{bookingId:guid}", async (
            Guid bookingId,
            CreateReviewDto request,
            ClaimsPrincipal principal,
            IReviewsApi api,
            CancellationToken ct) =>
            (await api.CreateAsync(bookingId, GetUserId(principal), request, ct)).ToCreatedHttpResult(
                review => $"/api/reviews/{review.ReviewId}"))
            .RequireAuthorization("CustomerOnly")
            .Produces<ReviewDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/{reviewId:guid}", async (
            Guid reviewId,
            IReviewsApi api,
            CancellationToken ct) =>
            (await api.GetByIdAsync(reviewId, ct)).ToHttpResult())
            .Produces<ReviewDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/vehicles/{vehicleId:guid}", async (
            Guid vehicleId,
            IReviewsApi api,
            CancellationToken ct,
            int page = 1,
            int pageSize = 10) =>
            (await api.GetVehicleReviewsAsync(vehicleId, page, pageSize, ct)).ToHttpResult())
            .Produces<PagedResult<ReviewDto>>(StatusCodes.Status200OK);

        group.MapGet("/vehicles/{vehicleId:guid}/summary", async (
            Guid vehicleId,
            IReviewsApi api,
            CancellationToken ct) =>
            (await api.GetRatingSummaryAsync(vehicleId, ct)).ToHttpResult())
            .Produces<RatingSummaryDto>(StatusCodes.Status200OK);

        group.MapPut("/{reviewId:guid}/hide", async (
            Guid reviewId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] HideReviewRequest? request,
            string? reason,
            ClaimsPrincipal principal,
            IReviewsApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            if (request?.Reason is not null &&
                reason is not null &&
                !string.Equals(request.Reason, reason, StringComparison.Ordinal))
            {
                return Result.Failure(Error.Validation(
                    "review.conflicting_moderation_reasons",
                    "Use the same moderation reason in the request body and query string."))
                    .ToHttpResult();
            }

            var moderationReason = request?.Reason ?? reason ?? string.Empty;
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "HideReview",
                entityName: "Review",
                entityId: reviewId.ToString(),
                execute: () => api.HideAsync(reviewId, adminId, moderationReason, ct),
                captureAfterState: () => new { Status = nameof(ReviewStatus.Hidden), Reason = moderationReason, HiddenBy = adminId },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("AdminOnly")
            .WithDescription("Accepts the moderation reason in the JSON body; the query-string form is retained temporarily for compatibility.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{reviewId:guid}/restore", async (
            Guid reviewId,
            ClaimsPrincipal principal,
            IReviewsApi api,
            IAuditRecorder auditRecorder,
            CancellationToken ct) =>
        {
            var adminId = GetUserId(principal);
            var result = await auditRecorder.ExecuteWithAuditAsync(
                action: "RestoreReview",
                entityName: "Review",
                entityId: reviewId.ToString(),
                execute: () => api.RestoreAsync(reviewId, adminId, ct),
                captureAfterState: () => new { Status = nameof(ReviewStatus.Published), RestoredBy = adminId },
                actorId: adminId,
                ct: ct);
            return result.ToHttpResult();
        })
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static Guid GetUserId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            ? userId
            : throw new UnauthorizedAccessException("The authenticated user identifier is invalid.");

    public sealed record HideReviewRequest(string Reason);
}
