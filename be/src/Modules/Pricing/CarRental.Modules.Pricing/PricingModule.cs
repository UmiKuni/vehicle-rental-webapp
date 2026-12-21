using CarRental.BuildingBlocks.Validation;
using CarRental.Modules.Pricing.Data;
using CarRental.Modules.Pricing.Contracts;
using CarRental.Modules.Pricing.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CarRental.Modules.Pricing;

public static class PricingModule
{
    public static IServiceCollection AddPricingModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddDbContext<PricingDbContext>(options =>
            options.UseNpgsql(connectionString, o =>
                o.MigrationsHistoryTable("__EFMigrationsHistory", PricingDbContext.Schema)));

        services.TryAddSingleton(TimeProvider.System);
        services.AddValidatorsFromAssembly(typeof(PricingModule).Assembly);
        services.AddScoped<IPricingApi, PricingApiService>();

        return services;
    }
}
