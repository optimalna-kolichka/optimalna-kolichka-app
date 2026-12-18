using Basket.Domain.Models;

namespace Basket.Tests.Optimization;

/// <summary>Сценариите СЦ-1 до СЦ-3 от т. 2.4 на спецификацията и критерия КП-3.</summary>
public class ScenarioTests
{
    /// <summary>15 продукта; три вериги, обектите им на 0,4 до 4,5 км; обектите на верига 1 предлагат целия списък.</summary>
    private static async Task<(OptimizeWorld World, Basket.Api.Controllers.BasketController Controller)> Mladost1()
    {
        var w = new OptimizeWorld()
            .Store(1, 1, 1.6, 30).Store(2, 1, 4.5, 200).Store(8, 1, 0.8, 160)
            .Store(3, 2, 0.4, 120).Store(4, 2, 2.2, 300)
            .Store(5, 3, 0.9, 250).Store(6, 3, 3.1, 60)
            .Store(7, 3, 6.0, 90);   // извън радиуса от 5 км

        for (var p = 1; p <= 15; p++)
            w.Product(p, $"Продукт {p}");

        var rng = new Random(1);
        for (var p = 1; p <= 15; p++)
        {
            var basePrice = 1 + rng.Next(0, 400) / 100m;
            // Една верига = едни и същи цени във всичките ѝ обекти.
            var chain1 = basePrice;
            var chain2 = basePrice + rng.Next(-30, 30) / 100m;
            var chain3 = basePrice + rng.Next(-40, 40) / 100m;
            w.Price(1, p, chain1).Price(2, p, chain1).Price(8, p, chain1);
            if (p % 4 != 0) w.Price(3, p, chain2).Price(4, p, chain2);   // верига 2 няма всеки четвърти продукт
            if (p % 3 != 0) w.Price(5, p, chain3).Price(6, p, chain3);   // верига 3 няма всеки трети
            w.Price(7, p, chain3 - 0.50m);                               // най-евтин, но далеч
        }

        return (w, await w.BuildAsync());
    }

    private static IEnumerable<Basket.Api.Controllers.OptimizeItemDto> FifteenItems()
        => Enumerable.Range(1, 15).Select(p => OptimizeWorld.Item(p, p % 2 + 1));

    [Fact]
    public async Task SC1_CarBasket_UpToTwoStores_NonNegativeSavings_MatchesBruteForce()
    {
        var (world, controller) = await Mladost1();
        var request = OptimizeWorld.Request(FifteenItems(), "Car", k: 2, radiusKm: 5, consumption: 7, fuel: 1.30m);

        var result = await OptimizeWorld.Post(controller, request);

        Assert.Equal(200, OptimizeWorld.Status(result));
        var body = OptimizeWorld.Json(result);
        var stores = body.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("id").GetInt32()).ToArray();
        Assert.InRange(stores.Length, 1, 2);
        Assert.True(body.GetProperty("savings").GetDecimal() >= 0);
        Assert.Equal(15, body.GetProperty("lines").GetArrayLength());
        Assert.DoesNotContain(7, body.GetProperty("candidates").EnumerateArray().Select(c => c.GetProperty("id").GetInt32()));

        var query = Query(request);
        var expected = world.Reference(query);
        Assert.Null(expected.Failure);
        Assert.Equal(expected.StoreIds, stores.Order().ToArray());
        Assert.Equal(expected.TotalCost, body.GetProperty("totalCost").GetDecimal());
        Assert.Equal(body.GetProperty("basketPrice").GetDecimal() + body.GetProperty("fuelCost").GetDecimal(),
            body.GetProperty("totalCost").GetDecimal());
        Assert.Equal(new DateOnly(2026, 12, 17), DateOnly.Parse(body.GetProperty("pricesDate").GetString()!));
    }

    [Fact]
    public async Task SC2_Walk_TourWithinTwoKm_CheapestAllowed()
    {
        var (world, controller) = await Mladost1();
        var request = OptimizeWorld.Request(FifteenItems(), "Walk", k: 3, maxTourKm: 2);

        var result = await OptimizeWorld.Post(controller, request);

        Assert.Equal(200, OptimizeWorld.Status(result));
        var body = OptimizeWorld.Json(result);
        Assert.True(body.GetProperty("tourKm").GetDouble() <= 2);
        Assert.Equal(0m, body.GetProperty("fuelCost").GetDecimal());

        var expected = world.Reference(Query(request));
        var stores = body.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("id").GetInt32()).Order();
        Assert.Equal(expected.StoreIds, stores.ToArray());
        Assert.Equal(expected.TotalCost, body.GetProperty("totalCost").GetDecimal());
    }

    [Fact]
    public async Task SC3_ProductOnlyFarAway_Is422WithNearestStoreAndMinimums()
    {
        var world = new OptimizeWorld()
            .Store(1, 1, 0.5).Store(2, 2, 1.7, 180)
            .Product(1, "Кашкавал Витоша 400 г").Product(2, "Хляб")
            .Price(1, 2, 1.20m).Price(2, 1, 8.99m);
        var controller = await world.BuildAsync();

        var result = await OptimizeWorld.Post(controller,
            OptimizeWorld.Request([OptimizeWorld.Item(1)], "Walk", k: 2, radiusKm: 1, maxTourKm: 1));

        Assert.Equal(422, OptimizeWorld.Status(result));
        var body = OptimizeWorld.Json(result);
        Assert.Equal("PRODUCT_UNAVAILABLE", body.GetProperty("errorCode").GetString());
        var product = Assert.Single(body.GetProperty("products").EnumerateArray());
        Assert.Equal(1, product.GetProperty("itemIndex").GetInt32());
        Assert.Equal("Кашкавал Витоша 400 г", product.GetProperty("productName").GetString());
        Assert.Equal(2, product.GetProperty("nearestStore").GetProperty("storeId").GetInt32());
        Assert.Equal(1.7, product.GetProperty("nearestStore").GetProperty("distanceKm").GetDouble());
        Assert.False(product.GetProperty("notSelected").GetBoolean());
        Assert.Equal(2.0, body.GetProperty("minRadiusKm").GetDouble());
        Assert.Equal(3.5, body.GetProperty("minMaxTourKm").GetDouble());
    }

    private static BasketQuery Query(Basket.Api.Controllers.OptimizeRequest r)
        => Basket.Api.Controllers.OptimizeRequestValidator.Build(
            r,
            r.Items!.Select(i => new BasketItem(i.ChainProductId, i.CanonicalId, false, i.Qty)).ToList(),
            r.FuelPriceEur!.Value).Query!;
}
