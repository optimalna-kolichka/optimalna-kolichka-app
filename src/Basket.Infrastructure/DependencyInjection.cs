
using Basket.Domain.Interfaces;
using Basket.Domain.Matching;
using Basket.Domain.Optimization;
using Basket.Domain.Promotions;
using Basket.Domain.Snapshot;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.ExternalClients;
using Basket.Infrastructure.Geo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Identity;
using Basket.Infrastructure.Import;
using Basket.Infrastructure.Optimization;
using Basket.Infrastructure.Repositories;
using Basket.Infrastructure.Snapshot;
using Basket.Infrastructure.TestData;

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

        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IMatchReviewRepository, MatchReviewRepository>();
        services.AddScoped<IShoppingListRepository, ShoppingListRepository>();

        services.TryAddScoped<ILookupNormalizer, UpperInvariantLookupNormalizer>();
        services.AddScoped<IShoppingListStore, ShoppingListStore>();
        services.AddScoped<IShoppingListService, Basket.Domain.Lists.ShoppingListService>();
        services.AddSingleton(_ => new BrandDictionary(
            File.ReadLines(Path.Combine(AppContext.BaseDirectory, "StaticData", "brands.txt"))));
        services.AddScoped<IProductMatcher, ProductMatcher>();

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

        // Геокодирането на обектите и адресите (т. 4.1.2).
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(_ => GeoDirectory.Load(Path.Combine(AppContext.BaseDirectory, "StaticData")));
        services.AddSingleton(new GeocodeSettings(config["Geocode:DefaultCity"] ?? "София"));
        services.AddSingleton<StoreGeocodingQueue>();
        services.AddScoped<IStoreRepository, StoreRepository>();
        services.AddScoped<StoreGeocoder>();
        services.AddScoped<AddressResolver>();
        services.AddHostedService<StoreGeocodingWorker>();

        services.AddSingleton<StoreLocator>();
        services.AddSingleton<IStoreLocator>(sp => sp.GetRequiredService<StoreLocator>());

        // Цените в паметта и оптимизаторът (т. 4.1.2, 4.1.3).
        services.AddScoped<IPriceRepository, PriceRepository>();
        services.AddSingleton<IPriceSnapshotSource, PriceSnapshotSource>();
        services.AddSingleton<PriceSnapshotCache>();
        services.AddHostedService<PriceSnapshotWorker>();
        services.AddSingleton<IBasketOptimizer, BasketOptimizer>();
        services.AddSingleton<IBasketDiagnostics, BasketDiagnostics>();
        services.AddScoped<ISettingsRepository, SettingsRepository>();

        // Promotion check and price history (FR-21 to FR-25).
        services.AddScoped<IPromoRepository, PromoRepository>();
        services.AddScoped<IPromoAnalyzer, PromoAnalyzer>();
        services.AddScoped<TestChainSeeder>();
        return services;
    }
}
