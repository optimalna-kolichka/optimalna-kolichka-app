using Basket.Infrastructure.Geo;

namespace Basket.Tests.Geo;

public class StoreGeocodingQueueTests
{
    [Fact]
    public async Task Enqueue_AddsEachStoreOnce()
    {
        var queue = new StoreGeocodingQueue();

        Assert.True(queue.Enqueue(1, includeDeferred: true));
        Assert.False(queue.Enqueue(1, includeDeferred: true));
        Assert.Equal(1, queue.Count);
        Assert.Equal(1, await queue.ReadAsync(TimeSpan.FromSeconds(1), CancellationToken.None));
    }

    [Fact]
    public void DeferredStore_WaitsForTheNextImport()
    {
        var queue = new StoreGeocodingQueue();
        queue.Enqueue(7, includeDeferred: true);
        queue.Complete(7, deferred: true);

        // Проверката на 10 минути го пропуска, вносът го добавя отново.
        Assert.False(queue.Enqueue(7, includeDeferred: false));
        Assert.True(queue.Enqueue(7, includeDeferred: true));
    }

    [Fact]
    public async Task ReadAsync_ReturnsNull_AfterTimeout()
    {
        var queue = new StoreGeocodingQueue();

        Assert.Null(await queue.ReadAsync(TimeSpan.FromMilliseconds(50), CancellationToken.None));
    }

    [Fact]
    public void Complete_RemovesTheStoreFromTheCount()
    {
        var queue = new StoreGeocodingQueue();
        queue.Enqueue(1, includeDeferred: true);
        queue.Enqueue(2, includeDeferred: true);

        queue.Complete(1, deferred: false);

        Assert.Equal(1, queue.Count);
        Assert.True(queue.Enqueue(1, includeDeferred: false));
    }
}
