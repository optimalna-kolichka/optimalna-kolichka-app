using Basket.Api.Controllers;
using Basket.Domain.Models;

namespace Basket.Tests.Optimization;

/// <summary>POST /api/basket/optimize: обяснението при неуспех (FR-20) и проверката на параметрите (т. 4.2).</summary>
public class OptimizeEndpointTests
{
    private static string ErrorCode(Microsoft.AspNetCore.Mvc.IActionResult r)
        => OptimizeWorld.Json(r).GetProperty("errorCode").GetString()!;

    // ---- FR-20 ----

    [Fact]
    public async Task ProductOfferedNowhere_HasNoMinimums()
    {
        var w = new OptimizeWorld().Store(1, 1, 0.5).Product(1, "Мляко").Product(2, "Несъществуващ").Price(1, 1, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request([OptimizeWorld.Item(1), OptimizeWorld.Item(2)], "Walk"));

        Assert.Equal(422, OptimizeWorld.Status(r));
        var body = OptimizeWorld.Json(r);
        var product = Assert.Single(body.GetProperty("products").EnumerateArray());
        Assert.Equal(2, product.GetProperty("itemIndex").GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, product.GetProperty("nearestStore").ValueKind);
        Assert.False(body.TryGetProperty("minRadiusKm", out _));
        Assert.False(body.TryGetProperty("minMaxTourKm", out _));
        Assert.False(body.TryGetProperty("minStores", out _));
    }

    [Fact]
    public async Task ProductUnavailable_CarMode_GivesOnlyMinRadius()
    {
        var w = new OptimizeWorld().Store(1, 1, 0.5).Store(2, 2, 6.2).Product(1, "А").Price(2, 1, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request([OptimizeWorld.Item(1)], "Car", radiusKm: 5));

        var body = OptimizeWorld.Json(r);
        Assert.Equal("PRODUCT_UNAVAILABLE", body.GetProperty("errorCode").GetString());
        Assert.Equal(6.5, body.GetProperty("minRadiusKm").GetDouble());
        Assert.False(body.TryGetProperty("minMaxTourKm", out _));
    }

    [Fact]
    public async Task ProductUnavailable_BeyondAllowedRanges_IsFlaggedOutOfRange()
    {
        var w = new OptimizeWorld().Store(1, 1, 0.5).Store(2, 2, 21.2).Product(1, "А").Price(2, 1, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request([OptimizeWorld.Item(1)], "Walk", radiusKm: 5));

        var body = OptimizeWorld.Json(r);
        Assert.Equal(21.5, body.GetProperty("minRadiusKm").GetDouble());
        Assert.True(body.GetProperty("minRadiusKmOutOfRange").GetBoolean());
        Assert.Equal(42.5, body.GetProperty("minMaxTourKm").GetDouble());
        Assert.True(body.GetProperty("minMaxTourKmOutOfRange").GetBoolean());
    }

    [Fact]
    public async Task ProductUnavailable_NeedsMoreStoresThanK_GivesMinStoresInsteadOfTour()
    {
        // Позиция 1 е само далеч (обект 3), позиции 2 и 3 са в различни близки обекти; k = 2 не стига.
        var w = new OptimizeWorld().Store(1, 1, 0.5).Store(2, 2, 0.6, 180).Store(3, 3, 2.4)
            .Product(1, "А").Product(2, "Б").Product(3, "В")
            .Price(3, 1, 1m).Price(1, 2, 1m).Price(2, 3, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request(
            [OptimizeWorld.Item(1), OptimizeWorld.Item(2), OptimizeWorld.Item(3)], "Walk", k: 2, radiusKm: 1));

        var body = OptimizeWorld.Json(r);
        Assert.Equal(2.5, body.GetProperty("minRadiusKm").GetDouble());
        Assert.Equal(3, body.GetProperty("minStores").GetInt32());
        Assert.False(body.TryGetProperty("minMaxTourKm", out _));
    }

