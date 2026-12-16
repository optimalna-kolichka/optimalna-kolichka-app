using System.Diagnostics;
using Basket.Domain.Models;
using Basket.Infrastructure.Geo;

namespace Basket.Tests.Geo;

public class NominatimGateTests
{
    [Fact]
    public async Task EnterAsync_KeepsTheIntervalBetweenRequests()
    {
        var gate = new NominatimGate(TimeSpan.FromMilliseconds(200));
        var watch = Stopwatch.StartNew();

        (await gate.EnterAsync(GeocodeQueue.Background, CancellationToken.None)).Dispose();
        (await gate.EnterAsync(GeocodeQueue.Background, CancellationToken.None)).Dispose();
        (await gate.EnterAsync(GeocodeQueue.Priority, CancellationToken.None)).Dispose();

        // Три заявки: първата веднага, следващите две през поне 200 ms.
        Assert.True(watch.ElapsedMilliseconds >= 390, $"Изминаха само {watch.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task EnterAsync_LetsPriorityRequestGoBeforeWaitingBackgroundRequest()
    {
        var gate = new NominatimGate(TimeSpan.FromMilliseconds(150));
        var order = new List<string>();

        (await gate.EnterAsync(GeocodeQueue.Background, CancellationToken.None)).Dispose();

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
            using (await gate.EnterAsync(queue, CancellationToken.None))
                lock (order) order.Add(name);
        }
    }

    [Fact]
    public async Task EnterAsync_StopsWaiting_WhenCancelled()
    {
        var gate = new NominatimGate(TimeSpan.FromMilliseconds(300));
        (await gate.EnterAsync(GeocodeQueue.Background, CancellationToken.None)).Dispose();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => gate.EnterAsync(GeocodeQueue.Priority, cts.Token));

        // Вратата не остава заключена след отказа: следващата заявка минава след интервала.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        (await gate.EnterAsync(GeocodeQueue.Background, limit.Token)).Dispose();
    }

    [Fact]
    public async Task EnterAsync_AllowsOnlyOneRequestAtATime()
    {
        var gate = new NominatimGate(TimeSpan.Zero);
        var first = await gate.EnterAsync(GeocodeQueue.Background, CancellationToken.None);

        // Докато първата заявка не е свършила, втората чака, дори без интервал.
        var second = gate.EnterAsync(GeocodeQueue.Priority, CancellationToken.None);
        await Task.Delay(100);
        Assert.False(second.IsCompleted);

        first.Dispose();
        (await second).Dispose();
    }
}
