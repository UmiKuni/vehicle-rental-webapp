using CarRental.Modules.Notifications.Services;
using CarRental.Modules.Users.Contracts.Events;
using Microsoft.Extensions.Options;
using Wolverine.Attributes;

namespace CarRental.Modules.Notifications.EventHandlers;

/// <summary>
/// Wolverine consumer for <see cref="EmailVerificationRequestedIntegrationEvent"/>.
/// </summary>
[StickyHandler("notifications-events")]
public sealed class EmailVerificationRequestedConsumer(
    ITransactionalEmailSender emailSender,
    IOptions<NotificationDeliveryOptions> options)
{
    public async Task Consume(EmailVerificationRequestedIntegrationEvent @event, CancellationToken cancellationToken = default)
    {
        var baseUrl = options.Value.FrontendBaseUrl.TrimEnd('/');
        var link = $"{baseUrl}/verify-email?token={Uri.EscapeDataString(@event.VerificationToken)}";
        var greeting = string.IsNullOrWhiteSpace(@event.FullName) ? "there" : @event.FullName;

        var body =
            $"Hi {greeting},\n\n" +
            $"Please verify your email address by opening the link below:\n{link}\n\n" +
            $"This link expires at {@event.ExpiresAt:u}.\n\n" +
            "If you did not create an account, you can safely ignore this email.";

        await emailSender.SendAsync(
            @event.Email,
            "Verify your CarRental email address",
            body,
            cancellationToken);
    }
}
