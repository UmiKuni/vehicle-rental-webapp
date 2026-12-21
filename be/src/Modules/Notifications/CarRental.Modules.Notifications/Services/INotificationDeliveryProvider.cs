using CarRental.Modules.Notifications.Entities;
using CarRental.Modules.Users.Contracts.Dtos;

namespace CarRental.Modules.Notifications.Services;

public interface INotificationDeliveryProvider
{
    /// <returns>True when the selected channel accepted delivery; otherwise false.</returns>
    Task<bool> DeliverAsync(
        Notification notification,
        UserContactDto? contact,
        CancellationToken ct = default);
}
