using CarRental.Modules.Notifications.Data;
using CarRental.Modules.Notifications.Hubs;
using CarRental.Modules.Notifications.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace CarRental.Modules.Notifications;

public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddDbContext<NotificationsDbContext>(options =>
            options.UseNpgsql(connectionString, o =>
                o.MigrationsHistoryTable("__EFMigrationsHistory", NotificationsDbContext.Schema)));

        services.AddScoped<NotificationDeliveryService>();
        services.Configure<NotificationDeliveryOptions>(
            configuration.GetSection(NotificationDeliveryOptions.SectionName));
        services.AddHttpClient("Notifications.Twilio", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<LoggingNotificationDeliveryProvider>();
        services.AddScoped<SmtpEmailDeliveryProvider>();
        services.AddScoped<ITransactionalEmailSender, SmtpTransactionalEmailSender>();
        services.AddScoped<TwilioSmsDeliveryProvider>();
        services.AddScoped<INotificationDeliveryProvider, ExternalNotificationDeliveryProvider>();
        services.AddScoped<SignalRNotificationDeliveryProvider>();
        services.AddSingleton<NotificationConnectionTracker>();
        services.AddSignalR();

        return services;
    }
}
