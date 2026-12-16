using Basket.Domain.Geo;
using Basket.Domain.Models;
using Basket.Infrastructure.Geo;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Basket.Tests.Geo;

public class StoreLocatorTests
{
    private static readonly GeoPoint Origin = new(42.6977, 23.3219); // център на София

    // Точка на около km по права линия на север от центъра.
    private static GeoPoint North(double km) => new(Origin.Lat + km / 111.195, Origin.Lon);

    private static StoreLocator CreateLocator(params GridStore[] stores)
    {
        var locator = new StoreLocator(Mock.Of<IServiceScopeFactory>(), new StoreGeocodingQueue());
        locator.Load(stores);
        return locator;
    }

    private static GridStore Store(int id, int chainId, double kmNorth)
        => new(id, chainId, $"Chain {chainId}", $"Address {id}", North(kmNorth));

    [Fact]
    public void FindCandidates_ReturnsOnlyStoresWithinRoadRadius()
    {
        // Радиус 5 км по пътя = около 3,85 км по права линия.
        var locator = CreateLocator(Store(1, 1, 1), Store(2, 1, 3.8), Store(3, 1, 3.9), Store(4, 1, 10));

        var result = locator.FindCandidates(Origin, 5);

        Assert.Equal(new[] { 1, 2 }, result.Stores.Select(s => s.StoreId));
        Assert.All(result.Stores, s => Assert.True(s.DistanceKm <= 5));
    }

    [Fact]
    public void FindCandidates_SortsByDistance()
    {
        var locator = CreateLocator(Store(1, 1, 3), Store(2, 2, 1), Store(3, 3, 2));

        var result = locator.FindCandidates(Origin, 5);

        Assert.Equal(new[] { 2, 3, 1 }, result.Stores.Select(s => s.StoreId));
    }

    [Fact]
    public void FindCandidates_RespectsAllowedStores()
    {
        var locator = CreateLocator(Store(1, 1, 1), Store(2, 2, 1.5), Store(3, 3, 2));

        var result = locator.FindCandidates(Origin, 5, allowedStores: new HashSet<int> { 1, 3 });

        Assert.Equal(new[] { 1, 3 }, result.Stores.Select(s => s.StoreId));
    }

    [Fact]
    public void FindCandidates_WhenMoreThanMax_TakesNearestOfEachChainFirst()
    {
        // Верига 1 има 5 близки обекта, верига 2 и 3 имат по един по-далечен.
        var locator = CreateLocator(
            Store(1, 1, 0.1), Store(2, 1, 0.2), Store(3, 1, 0.3), Store(4, 1, 0.4), Store(5, 1, 0.5),
            Store(6, 2, 3.0), Store(7, 3, 3.5));

        var result = locator.FindCandidates(Origin, 5, max: 4);

        // Най-близкият от всяка верига (1, 6, 7), после най-близкият от останалите (2).
        Assert.Equal(new[] { 1, 2, 6, 7 }, result.Stores.Select(s => s.StoreId));
    }

    [Fact]
    public void FindCandidates_WhenMoreChainsThanMax_TakesNearestChains()
    {
        var locator = CreateLocator(Store(1, 1, 0.5), Store(2, 2, 1), Store(3, 3, 1.5), Store(4, 4, 2));

        var result = locator.FindCandidates(Origin, 5, max: 2);

        Assert.Equal(new[] { 1, 2 }, result.Stores.Select(s => s.StoreId));
    }

    [Fact]
    public void FindCandidates_MustIncludeIsAlwaysSelected()
    {
        var locator = CreateLocator(Store(1, 1, 0.5), Store(2, 1, 1), Store(3, 1, 1.5), Store(9, 2, 20));

        var result = locator.FindCandidates(Origin, 5, mustInclude: new[] { 9 }, max: 2);

        Assert.Contains(result.Stores, s => s.StoreId == 9);
        Assert.Equal(2, result.Stores.Count);
    }

