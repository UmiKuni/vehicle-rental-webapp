using CarRental.Modules.Notifications.Services;
using CarRental.Modules.Users.Contracts.Events;
using Microsoft.Extensions.Options;
using Wolverine.Attributes;

namespace CarRental.Modules.Notifications.EventHandlers;

/// <summary>
/// Wolverine consumer for <see cref="PasswordResetRequestedIntegrationEvent"/>.
/// </summary>
[StickyHandler("notifications-events")]
public sealed class PasswordResetRequestedConsumer(
    ITransactionalEmailSender emailSender,
    IOptions<NotificationDeliveryOptions> options)
{
    public async Task Consume(PasswordResetRequestedIntegrationEvent @event, CancellationToken cancellationToken = default)
    {
        var baseUrl = options.Value.FrontendBaseUrl.TrimEnd('/');
        var link = $"{baseUrl}/reset-password?token={Uri.EscapeDataString(@event.ResetToken)}";
        var greeting = string.IsNullOrWhiteSpace(@event.FullName) ? "there" : @event.FullName;

        var body =
            $"Hi {greeting},\n\n" +
            $"We received a request to reset your CarRental password. Open the link below to set a new password:\n{link}\n\n" +
            $"This link expires at {@event.ExpiresAt:u}.\n\n" +
            "If you did not request a password reset, you can safely ignore this email.";

        await emailSender.SendAsync(
            @event.Email,
            "Reset your CarRental password",
            body,
            cancellationToken);
    }
}
