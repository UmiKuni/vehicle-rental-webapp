using CarRental.Modules.Notifications.Entities;
using CarRental.Modules.Users.Contracts.Dtos;
using Microsoft.Extensions.Logging;

namespace CarRental.Modules.Notifications.Services;

internal sealed class LoggingNotificationDeliveryProvider(
    ILogger<LoggingNotificationDeliveryProvider> logger) : INotificationDeliveryProvider
{
    public Task<bool> DeliverAsync(
        Notification notification,
        UserContactDto? contact,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        logger.LogWarning(
            "Push delivery is not configured for {NotificationType} notification {NotificationId} to user {UserId}",
            notification.Type,
            notification.Id.Value,
            notification.UserId);
        throw new NotificationDeliveryException("Push notification delivery is not configured.");
    }
}
