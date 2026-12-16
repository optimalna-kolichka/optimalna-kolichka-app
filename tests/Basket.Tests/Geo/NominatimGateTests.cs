using System.Diagnostics;
using Basket.Domain.Models;
using Basket.Infrastructure.Geo;

namespace Basket.Tests.Geo;

public class NominatimGateTests
{
    [Fact]
    public async Task WaitAsync_KeepsTheIntervalBetweenRequests()
    {
        var gate = new NominatimGate(TimeSpan.FromMilliseconds(200));
        var watch = Stopwatch.StartNew();

        await gate.WaitAsync(GeocodeQueue.Background, CancellationToken.None);
        await gate.WaitAsync(GeocodeQueue.Background, CancellationToken.None);
        await gate.WaitAsync(GeocodeQueue.Priority, CancellationToken.None);

        // Три заявки: първата веднага, следващите две през поне 200 ms.
        Assert.True(watch.ElapsedMilliseconds >= 390, $"Изминаха само {watch.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task WaitAsync_LetsPriorityRequestGoBeforeWaitingBackgroundRequest()
    {
        var gate = new NominatimGate(TimeSpan.FromMilliseconds(150));
        var order = new List<string>();

        await gate.WaitAsync(GeocodeQueue.Background, CancellationToken.None);

        // Първата фонова заема вратата и чака интервала, втората фонова чака зад нея.
        var first = Run(GeocodeQueue.Background, "background-1");
        await Task.Delay(30);
        var second = Run(GeocodeQueue.Background, "background-2");
        await Task.Delay(30);
        var user = Run(GeocodeQueue.Priority, "priority");

        await Task.WhenAll(first, second, user);

        Assert.Equal(["background-1", "priority", "background-2"], order);

        async Task Run(GeocodeQueue queue, string name)
        {
            await gate.WaitAsync(queue, CancellationToken.None);
            lock (order) order.Add(name);
        }
    }

    [Fact]
    public async Task WaitAsync_StopsWaiting_WhenCancelled()
    {
        var gate = new NominatimGate(TimeSpan.FromMilliseconds(300));
        await gate.WaitAsync(GeocodeQueue.Background, CancellationToken.None);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => gate.WaitAsync(GeocodeQueue.Priority, cts.Token));

        // Вратата не остава заключена след отказа: следващата заявка минава след интервала.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await gate.WaitAsync(GeocodeQueue.Background, limit.Token);
    }
}
