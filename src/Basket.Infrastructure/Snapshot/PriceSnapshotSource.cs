using System.Data;
using Basket.Domain.Interfaces;
using Basket.Domain.Snapshot;
using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Basket.Infrastructure.Snapshot;

/// <summary>
/// Зарежда снимката през IPriceRepository в собствен scope (кешът е singleton, репозиторито е scoped).
/// Трите заявки са в една транзакция REPEATABLE READ, за да виждат едно и също състояние на базата,
/// дори ако вносът запише нов ден по време на зареждането.
/// </summary>
public sealed class PriceSnapshotSource(IServiceScopeFactory scopes) : IPriceSnapshotSource
{
    public async Task<PriceSnapshot> LoadAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var prices = scope.ServiceProvider.GetRequiredService<IPriceRepository>();

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var day = await prices.GetLastImportedDayAsync(ct);
        var products = await prices.GetSnapshotProductsAsync(ct);
        var canonicalNames = await prices.GetCanonicalNamesAsync(ct);
        var snapshot = await PriceSnapshot.BuildAsync(day, products, prices.StreamCurrentPricesAsync(ct), ct, canonicalNames);
        await tx.CommitAsync(ct);
        return snapshot;
    }
}
