using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Basket.Infrastructure.Geo;

/// <summary>
/// Фоновото геокодиране на обектите (т. 4.1.2). При стартиране зарежда решетката и поставя чакащите обекти в опашката.
/// После ги обработва един по един (Nominatim пази 1 заявка/с) и обновява решетката, когато опашката свърши,
/// и на всеки 10 минути, докато в нея има обекти. Когато е празна, на всеки 10 минути проверява за нови обекти.
/// </summary>
public sealed class StoreGeocodingWorker(
    StoreLocator locator,
    StoreGeocodingQueue queue,
    IServiceScopeFactory scopeFactory,
    TimeProvider time,
    ILogger<StoreGeocodingWorker> log) : BackgroundService
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await RunSafeAsync(async () =>
        {
            await locator.ReloadAsync(ct);
            await DeleteExpiredAddressesAsync(ct);
            await locator.EnqueuePendingAsync(includeDeferred: true, ct);
        }, "стартиране", ct);

        var lastReload = time.GetUtcNow();
        var changed = false;

        while (!ct.IsCancellationRequested)
        {
            int? storeId;
            try
            {
                storeId = await queue.ReadAsync(RefreshInterval, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (storeId is null)
            {
                await RunSafeAsync(() => locator.EnqueuePendingAsync(includeDeferred: false, ct), "проверка за нови обекти", ct);
                continue;
            }

            changed |= await GeocodeOneAsync(storeId.Value, ct);

            var due = queue.Count == 0 || time.GetUtcNow() - lastReload >= RefreshInterval;
            if (changed && due)
            {
                await RunSafeAsync(() => locator.ReloadAsync(ct), "обновяване на решетката", ct);
                lastReload = time.GetUtcNow();
                changed = false;
            }
        }
    }

    /// <summary>Геокодира един обект и връща true, ако е намерен.</summary>
    private async Task<bool> GeocodeOneAsync(int storeId, CancellationToken ct)
    {
        var deferred = true;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IStoreRepository>();
            var geocoder = scope.ServiceProvider.GetRequiredService<StoreGeocoder>();

            var task = await repository.GetGeoTaskAsync(storeId, ct);
            if (task is null)
            {
                deferred = false;
                return false;
            }

            var outcome = await geocoder.LocateAsync(task, ct);
            if (outcome.Status == GeoStatus.Pending)
                return false;

            await repository.SetGeoResultAsync(storeId, outcome.Status, outcome.Location, ct);
            deferred = false;
            return outcome.Status == GeoStatus.Found;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogError(e, "Грешка при геокодирането на обект {StoreId}.", storeId);
            return false;
        }
        finally
        {
            queue.Complete(storeId, deferred);
        }
    }

    private async Task DeleteExpiredAddressesAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IStoreRepository>();
        await repository.DeleteCachedAddressesAsync(time.GetUtcNow() - AddressResolver.CacheLifetime, ct);
    }

    // Грешка в една стъпка не спира фоновия процес (и с него приложението); спира го само изключването.
    private async Task RunSafeAsync(Func<Task> action, string step, CancellationToken ct)
    {
        try
        {
            await action();
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogError(e, "Геокодиране на обектите, стъпка „{Step}“.", step);
        }
    }
}
