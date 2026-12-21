using CarRental.Modules.Search.Data;
using CarRental.Modules.Search.Contracts;
using CarRental.Modules.Search.EventHandlers;
using CarRental.Modules.Search.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Modules.Search;

public static class SearchModule
{
    public static IServiceCollection AddSearchModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddDbContext<SearchDbContext>(options =>
            options.UseNpgsql(connectionString, o =>
            {
                o.MigrationsHistoryTable("__EFMigrationsHistory", SearchDbContext.Schema);
                o.UseNetTopologySuite();
            }));

        services.AddScoped<ISearchApi, SearchApiService>();
        services.AddScoped<SearchEventHandlers>();

        return services;
    }
}
