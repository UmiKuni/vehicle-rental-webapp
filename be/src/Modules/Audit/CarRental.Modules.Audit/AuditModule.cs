using CarRental.Modules.Audit.Contracts;
using CarRental.Modules.Audit.Data;
using CarRental.Modules.Audit.Data.Repositories;
using CarRental.Modules.Audit.EventHandlers;
using CarRental.Modules.Audit.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Modules.Audit;

public static class AuditModule
{
    public static IServiceCollection AddAuditModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddDbContext<AuditDbContext>(options =>
            options.UseNpgsql(connectionString, o =>
                o.MigrationsHistoryTable("__EFMigrationsHistory", AuditDbContext.Schema)));

        services.AddHttpContextAccessor();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IAuditRecorder, AuditRecorder>();
        services.AddScoped<AuditCommandHandlers>();

        return services;
    }
}
