using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Basket.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Регистрира базата. Модулите, клиентите и репозиториите се добавят тук, когато са готови:
    /// IPriceImporter, IStoreLocator, IProductMatcher, IBasketOptimizer, IBasketDiagnostics,
    /// IPromoAnalyzer, IShoppingListService, PriceSnapshotCache (singleton), DailyImportWorker (hosted service),
    /// IKzpOpenDataClient, INominatimClient, IOverpassClient и осемте репозитория.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<AppDbContext>(o =>
            o.UseNpgsql(config.GetConnectionString("Db")));
        return services;
    }
}
