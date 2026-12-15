
using Basket.Domain.Interfaces;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.ExternalClients;
using Basket.Infrastructure.Geo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Basket.Infrastructure.Import;

namespace Basket.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration config)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Db")));

        services.AddHttpClient<IKzpOpenDataClient, KzpOpenDataClient>(
            client =>
            {
                client.Timeout = TimeSpan.FromSeconds(120);
            });

        services.AddScoped<KzpCsvParser>();
        services.AddScoped<KzpRowValidator>();
        services.AddScoped<KzpZipReader>();
        services.AddScoped<PriceImportStage>();
        services.AddScoped<IPriceImporter, PriceImporter>();

        services.AddSingleton<StoreLocator>();
        services.AddSingleton<IStoreLocator>(sp => sp.GetRequiredService<StoreLocator>());
        return services;
    }
}
