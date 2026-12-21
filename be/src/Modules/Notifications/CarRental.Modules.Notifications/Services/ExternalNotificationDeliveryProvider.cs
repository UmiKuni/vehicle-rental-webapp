using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Entities;
using CarRental.Modules.Users.Contracts.Dtos;

namespace CarRental.Modules.Notifications.Services;

internal sealed class ExternalNotificationDeliveryProvider(
    SmtpEmailDeliveryProvider emailProvider,
    TwilioSmsDeliveryProvider smsProvider,
    LoggingNotificationDeliveryProvider loggingProvider,
    SignalRNotificationDeliveryProvider signalRProvider) : INotificationDeliveryProvider
{
    public async Task<bool> DeliverAsync(
        Notification notification,
        UserContactDto? contact,
        CancellationToken ct = default) =>
        notification.Type switch
        {
            NotificationType.Email => await DeliverAndReportAsync(emailProvider.DeliverAsync(notification, contact, ct)),
            NotificationType.SMS   => await DeliverAndReportAsync(smsProvider.DeliverAsync(notification, contact, ct)),
            NotificationType.Push  => await DeliverAndReportAsync(loggingProvider.DeliverAsync(notification, contact, ct)),
            NotificationType.InApp => await signalRProvider.DeliverAsync(notification, contact, ct),
            _ => throw new NotificationDeliveryException(
                $"Unsupported notification type: {notification.Type}")
        };

    private static async Task<bool> DeliverAndReportAsync(Task delivery)
    {
        await delivery;
        return true;
    }
}
