using Basket.Domain.Interfaces;
using Basket.Domain.Snapshot;
using Basket.Infrastructure.Geo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Basket.Infrastructure.Snapshot;

/// <summary>
/// Държи снимката на цените актуална (т. 4.1.2): зарежда я при старт (с нов опит при грешка),
/// а после я презарежда, щом в базата се появи нов внесен ден или довнесена верига. Всяка подмяна опреснява и мрежата
/// от обекти в StoreLocator.
/// </summary>
public sealed class PriceSnapshotWorker(
    PriceSnapshotCache cache,
    StoreLocator locator,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<PriceSnapshotWorker> logger) : BackgroundService
{
    /// <summary>Колко често се проверява за нов внесен ден и колко се чака след неуспешно зареждане.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        cache.Swapped += RefreshLocatorAsync;
        ImportStamp? loaded = null;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Отпечатъкът се чете преди зареждането: промяна по време на зареждането води до още едно.
                var stamp = await ImportStampAsync(stoppingToken);
                if (!cache.IsLoaded || stamp != loaded)
                {
                    await cache.ReloadAsync(stoppingToken);
                    loaded = stamp;
                    logger.LogInformation("Снимката на цените е заредена: {Count} цени към {Day}.",
                        cache.Current.PriceCount, cache.PricesDate);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Снимката на цените не се зареди; нов опит след {Interval}.", CheckInterval);
            }

            try
            {
                await Task.Delay(CheckInterval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<ImportStamp> ImportStampAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPriceRepository>().GetImportStampAsync(ct);
    }

    private async Task RefreshLocatorAsync(CancellationToken ct)
    {
        try
        {
            await locator.ReloadAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Мрежата от обекти не се опресни след новата снимка на цените.");
        }
    }
}
