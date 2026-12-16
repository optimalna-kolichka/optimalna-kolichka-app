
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

        // Nominatim и Overpass (т. 4.3). Двете опашки към Nominatim делят една NominatimGate.
        services.AddSingleton<NominatimGate>();
        services.AddHttpClient<INominatimClient, NominatimClient>(client =>
        {
            client.BaseAddress = new Uri(config["Nominatim:BaseUrl"] ?? "https://nominatim.openstreetmap.org/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(config["Nominatim:UserAgent"] ?? "OptimalnaKolichka/1.0");
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("bg");
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddHttpClient<IOverpassClient, OverpassClient>(client =>
        {
            client.BaseAddress = new Uri(config["Overpass:BaseUrl"] ?? "https://overpass-api.de/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(config["Nominatim:UserAgent"] ?? "OptimalnaKolichka/1.0");
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddSingleton<StoreLocator>();
        services.AddSingleton<IStoreLocator>(sp => sp.GetRequiredService<StoreLocator>());
        return services;
    }
}
