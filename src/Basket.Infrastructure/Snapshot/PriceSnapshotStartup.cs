using Basket.Domain.Snapshot;
using Basket.Infrastructure.Geo;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Basket.Infrastructure.Snapshot;

/// <summary>
/// Зарежда първата снимка на цените при старт и свързва всяка следваща подмяна с опресняването
/// на мрежата от обекти в StoreLocator (т. 4.1.2).
/// </summary>
public sealed class PriceSnapshotStartup(
    PriceSnapshotCache cache,
    StoreLocator locator,
    ILogger<PriceSnapshotStartup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        cache.Swapped += locator.ReloadAsync;
        try
        {
            await cache.ReloadAsync(stoppingToken);
            logger.LogInformation("Снимката на цените е заредена: {Count} цени към {Day}.",
                cache.Current.PriceCount, cache.PricesDate);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Снимката на цените не се зареди при старт.");
        }
    }
}
