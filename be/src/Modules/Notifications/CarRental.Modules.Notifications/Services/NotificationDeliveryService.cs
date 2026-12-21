using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Data;
using CarRental.Modules.Notifications.Entities;
using CarRental.Modules.Notifications.EventHandlers;
using CarRental.Modules.Users.Contracts;
using CarRental.Modules.Users.Contracts.Dtos;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace CarRental.Modules.Notifications.Services;

public sealed class NotificationDeliveryService(
    NotificationsDbContext dbContext,
    IUsersApi usersApi,
    INotificationDeliveryProvider provider,
    TimeProvider clock,
    IMessageBus? bus = null)
{
    public async Task DeliverExternalAsync(
        Guid userId,
        NotificationType type,
        string content,
        string dedupKey,
        DateTimeOffset occurredAt,
        CancellationToken ct = default,
        string? subject = null)
    {
        if (bus is not null)
        {
            await bus.PublishAsync(new DeliverExternalNotificationCommand(
                userId,
                type,
                content,
                dedupKey,
                occurredAt,
                subject));
            return;
        }

        try
        {
            await CreateAndDeliverAsync(userId, type, content, dedupKey, occurredAt, ct, subject);
        }
        catch (NotificationDeliveryException)
        {
            // MarkFailed has already been persisted; in direct/non-bus test invocations, do not block other channels.
        }
    }
    public async Task<Result<Notification>> CreateAndDeliverAsync(
        Guid userId,
        NotificationType type,
        string content,
        string dedupKey,
        DateTimeOffset occurredAt,
        CancellationToken ct = default,
        string? subject = null)
    {
        var existing = await dbContext.Notifications
            .FirstOrDefaultAsync(item => item.DedupKey == dedupKey, ct);

        if (existing is not null)
        {
            if (existing.Status == NotificationStatus.Sent ||
                existing.Status == NotificationStatus.Failed)
                return Result.Success(existing);
        }
        else
        {
            var result = Notification.Create(userId, type, content, dedupKey, occurredAt, subject);
            if (result.IsFailure)
                return Result.Failure<Notification>(result.Error);

            existing = result.Value;
            dbContext.Notifications.Add(existing);
            await dbContext.SaveChangesAsync(ct);
        }

        try
        {
            UserContactDto contact;
            if (existing.Type is NotificationType.InApp or NotificationType.Push)
            {
                contact = new UserContactDto(existing.UserId, string.Empty, string.Empty, string.Empty);
            }
            else
            {
                var contactResult = await usersApi.GetContactAsync(existing.UserId, ct);
                if (contactResult.IsFailure)
                    throw new NotificationDeliveryException(contactResult.Error.Message);
                contact = contactResult.Value;
            }

            var wasDelivered = await provider.DeliverAsync(existing, contact, ct);
            if (!wasDelivered)
                return Result.Success(existing);

            var sentResult = existing.MarkSent(clock.GetUtcNow());
            if (sentResult.IsFailure)
                return Result.Failure<Notification>(sentResult.Error);

            await dbContext.SaveChangesAsync(ct);
            return Result.Success(existing);
        }
        catch (NotificationDeliveryException ex)
        {
            var failedResult = existing.MarkFailed(ex.Message);
            if (failedResult.IsFailure)
                return Result.Failure<Notification>(failedResult.Error);

            await dbContext.SaveChangesAsync(ct);
            throw;
        }
    }
}
