using System.Security.Claims;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Notifications.Contracts.Dtos;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Data;
using CarRental.Modules.Notifications.Entities;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Modules.Notifications.Endpoints;

public static class NotificationsEndpoints
{
    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/notifications")
            .WithTags("Notifications")
            .RequireAuthorization();

        group.MapGet("/", async (
            int? page,
            int? pageSize,
            bool? unreadOnly,
            ClaimsPrincipal principal,
            NotificationsDbContext dbContext,
            CancellationToken ct) =>
        {
            var currentPage = page ?? 1;
            var currentPageSize = pageSize ?? 20;
            if (currentPage < 1 || currentPageSize is < 1 or > 100)
            {
                return Result.Failure<PagedResult<NotificationDto>>(
                    Error.Validation("notifications.invalid_paging", "Page must be >= 1 and pageSize must be between 1 and 100."))
                    .ToHttpResult();
            }

            var userId = GetUserId(principal);
            var query = dbContext.Notifications
                .AsNoTracking()
                .Where(n => n.UserId == userId && n.Type == NotificationType.InApp);

            if (unreadOnly == true)
            {
                query = query.Where(n => !n.IsRead);
            }

            var ordered = query
                .OrderByDescending(n => n.CreatedAt)
                .ThenByDescending(n => n.Id);

            var totalCount = await ordered.CountAsync(ct);
            var items = await ordered
                .Skip((currentPage - 1) * currentPageSize)
                .Take(currentPageSize)
                .Select(n => new NotificationDto(
                    n.Id.Value,
                    n.Type,
                    n.Subject,
                    n.Content,
                    n.IsRead,
                    n.ReadAt,
                    n.CreatedAt,
                    n.SentAt))
                .ToListAsync(ct);

            return Results.Ok(new PagedResult<NotificationDto>(items, totalCount, currentPage, currentPageSize));
        })
        .Produces<PagedResult<NotificationDto>>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/unread-count", async (
            ClaimsPrincipal principal,
            NotificationsDbContext dbContext,
            CancellationToken ct) =>
        {
            var userId = GetUserId(principal);
            var count = await dbContext.Notifications
                .AsNoTracking()
                .CountAsync(n => n.UserId == userId && n.Type == NotificationType.InApp && !n.IsRead, ct);

            return Results.Ok(new UnreadNotificationCountDto(count));
        })
        .Produces<UnreadNotificationCountDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPut("/{id:guid}/read", async (
            Guid id,
            ClaimsPrincipal principal,
            NotificationsDbContext dbContext,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var userId = GetUserId(principal);
            var notification = await dbContext.Notifications
                .FirstOrDefaultAsync(n => n.Id == NotificationId.From(id), ct);

            if (notification is null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Notification not found.",
                    detail: "Notification was not found.");
            }

            if (notification.UserId != userId)
            {
                return Results.Forbid();
            }

            notification.MarkRead(clock.GetUtcNow());
            await dbContext.SaveChangesAsync(ct);
            return Results.NoContent();
        })
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/read-all", async (
            ClaimsPrincipal principal,
            NotificationsDbContext dbContext,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var userId = GetUserId(principal);
            var now = clock.GetUtcNow();

            await dbContext.Notifications
                .Where(n => n.UserId == userId && n.Type == NotificationType.InApp && !n.IsRead)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.IsRead, true)
                    .SetProperty(n => n.ReadAt, now), ct);

            return Results.NoContent();
        })
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status401Unauthorized);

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
