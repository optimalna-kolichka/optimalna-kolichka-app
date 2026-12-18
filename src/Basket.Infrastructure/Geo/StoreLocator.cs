using Basket.Domain.Geo;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Basket.Infrastructure.Geo;

/// <summary>Геокодиране и кандидат-магазини (FR-05, FR-06, т. 4.1.2).</summary>
public sealed class StoreLocator(IServiceScopeFactory scopeFactory, StoreGeocodingQueue queue) : IStoreLocator
{
    private StoreGrid _grid = StoreGrid.Empty;

    public int StoreCount => Volatile.Read(ref _grid).Count;

    /// <summary>Обект с координати по идентификатор; null, ако го няма в решетката.</summary>
    public GridStore? FindStore(int storeId) => Volatile.Read(ref _grid).Find(storeId);

    /// <summary>Подменя решетката наведнъж; заявка, която вече работи, довършва със старата.</summary>
    public void Load(IEnumerable<GridStore> stores)
        => Interlocked.Exchange(ref _grid, new StoreGrid(stores));

    /// <summary>
    /// Зарежда обектите с координати от базата, без тестовите вериги (т. 4.1.2).
    /// Вика се при стартиране, след всеки внос и на всеки 10 минути, докато има обекти за геокодиране.
    /// </summary>
    public async Task ReloadAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var stores = await (
            from s in db.Stores.AsNoTracking()
            join c in db.Chains.AsNoTracking() on s.ChainId equals c.Id
            where s.GeoStatus == GeoStatus.Found && !c.IsTest && s.Lat != null && s.Lon != null
            select new GridStore(
                s.Id, c.Id, c.Name,
                s.Address != "" ? s.Address : s.KzpObjectName,
                new GeoPoint(s.Lat!.Value, s.Lon!.Value))
        ).ToListAsync(ct);

        Load(stores);
    }

    public CandidateSet FindCandidates(
        GeoPoint origin,
        double radiusKm,
        IReadOnlySet<int>? allowedStores = null,
        IReadOnlyCollection<int>? mustInclude = null,
        int max = OptimizationDefaults.MaxCandidates)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radiusKm);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);

        var grid = Volatile.Read(ref _grid);

        // d = 1,3 · Хаверсин ≤ R означава Хаверсин ≤ R / 1,3, затова клетките се търсят в по-малкия радиус.
        var inRadius = grid.Around(origin, radiusKm / OptimizationDefaults.DetourFactor)
            .Where(s => allowedStores is null || allowedStores.Contains(s.StoreId))
            .Select(s => ToCandidate(s, origin))
            .Where(c => c.DistanceKm <= radiusKm)
            .ToList();

        var forced = (mustInclude ?? Array.Empty<int>())
            .Distinct()
            .Select(grid.Find)
            .OfType<GridStore>()
            .Select(s => ToCandidate(s, origin))
            .ToList();

        var selected = CandidateSelector.Select(inRadius, forced, max);
        return new CandidateSet(origin, selected, BuildMatrix(origin, selected));
    }

    /// <summary>Матрицата d: индекс 0 е изходната точка, индекс s + 1 е s-тият кандидат.</summary>
    public static DistanceMatrix BuildMatrix(GeoPoint origin, IReadOnlyList<CandidateStore> stores)
    {
        var points = new GeoPoint[stores.Count + 1];
        points[0] = origin;
        for (var i = 0; i < stores.Count; i++)
            points[i + 1] = stores[i].Location;

        var km = new double[points.Length, points.Length];
        for (var i = 0; i < points.Length; i++)
        for (var j = i + 1; j < points.Length; j++)
            km[i, j] = km[j, i] = GeoDistance.RoadKm(points[i], points[j]);

        return new DistanceMatrix(km);
    }

    /// <summary>Всички обекти с d ≤ R, по разстояние (за картата, GET /api/stores), без ограничението до 30.</summary>
    public IReadOnlyList<CandidateStore> StoresWithin(GeoPoint origin, double radiusKm)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radiusKm);

        return Volatile.Read(ref _grid)
            .Around(origin, radiusKm / OptimizationDefaults.DetourFactor)
            .Select(s => ToCandidate(s, origin))
            .Where(c => c.DistanceKm <= radiusKm)
            .OrderBy(c => c.DistanceKm)
            .ThenBy(c => c.StoreId)
            .ToList();
    }

    /// <summary>Адресът на потребителя: статичен списък, GeocodeCache, приоритетна опашка към Nominatim.</summary>
    public async Task<GeoPoint?> ResolveAddressAsync(string query, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var hit = await scope.ServiceProvider.GetRequiredService<AddressResolver>().ResolveAsync(query, ct);
        return hit?.Location;
    }

    /// <summary>
    /// Вика се след вноса: поставя всички обекти „чака“ във фоновата опашка и връща веднага, без да чака
    /// геокодирането (т. 4.1.2). Връща броя на добавените обекти.
    /// </summary>
    public Task<int> GeocodePendingStoresAsync(CancellationToken ct)
        => EnqueuePendingAsync(includeDeferred: true, ct);

    /// <summary>Поставя чакащите обекти в опашката; без includeDeferred пропуска отложените до следващия внос.</summary>
    public async Task<int> EnqueuePendingAsync(bool includeDeferred, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var ids = await scope.ServiceProvider.GetRequiredService<IStoreRepository>().GetPendingStoreIdsAsync(ct);
        return ids.Count(id => queue.Enqueue(id, includeDeferred));
    }

    private static CandidateStore ToCandidate(GridStore s, GeoPoint origin)
        => new(s.StoreId, s.ChainId, s.Chain, s.Address, s.Location, GeoDistance.RoadKm(origin, s.Location));
}
