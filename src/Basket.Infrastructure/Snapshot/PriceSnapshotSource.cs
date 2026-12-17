using Basket.Domain.Interfaces;
using Basket.Domain.Snapshot;
using Microsoft.Extensions.DependencyInjection;

namespace Basket.Infrastructure.Snapshot;

/// <summary>Зарежда снимката през IPriceRepository в собствен scope (кешът е singleton, репозиторито е scoped).</summary>
public sealed class PriceSnapshotSource(IServiceScopeFactory scopes) : IPriceSnapshotSource
{
    public async Task<PriceSnapshot> LoadAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var prices = scope.ServiceProvider.GetRequiredService<IPriceRepository>();

        var day = await prices.GetLastImportedDayAsync(ct);
        var products = await prices.GetSnapshotProductsAsync(ct);
        return await PriceSnapshot.BuildAsync(day, products, prices.StreamCurrentPricesAsync(ct), ct);
    }
}
