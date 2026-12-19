using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CarRental.Modules.Notifications.Services;

internal sealed class SmtpTransactionalEmailSender(
    IOptions<NotificationDeliveryOptions> options,
    ILogger<SmtpTransactionalEmailSender> logger,
    IHostEnvironment environment) : ITransactionalEmailSender
{
    private readonly SmtpDeliveryOptions _options = options.Value.Smtp;

    public async Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Host) ||
            string.IsNullOrWhiteSpace(_options.FromAddress))
        {
            logger.LogWarning(
                "SMTP is not configured; skipping transactional email '{Subject}' to {Email}.",
                subject,
                toEmail);
            if (!environment.IsDevelopment())
                throw new NotificationDeliveryException("SMTP transactional email delivery is not configured.");
            return;
        }

        if (!MailAddress.TryCreate(toEmail, out var toAddress))
        {
            logger.LogWarning("Invalid recipient email address '{Email}' for transactional email.", toEmail);
            return;
        }

        using var message = new MailMessage
        {
            From = new MailAddress(_options.FromAddress, _options.FromName),
            Subject = subject,
            Body = body,
            IsBodyHtml = false
        };
        message.To.Add(toAddress);

        using var smtp = new SmtpClient(_options.Host, _options.Port)
        {
            EnableSsl = _options.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = Math.Clamp(_options.TimeoutSeconds, 5, 120) * 1000
        };

        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            smtp.UseDefaultCredentials = false;
            smtp.Credentials = new NetworkCredential(_options.Username, _options.Password);
        }

        try
        {
            await smtp.SendMailAsync(message, ct);
            logger.LogInformation("Transactional email '{Subject}' sent to {Email}", subject, toEmail);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SmtpException or IOException)
        {
            logger.LogWarning(ex, "Transactional email '{Subject}' could not be sent to {Email}", subject, toEmail);
            throw new NotificationDeliveryException("SMTP transactional email delivery failed.", ex);
        }
    }
}
