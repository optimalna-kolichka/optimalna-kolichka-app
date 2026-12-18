
using Basket.Domain.Models;
using Basket.Domain.Snapshot;

namespace Basket.Tests.Snapshot;

public class PriceSnapshotCacheTests
{
    private static readonly DateOnly Day = new(2026, 12, 16);

    private sealed class FakeSource : IPriceSnapshotSource
    {
        public decimal Price { get; set; } = 1.00m;
        public DateOnly? Day { get; set; } = PriceSnapshotCacheTests.Day;
        public int Loads { get; private set; }

        public Task<PriceSnapshot> LoadAsync(CancellationToken ct)
        {
            Loads++;
            return PriceSnapshot.BuildAsync(
                Day,
                [new SnapshotProduct(1, 100, UnitOfMeasure.L, 1m, UnitOfMeasure.L)],
                new[] { new SnapshotPrice(10, 1, Price, null), new SnapshotPrice(20, 1, Price + 1, null) }.ToAsyncEnumerable(),
                ct);
        }
    }

    private static CandidateSet Candidates(params int[] storeIds)
    {
        var origin = new GeoPoint(42.7, 23.3);
        var stores = storeIds.Select(id => new CandidateStore(id, 1, "Верига", "адрес", origin, 0)).ToArray();
        return new CandidateSet(origin, stores, new DistanceMatrix(new double[stores.Length + 1, stores.Length + 1]));
    }

    [Fact]
    public async Task BuildPriceMatrix_FollowsCandidateOrder()
    {
        var cache = new PriceSnapshotCache(new FakeSource());
        await cache.ReloadAsync(CancellationToken.None);

        var items = new[] { new BasketItem(1, null, false, 2), new BasketItem(null, 100, true, 1) };
        var matrix = cache.BuildPriceMatrix(items, Candidates(20, 99, 10));

        Assert.Equal([20, 99, 10], matrix.StoreIds);
        Assert.Equal(Day, matrix.PricesDate);
        Assert.Equal(4.00m, matrix.Cells[0, 0]!.Cost);
        Assert.Null(matrix.Cells[0, 1]);
        Assert.Equal(2.00m, matrix.Cells[0, 2]!.Cost);
        Assert.Equal(1.00m, matrix.Cells[1, 2]!.Cost);
    }

    [Fact]
    public void BeforeFirstLoad_HasNoPrices()
    {
        var cache = new PriceSnapshotCache(new FakeSource());

        Assert.False(cache.IsLoaded);
        Assert.Null(cache.PricesDate);
        Assert.Throws<InvalidOperationException>(() =>
            cache.BuildPriceMatrix([new BasketItem(1, null, false, 1)], Candidates(10)));
    }

    [Fact]
    public async Task Reload_SwapsWholeSnapshot_AndOldOneStaysIntact()
    {
        var source = new FakeSource();
        var cache = new PriceSnapshotCache(source);
        await cache.ReloadAsync(CancellationToken.None);
        var old = cache.Current;

        source.Price = 5.00m;
        source.Day = Day.AddDays(1);
        await cache.ReloadAsync(CancellationToken.None);

        var item = new BasketItem(1, null, false, 1);
        Assert.Equal(1.00m, old.Cell(10, item)!.Cost);
        Assert.Equal(5.00m, cache.Current.Cell(10, item)!.Cost);
        Assert.Equal(Day.AddDays(1), cache.PricesDate);
        Assert.Equal(2, source.Loads);
    }

    [Fact]
    public async Task Reload_AfterExchangeCallback_SeesNewSnapshot()
    {
        var source = new FakeSource();
        var cache = new PriceSnapshotCache(source);

        await cache.ReloadAsync(CancellationToken.None);
        var oldSnapshot = cache.Current;

        source.Price = 5.00m;
        source.Day = Day.AddDays(1);

        var callbackCalls = 0;
        PriceSnapshot? snapshotSeenByCallback = null;

        await cache.ReloadAsync(
            CancellationToken.None,
            () =>
            {
                callbackCalls++;
                snapshotSeenByCallback = cache.Current;
            });

        var item = new BasketItem(1, null, false, 1);

        Assert.Equal(1, callbackCalls);
        Assert.NotNull(snapshotSeenByCallback);
        Assert.NotSame(oldSnapshot, snapshotSeenByCallback);
        Assert.Same(cache.Current, snapshotSeenByCallback);
        Assert.Equal(5.00m, snapshotSeenByCallback.Cell(10, item)!.Cost);
        Assert.Equal(Day.AddDays(1), snapshotSeenByCallback.PricesDate);
    }

    [Fact]
    public async Task Reload_NotifiesSubscribers()
    {
        var cache = new PriceSnapshotCache(new FakeSource());
        var calls = 0;
        cache.Swapped += _ => { calls++; return Task.CompletedTask; };

        await cache.ReloadAsync(CancellationToken.None);
        await cache.ReloadAsync(CancellationToken.None);

        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task WithoutImportedDays_MatrixCannotBeBuilt()
    {
        var cache = new PriceSnapshotCache(new FakeSource { Day = null });
        await cache.ReloadAsync(CancellationToken.None);

        Assert.True(cache.IsLoaded);
        Assert.Throws<InvalidOperationException>(() =>
            cache.BuildPriceMatrix([new BasketItem(1, null, false, 1)], Candidates(10)));
    }
}
