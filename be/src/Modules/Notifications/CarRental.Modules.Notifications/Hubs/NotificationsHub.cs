using CarRental.Modules.Notifications.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace CarRental.Modules.Notifications.Hubs;

/// <summary>
/// SignalR hub for real-time in-app notifications.
/// Clients connect authenticated and are automatically placed in their personal group
/// so the server can target them by user ID.
/// </summary>
[Authorize]
public sealed class NotificationsHub(NotificationConnectionTracker connectionTracker) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var userId = Context.UserIdentifier;
        if (userId is not null)
            await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId}");

        if (Guid.TryParse(userId, out var parsedUserId))
            connectionTracker.AddConnection(parsedUserId, Context.ConnectionId);

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Guid.TryParse(Context.UserIdentifier, out var userId))
            connectionTracker.RemoveConnection(userId, Context.ConnectionId);

        await base.OnDisconnectedAsync(exception);
    }
}
