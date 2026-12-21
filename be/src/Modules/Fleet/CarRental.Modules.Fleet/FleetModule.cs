using CarRental.Modules.Fleet.Data;
using CarRental.Modules.Fleet.Contracts;
using CarRental.Modules.Fleet.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Modules.Fleet;

public static class FleetModule
{
    public static IServiceCollection AddFleetModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddDbContext<FleetDbContext>(options =>
            options.UseNpgsql(connectionString, o =>
                o.MigrationsHistoryTable("__EFMigrationsHistory", FleetDbContext.Schema)));

        services.AddScoped<IFleetApi, FleetApiService>();

        return services;
    }
}
