using System.Diagnostics;
using Basket.Domain.Models;
using Xunit.Abstractions;

namespace Basket.Tests.Optimization;

/// <summary>
/// NFR-01 (#16): 95-ият персентил на изчислението ≤ 500 ms в двата режима след 5 подгряващи
/// и 50 измервани изпълнения върху N1 (5 продукта, 10 обекта, k = 2), N2 (12, 20, k = 3) и N3 (20, 30, k = 3).
/// Изчислението е всичко след проверката на заявката: кандидатите, матриците P и d, оптимизацията
/// и при неуспех диагностиката.
/// </summary>
public class OptimizationBenchmarkTests(ITestOutputHelper output)
{
    private const int Warmups = 5;
    private const int Runs = 50;
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(500);

    public static TheoryData<string, int, int, int, string> Sets() => new()
    {
        { "N1", 5, 10, 2, "Car" }, { "N1", 5, 10, 2, "Walk" },
        { "N2", 12, 20, 3, "Car" }, { "N2", 12, 20, 3, "Walk" },
        { "N3", 20, 30, 3, "Car" }, { "N3", 20, 30, 3, "Walk" },
    };

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task P95_IsWithinLimit(string name, int products, int stores, int k, string mode)
    {
        var world = new OptimizeWorld();
        var rng = new Random(products * 100 + stores);
        for (var p = 1; p <= products; p++)
            world.Product(p, $"Продукт {p}");
        for (var s = 1; s <= stores; s++)
        {
            world.Store(s, (s - 1) % 10 + 1, 0.3 + rng.NextDouble() * 4.2, rng.NextDouble() * 360);
            for (var p = 1; p <= products; p++)
                if (rng.NextDouble() < 0.8)
                    world.Price(s, p, 1 + rng.Next(0, 500) / 100m);
        }
        var controller = await world.BuildAsync();

        var request = OptimizeWorld.Request(
            Enumerable.Range(1, products).Select(p => OptimizeWorld.Item(p)), mode, k, radiusKm: 5, maxTourKm: 10);
        var query = Basket.Api.Controllers.OptimizeRequestValidator.Build(
            request, request.Items!.Select(i => new BasketItem(i.ChainProductId, null, false, i.Qty)).ToList(), 1.30m).Query!;

        for (var i = 0; i < Warmups; i++)
            controller.Run(query);

        var times = new double[Runs];
        int? status = null;
        for (var i = 0; i < Runs; i++)
        {
            var watch = Stopwatch.StartNew();
            var result = controller.Run(query);
            watch.Stop();
            times[i] = watch.Elapsed.TotalMilliseconds;
            status = OptimizeWorld.Status(result);
        }

        Array.Sort(times);
        var p95 = times[(int)Math.Ceiling(0.95 * Runs) - 1];
        output.WriteLine($"{name} {mode}: медиана {times[Runs / 2]:0.00} ms, p95 {p95:0.00} ms, макс. {times[^1]:0.00} ms, HTTP {status}");

        Assert.Equal(200, status);
        Assert.True(p95 <= Limit.TotalMilliseconds, $"{name} {mode}: p95 = {p95:0.00} ms");
    }
}
