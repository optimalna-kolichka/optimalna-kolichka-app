using Basket.Domain.Geo;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Domain.Optimization;
using Basket.Domain.Snapshot;
using Basket.Infrastructure.Geo;

namespace Basket.Infrastructure.Optimization;

/// <summary>
/// Подробностите при невъзможна кошница (FR-20, т. 4.1.3, т. 5.2.2). Оптимизаторът връща само кода;
/// тук се намират недостъпните позиции с най-близките обекти, минималните R и D_max и най-малкият брой магазини.
/// Минималните стойности се закръгляват нагоре до 0,5 км; извън допустимия обхват носят отметка OutOfRange.
/// </summary>
public sealed class BasketDiagnostics(PriceSnapshotCache cache, StoreLocator locator) : IBasketDiagnostics
{
    public BasketDiagnosis Explain(
        BasketFailure failure,
        BasketQuery query,
        CandidateSet candidates,
        IOptimizationObjective objective,
        PriceSnapshot? snapshot = null)
    {
        snapshot ??= cache.Current;

        return failure.Code switch
        {
            BasketFailureCode.ProductUnavailable => ProductUnavailable(snapshot, query, candidates, objective),
            BasketFailureCode.StoreLimitExceeded =>
                StoreLimit(PriceSnapshotCache.BuildPriceMatrix(snapshot, query.Items, candidates)),
            BasketFailureCode.TourLimitExceeded => TourLimit(snapshot, query, candidates),
            _ => throw new ArgumentOutOfRangeException(nameof(failure)),
        };
    }

    private BasketDiagnosis ProductUnavailable(
        PriceSnapshot snapshot, BasketQuery query, CandidateSet candidates, IOptimizationObjective objective)
    {
        var products = new List<UnavailableItem>();
        var nearestIds = new List<int>();
        var farthest = 0.0;
        var offeredNowhere = false;

        for (var i = 0; i < query.Items.Count; i++)
        {
            var item = query.Items[i];
            if (candidates.Stores.Any(c => snapshot.Cell(c.StoreId, item) is not null))
                continue;

            var nearest = snapshot.StoresOffering(item)
                .Select(locator.FindStore)
                .OfType<GridStore>()
                .Select(s => (Store: s, Km: GeoDistance.RoadKm(query.Origin, s.Location)))
                .OrderBy(x => x.Km)
                .ThenBy(x => x.Store.StoreId)
                .FirstOrDefault();

            if (nearest.Store is null)
            {
                offeredNowhere = true;
                products.Add(new UnavailableItem(i + 1, snapshot.ProductName(item), null, false));
                continue;
            }

            nearestIds.Add(nearest.Store.StoreId);
            farthest = Math.Max(farthest, nearest.Km);
            products.Add(new UnavailableItem(
                i + 1,
                snapshot.ProductName(item),
                new NearestStore(nearest.Store.StoreId, nearest.Store.Chain, nearest.Store.Address, Math.Round(nearest.Km, 2)),
                NotSelected: nearest.Km <= query.RadiusKm));
        }

        // Позиция, която не се предлага никъде: минималните стойности не се изчисляват.
        if (offeredNowhere)
            return new BasketDiagnosis(BasketFailureCode.ProductUnavailable, products, null, null, null, false);

        // Обект в радиус R, но извън 30-те кандидата, се посочва с отметка вместо минимален радиус.
        MinValue<double>? minRadius = farthest > query.RadiusKm
            ? Bound(CoverSearch.CeilToHalfKm(farthest), OptimizationLimits.MaxRadiusKm)
            : null;

        // Кандидатите при минималния радиус, като намерените обекти са задължително сред тях.
        var radius = Math.Max(query.RadiusKm, minRadius?.Value ?? 0);
        var allowed = query.Items.SelectMany(snapshot.StoresOffering).ToHashSet();
        var wider = locator.FindCandidates(query.Origin, radius, allowed, nearestIds);
        var prices = PriceSnapshotCache.BuildPriceMatrix(snapshot, query.Items, wider);

        if (objective.Mode == OptimizationMode.Walk
            && CoverSearch.MinTourCovering(prices, wider.Distances, query.K) is { } tour)
        {
            return new BasketDiagnosis(BasketFailureCode.ProductUnavailable, products, minRadius,
                Bound(CoverSearch.CeilToHalfKm(tour), OptimizationLimits.MaxTourKm), null, false);
        }

        // Ако и при минималния радиус списъкът не се покрива с до k магазина: най-малкият нужен брой.
        var minStores = CoverSearch.MinStoresCovering(prices);
        if (minStores is { } m && m <= query.K)
            return new BasketDiagnosis(BasketFailureCode.ProductUnavailable, products, minRadius, null, null, false);

        return new BasketDiagnosis(BasketFailureCode.ProductUnavailable, products, minRadius, null,
            minStores is { } needed ? new MinValue<int>(needed, false) : null, MoreThanThree: minStores is null);
    }

    private static BasketDiagnosis StoreLimit(PriceMatrix prices)
    {
        var minStores = CoverSearch.MinStoresCovering(prices);
        return new BasketDiagnosis(BasketFailureCode.StoreLimitExceeded, [], null, null,
            minStores is { } m ? new MinValue<int>(m, false) : null, MoreThanThree: minStores is null);
    }

    private static BasketDiagnosis TourLimit(PriceSnapshot snapshot, BasketQuery query, CandidateSet candidates)
    {
        // Върху всички кандидати S, не върху S': S' вече е отрязано от същия лимит (т. 5.2.2).
        var prices = PriceSnapshotCache.BuildPriceMatrix(snapshot, query.Items, candidates);
        var tour = CoverSearch.MinTourCovering(prices, candidates.Distances, query.K);
        return new BasketDiagnosis(BasketFailureCode.TourLimitExceeded, [], null,
            tour is { } km ? Bound(CoverSearch.CeilToHalfKm(km), OptimizationLimits.MaxTourKm) : null, null, false);
    }

    private static MinValue<double> Bound(double value, double max) => new(value, OutOfRange: value > max);
}