    [Fact]
    public async Task ProductInRadiusButNotAmongThirtyCandidates_IsNotSelected()
    {
        // 30 по-близки обекта предлагат продукт 1; продукт 2 е само в обект 99, който е в радиуса, но 31-ви.
        var w = new OptimizeWorld().Product(1, "А").Product(2, "Б");
        for (var s = 1; s <= 30; s++)
            w.Store(s, s, 0.1 * s, s * 11).Price(s, 1, 1m);
        w.Store(99, 99, 3.9, 45).Price(99, 2, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request([OptimizeWorld.Item(1), OptimizeWorld.Item(2)], "Walk", radiusKm: 5, maxTourKm: 10));

        var body = OptimizeWorld.Json(r);
        var product = Assert.Single(body.GetProperty("products").EnumerateArray());
        Assert.True(product.GetProperty("notSelected").GetBoolean());
        Assert.False(body.TryGetProperty("minRadiusKm", out _));
        Assert.Equal(8.0, body.GetProperty("minMaxTourKm").GetDouble());   // 2 · 3,9 = 7,8 → 8,0
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    public async Task StoreLimitExceeded_GivesMinStores(int k, int expected)
    {
        var w = new OptimizeWorld().Store(1, 1, 0.5).Store(2, 2, 0.6, 180).Store(3, 3, 0.7, 0)
            .Product(1, "А").Product(2, "Б").Product(3, "В");
        if (expected == 2)
            w.Price(1, 1, 1m).Price(1, 2, 1m).Price(2, 3, 1m);
        else
            w.Price(1, 1, 1m).Price(2, 2, 1m).Price(3, 3, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request(
            [OptimizeWorld.Item(1), OptimizeWorld.Item(2), OptimizeWorld.Item(3)], "Car", k: k));

        var body = OptimizeWorld.Json(r);
        Assert.Equal("STORE_LIMIT_EXCEEDED", body.GetProperty("errorCode").GetString());
        Assert.Equal(expected, body.GetProperty("minStores").GetInt32());
    }

    [Fact]
    public async Task StoreLimitExceeded_MoreThanThree()
    {
        var w = new OptimizeWorld();
        for (var s = 1; s <= 4; s++)
            w.Store(s, s, 0.3 * s, s * 80).Product(s, $"П{s}").Price(s, s, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request(Enumerable.Range(1, 4).Select(p => OptimizeWorld.Item(p)), k: 3));

        var body = OptimizeWorld.Json(r);
        Assert.Equal("STORE_LIMIT_EXCEEDED", body.GetProperty("errorCode").GetString());
        Assert.True(body.GetProperty("moreThanThree").GetBoolean());
        Assert.False(body.TryGetProperty("minStores", out _));
    }

    [Fact]
    public async Task TourLimitExceeded_GivesMinMaxTour()
    {
        // Обектите са на 1,2 км в противоположни посоки: поотделно 2,4 км, заедно 4,8 км.
        var w = new OptimizeWorld().Store(1, 1, 1.2, 90).Store(2, 2, 1.2, 270)
            .Product(1, "А").Product(2, "Б").Price(1, 1, 1m).Price(2, 2, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request(
            [OptimizeWorld.Item(1), OptimizeWorld.Item(2)], "Walk", k: 2, maxTourKm: 3));

        var body = OptimizeWorld.Json(r);
        Assert.Equal("TOUR_LIMIT_EXCEEDED", body.GetProperty("errorCode").GetString());
        Assert.Equal(5.0, body.GetProperty("minMaxTourKm").GetDouble());
    }

    // ---- Успех: съдържанието на отговора (FR-19) ----

    [Fact]
    public async Task Success_ReturnsLinesWithNamesAndBestSingleStore()
    {
        var w = new OptimizeWorld().Store(1, 1, 0.5).Store(2, 2, 0.6, 180)
            .Product(1, "Мляко", 100, 1m, UnitOfMeasure.L).Product(2, "Хляб")
            .Price(1, 1, 1.50m).Price(1, 2, 1.10m).Price(2, 1, 1.40m).Price(2, 2, 1.30m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request(
            [new OptimizeItemDto(null, 100, true, 2m), OptimizeWorld.Item(2)], "Walk", k: 1));

        var body = OptimizeWorld.Json(r);
        Assert.Equal(200, OptimizeWorld.Status(r));
        var lines = body.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal("Мляко", lines[0].GetProperty("productName").GetString());
        Assert.Equal(2m, lines[0].GetProperty("packs").GetDecimal());
        Assert.Equal(1, lines[0].GetProperty("itemIndex").GetInt32());
        Assert.Equal(1, body.GetProperty("bestSingleStore").GetProperty("id").GetInt32());   // 1: 4,10 €; 2: 4,10 €, по-далеч
        Assert.Equal(0m, body.GetProperty("savings").GetDecimal());
        Assert.Equal(2, body.GetProperty("candidates").GetArrayLength());
    }

    [Fact]
    public async Task FuelPrice_DefaultsToAdminValue()
    {
        var w = new OptimizeWorld().Store(1, 1, 10).Product(1, "А").Price(1, 1, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request([OptimizeWorld.Item(1)], radiusKm: 15, fuel: null), adminFuel: 2.00m);

        // 20 км · 7 л/100 км · 2,00 €/л = 2,80 €
        Assert.Equal(2.80m, OptimizeWorld.Json(r).GetProperty("fuelCost").GetDecimal());
    }

    // ---- 400 ----

    public static TheoryData<OptimizeRequest, string> InvalidRequests()
    {
        var item = new[] { OptimizeWorld.Item(1) };
        var ok = OptimizeWorld.Request(item);
        return new()
        {
            { ok with { Origin = null }, "INVALID_ORIGIN" },
            { ok with { Origin = new OriginDto(95, 23) }, "INVALID_ORIGIN" },
            { ok with { RadiusKm = 0.4 }, "INVALID_RADIUS" },
            { ok with { RadiusKm = 20.5 }, "INVALID_RADIUS" },
            { ok with { K = 4 }, "INVALID_K" },
            { ok with { K = 0 }, "INVALID_K" },
            { ok with { Mode = "bike" }, "INVALID_MODE" },
            { ok with { Mode = "1" }, "INVALID_MODE" },
            { ok with { ConsumptionL100 = 2.5 }, "INVALID_CONSUMPTION" },
            { ok with { ConsumptionL100 = 21 }, "INVALID_CONSUMPTION" },
            { ok with { FuelPriceEur = 0m }, "INVALID_FUEL_PRICE" },
            { ok with { MaxTourKm = 0.3 }, "INVALID_MAX_TOUR" },
            { ok with { MaxTourKm = 10.5 }, "INVALID_MAX_TOUR" },
            { ok with { MaxTourKm = 2.7 }, "INVALID_MAX_TOUR" },
            { ok with { Items = [] }, "INVALID_ITEMS" },
            { ok with { Items = Enumerable.Range(1, 21).Select(p => OptimizeWorld.Item(p)).ToList() }, "INVALID_ITEMS" },
            { ok with { Items = [new OptimizeItemDto(1, 100, false, 1)] }, "INVALID_ITEMS" },
            { ok with { Items = [new OptimizeItemDto(1, null, true, 1)] }, "INVALID_ITEMS" },
            { ok with { Items = [OptimizeWorld.Item(1, 1.5m)] }, "INVALID_ITEMS" },
            { ok with { Items = [OptimizeWorld.Item(1, 0)] }, "INVALID_ITEMS" },
            { ok with { Items = [OptimizeWorld.Item(1), OptimizeWorld.Item(1, 2)] }, "INVALID_ITEMS" },
            { ok with { Items = [null!] }, "INVALID_ITEMS" },
            { ok with { ListId = 5 }, "INVALID_ITEMS" },
            { ok with { FuelPriceEur = 1000.01m }, "INVALID_FUEL_PRICE" },
            { ok with { FuelPriceEur = decimal.MaxValue }, "INVALID_FUEL_PRICE" },
        };
    }

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task InvalidRequest_Is400WithParameter(OptimizeRequest request, string errorCode)
    {
        var w = new OptimizeWorld().Store(1, 1, 0.5).Product(1, "А").Price(1, 1, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, request);

        Assert.Equal(400, OptimizeWorld.Status(r));
        Assert.Equal(errorCode, ErrorCode(r));
    }

    [Fact]
    public async Task ProductTogetherWithItsOwnEquivalent_Is400()
    {
        var w = new OptimizeWorld().Store(1, 1, 0.5).Product(1, "Мляко", 100, 1m, UnitOfMeasure.L).Price(1, 1, 1m);
        var c = await w.BuildAsync();

        var r = await OptimizeWorld.Post(c, OptimizeWorld.Request(
            [OptimizeWorld.Item(1), new OptimizeItemDto(null, 100, true, 1m)]));

        Assert.Equal(400, OptimizeWorld.Status(r));
        Assert.Equal("INVALID_ITEMS", ErrorCode(r));
    }

    [Fact]
    public async Task SuggestedMinRadius_ActuallyWorks_EvenJustAboveAHalfKmStep()
    {
        // Обектът е на 2,0004 км: при R = 2 км още е извън радиуса, затова предложението е 2,5 км.
        var w = new OptimizeWorld().Store(1, 1, 0.5).Store(2, 2, 2.0004).Product(1, "А").Price(2, 1, 1m);
        var c = await w.BuildAsync();

        var first = await OptimizeWorld.Post(c, OptimizeWorld.Request([OptimizeWorld.Item(1)], "Car", radiusKm: 1));
        var minRadius = OptimizeWorld.Json(first).GetProperty("minRadiusKm").GetDouble();
        var retry = await OptimizeWorld.Post(c, OptimizeWorld.Request([OptimizeWorld.Item(1)], "Car", radiusKm: minRadius));

        Assert.Equal(2.5, minRadius);
        Assert.Equal(200, OptimizeWorld.Status(retry));
    }

    [Fact]
    public async Task SuggestedMinMaxTour_ActuallyWorks()
    {
        var w = new OptimizeWorld().Store(1, 1, 0.75002, 90).Store(2, 2, 0.75002, 270)
            .Product(1, "А").Product(2, "Б").Price(1, 1, 1m).Price(2, 2, 1m);
        var c = await w.BuildAsync();
        var items = new[] { OptimizeWorld.Item(1), OptimizeWorld.Item(2) };

        var first = await OptimizeWorld.Post(c, OptimizeWorld.Request(items, "Walk", maxTourKm: 3));
        var minTour = OptimizeWorld.Json(first).GetProperty("minMaxTourKm").GetDouble();
        var retry = await OptimizeWorld.Post(c, OptimizeWorld.Request(items, "Walk", maxTourKm: minTour));

        Assert.Equal(3.5, minTour);
        Assert.Equal(200, OptimizeWorld.Status(retry));
    }

    [Fact]
    public async Task Defaults_AreUsedForMissingParameters()
    {
        var w = new OptimizeWorld().Store(1, 1, 0.5).Product(1, "А").Price(1, 1, 1m);
        var c = await w.BuildAsync();
        var request = new OptimizeRequest(null, [OptimizeWorld.Item(1)],
            new OriginDto(OptimizeWorld.Origin.Lat, OptimizeWorld.Origin.Lon), null, null, null, null, null, null);

        var r = await OptimizeWorld.Post(c, request);

        Assert.Equal(200, OptimizeWorld.Status(r));
        Assert.Equal("Car", OptimizeWorld.Json(r).GetProperty("mode").GetString());
    }
}
