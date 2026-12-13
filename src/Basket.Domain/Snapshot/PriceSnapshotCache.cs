using Basket.Domain.Models;

namespace Basket.Domain.Snapshot;

/// <summary>
/// Последните цени в паметта (т. 4.1.2, т. 2.1.4). Singleton клас без отделен интерфейс.
/// Без тестовите вериги; новата снимка се строи настрана и се подменя с Interlocked.Exchange.
/// </summary>
public class PriceSnapshotCache
{
    public DateOnly PricesDate => throw new NotImplementedException();

    public PriceMatrix BuildPriceMatrix(IReadOnlyList<BasketItem> items, CandidateSet stores)
        => throw new NotImplementedException();

    public Task ReloadAsync(CancellationToken ct) => throw new NotImplementedException();
}
