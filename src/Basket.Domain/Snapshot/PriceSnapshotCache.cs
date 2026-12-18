using Basket.Domain.Models;

namespace Basket.Domain.Snapshot;

/// <summary>
/// Последните цени в паметта (т. 4.1.2, т. 2.1.4). Singleton клас без отделен интерфейс.
/// Без тестовите вериги; новата снимка се строи настрана и се подменя с Interlocked.Exchange,
/// затова заявка, започнала преди подмяната, довършва със старата снимка.
/// </summary>
public class PriceSnapshotCache(IPriceSnapshotSource source)
{
    private PriceSnapshot? _current;
    private readonly SemaphoreSlim _reload = new(1, 1);

    /// <summary>Вдига се след всяка подмяна (например за да се опресни мрежата на StoreLocator).</summary>
    public event Func<CancellationToken, Task>? Swapped;

    /// <summary>Заредена ли е поне една снимка.</summary>
    public bool IsLoaded => Volatile.Read(ref _current) is not null;

    /// <summary>Последният внесен ден; null преди първото зареждане или без внесени цени.</summary>
    public DateOnly? PricesDate => Current.PricesDate;

    /// <summary>Текущата снимка; празна, докато не е заредена.</summary>
    public PriceSnapshot Current => Volatile.Read(ref _current) ?? PriceSnapshot.Empty;

    /// <summary>P[i][s] за позициите и кандидатите, в реда на stores.Stores (FR-15).</summary>
    public PriceMatrix BuildPriceMatrix(IReadOnlyList<BasketItem> items, CandidateSet stores)
        => BuildPriceMatrix(Current, items, stores);

    /// <summary>P[i][s] от дадена снимка: една заявка чете снимката веднъж и не смесва две.</summary>
    public static PriceMatrix BuildPriceMatrix(PriceSnapshot snapshot, IReadOnlyList<BasketItem> items, CandidateSet stores)
    {
        if (snapshot.PricesDate is not { } pricesDate)
            throw new InvalidOperationException("Цените още не са заредени.");

        var cells = new PriceCell?[items.Count, stores.Stores.Count];
        for (var s = 0; s < stores.Stores.Count; s++)
        {
            var storeId = stores.Stores[s].StoreId;
            for (var i = 0; i < items.Count; i++)
                cells[i, s] = snapshot.Cell(storeId, items[i]);
        }

        return new PriceMatrix(cells, stores.Stores.Select(c => c.StoreId).ToArray(), pricesDate);
    }

    /// <summary>Зарежда нова снимка и я подменя наведнъж; едновременните презареждания вървят едно след друго.</summary>

    public async Task ReloadAsync(
        CancellationToken ct,
        Action? afterExchange = null)
    {
        await _reload.WaitAsync(ct);
        try
        {
            var fresh = await source.LoadAsync(ct);
            Interlocked.Exchange(ref _current, fresh);

            // Izvršava se odmah nakon stvarne zamene snapshot-a.
            afterExchange?.Invoke();
        }
        finally
        {
            _reload.Release();
        }

        if (Swapped is { } handlers)
        {
            foreach (var handler in handlers.GetInvocationList()
                         .Cast<Func<CancellationToken, Task>>())
            {
                await handler(ct);
            }
        }
    }

}
