using CarRental.Modules.Notifications.Entities;
using CarRental.Modules.Notifications.Hubs;
using CarRental.Modules.Users.Contracts.Dtos;
using Microsoft.AspNetCore.SignalR;

namespace CarRental.Modules.Notifications.Services;

/// <summary>
/// Delivers a notification to the user's active browser/mobile connection(s)
/// via SignalR. Returns false when the user has no active connection.
/// </summary>
internal sealed class SignalRNotificationDeliveryProvider(
    IHubContext<NotificationsHub> hubContext,
    NotificationConnectionTracker connectionTracker)
{
    public async Task<bool> DeliverAsync(
        Notification notification,
        UserContactDto? contact,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!connectionTracker.HasConnections(notification.UserId))
            return false;

        var payload = new
        {
            notificationId = notification.Id.Value,
            type           = notification.Type.ToString(),
            content        = notification.Content,
            occurredAt     = notification.CreatedAt
        };

        await hubContext
            .Clients
            .Group($"user:{notification.UserId}")
            .SendAsync("ReceiveNotification", payload, ct);
        return true;
    }
}
