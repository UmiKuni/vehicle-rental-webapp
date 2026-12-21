using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Services;
using Wolverine.Attributes;

namespace CarRental.Modules.Notifications.EventHandlers;

public sealed record DeliverExternalNotificationCommand(
    Guid UserId,
    NotificationType Type,
    string Content,
    string DedupKey,
    DateTimeOffset OccurredAt,
    string? Subject = null);

[WolverineHandler]
public sealed class DeliverExternalNotificationHandler(NotificationDeliveryService notifications)
{
    public Task Handle(DeliverExternalNotificationCommand command, CancellationToken cancellationToken = default) =>
        notifications.CreateAndDeliverAsync(
            command.UserId,
            command.Type,
            command.Content,
            command.DedupKey,
            command.OccurredAt,
            cancellationToken,
            command.Subject);
}