    [Fact]
    public void FindCandidates_NoStores_ReturnsEmptySetWithOriginOnlyMatrix()
    {
        var locator = CreateLocator();

        var result = locator.FindCandidates(Origin, 5);

        Assert.Empty(result.Stores);
        Assert.Equal(1, result.Distances.Km.GetLength(0));
    }

    [Fact]
    public void FindCandidates_MatrixHasOriginAtIndexZeroAndIsSymmetric()
    {
        var locator = CreateLocator(Store(1, 1, 1), Store(2, 2, 2));

        var result = locator.FindCandidates(Origin, 5);
        var d = result.Distances.Km;

        Assert.Equal(3, d.GetLength(0));
        Assert.Equal(0, d[0, 0]);
        Assert.Equal(result.Stores[0].DistanceKm, d[0, 1], 9);
        Assert.Equal(d[1, 2], d[2, 1], 9);
        Assert.Equal(GeoDistance.RoadKm(result.Stores[0].Location, result.Stores[1].Location), d[1, 2], 9);
    }

    [Fact]
    public void FindCandidates_FindsStoresAcrossGridCellBorders()
    {
        // Изходната точка е точно до границата на клетка от 0,05°; обектите са от двете страни.
        var origin = new GeoPoint(42.7000 + 1e-6, 23.3000 + 1e-6);
        var locator = CreateLocator(
            new GridStore(1, 1, "A", "a", new GeoPoint(42.6990, 23.2990)),
            new GridStore(2, 2, "B", "b", new GeoPoint(42.7010, 23.3010)));

        var result = locator.FindCandidates(origin, 1);

        Assert.Equal(2, result.Stores.Count);
    }

    [Fact]
    public void FindCandidates_NonPositiveRadius_Throws()
    {
        var locator = CreateLocator(Store(1, 1, 1));

        Assert.Throws<ArgumentOutOfRangeException>(() => locator.FindCandidates(Origin, 0));
    }

    [Fact]
    public void StoresWithin_ReturnsAllStoresInRadius_WithoutTheLimitOf30()
    {
        var stores = Enumerable.Range(1, 40).Select(i => Store(i, i % 3, 0.05 * i)).ToArray();
        var locator = CreateLocator(stores);

        var result = locator.StoresWithin(Origin, 5);

        Assert.Equal(40, result.Count);
        Assert.Equal(result.OrderBy(s => s.DistanceKm).Select(s => s.StoreId), result.Select(s => s.StoreId));
    }

    [Fact]
    public void StoresWithin_LeavesOutStoresBeyondRoadRadius()
    {
        var locator = CreateLocator(Store(1, 1, 1), Store(2, 1, 3.9));

        Assert.Equal([1], locator.StoresWithin(Origin, 5).Select(s => s.StoreId));
    }

    [Fact]
    public void FindCandidates_FindsStoreAtTheEastEdgeNorthOfOrigin()
    {
        // Обект на изток и малко на север, на самия край на радиуса: дължината се покрива с косинуса на по-северната ширина.
        var origin = new GeoPoint(42.6999, 23.3499);
        var store = new GeoPoint(42.7300, 23.4380);
        var radius = GeoDistance.RoadKm(origin, store) + 0.001;
        var locator = CreateLocator(new GridStore(1, 1, "A", "a", store));

        Assert.Single(locator.FindCandidates(origin, radius).Stores);
    }

    [Fact]
    public void FindCandidates_StoreThatIsBothForcedAndInRadius_CountsOnce()
    {
        // Три обекта на една верига, max = 3, единият е и задължителен: влизат и трите.
        var locator = CreateLocator(Store(1, 1, 1), Store(2, 1, 2), Store(3, 1, 3));

        var result = locator.FindCandidates(Origin, 5, mustInclude: [3], max: 3);

        Assert.Equal([1, 2, 3], result.Stores.Select(s => s.StoreId));
    }
}
