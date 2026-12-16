namespace CarRental.Modules.Notifications.Services;

public interface ITransactionalEmailSender
{
    Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default);
}
