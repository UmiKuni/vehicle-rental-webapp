using CarRental.BuildingBlocks.Redis;
using CarRental.BuildingBlocks.Validation;
using CarRental.Modules.Availability.Contracts;
using CarRental.Modules.Availability.Data;
using CarRental.Modules.Availability.Data.Repositories;
using CarRental.Modules.Availability.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CarRental.Modules.Availability;

public static class AvailabilityModule
{
    public static IServiceCollection AddAvailabilityModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddDbContext<AvailabilityDbContext>(options =>
            options.UseNpgsql(connectionString, o =>
            {
                o.MigrationsHistoryTable("__EFMigrationsHistory", AvailabilityDbContext.Schema);
                o.UseNetTopologySuite();
            }));

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IDistributedLockProvider, InMemoryDistributedLockProvider>();
        services.AddValidatorsFromAssembly(typeof(AvailabilityModule).Assembly);
        services.AddScoped<IVehicleCalendarRepository, VehicleCalendarRepository>();
        services.AddScoped<IAvailabilityApi, AvailabilityApiService>();
        services.AddHostedService<ExpiredHoldCleanupService>();

        return services;
    }
}
