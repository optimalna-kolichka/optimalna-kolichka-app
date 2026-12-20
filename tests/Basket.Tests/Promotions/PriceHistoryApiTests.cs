using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Basket.Tests.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Promotions;

/// <summary>GET /api/chain-products/{id}/history (FR-25, Таблица 4) over a real PostgreSQL.</summary>
public sealed class PriceHistoryApiTests(PriceHistoryFixture fixture) : IClassFixture<PriceHistoryFixture>
{
    private static readonly DateOnly T = PriceHistoryFixture.T;
    private readonly HttpClient _client = fixture.Client;

    [Fact]
    public async Task Sc4_TestChain_IsInflatedWithRaisedPeriodAndTestFlag()
    {
        var h = await Get($"/api/chain-products/{fixture.TestProduct}/history?storeId={fixture.TestStore}");

        var points = h.GetProperty("points").EnumerateArray().ToList();
        Assert.Equal(37, points.Count); // 38 days, one of them without an import of the chain
        Assert.Equal("2026-12-18", points[^1].GetProperty("day").GetString());
        Assert.Equal(2.60m, points[^1].GetProperty("price").GetDecimal());
        Assert.Equal(2.08m, points[^1].GetProperty("promoPrice").GetDecimal());
        Assert.Equal(JsonValueKind.Null, points[0].GetProperty("promoPrice").ValueKind);

        Assert.Equal("2026-12-18", h.GetProperty("promoStart").GetString());
        Assert.Equal(2.00m, h.GetProperty("p30").GetDecimal());
        Assert.Equal(-0.04m, h.GetProperty("delta").GetDecimal());
        Assert.True(h.GetProperty("h").GetBoolean());
        Assert.Equal("Inflated", h.GetProperty("promoClass").GetString());
        var period = Assert.Single(h.GetProperty("inflatedPeriods").EnumerateArray());
        Assert.Equal("2026-12-11", period.GetProperty("from").GetString());
        Assert.Equal("2026-12-17", period.GetProperty("to").GetString());
        Assert.Contains("2026-12-11", h.GetProperty("anomalies").EnumerateArray().Select(a => a.GetString()));
        Assert.True(h.GetProperty("isTestData").GetBoolean());
    }

    [Fact]
    public async Task DayWithoutImport_HasNoPoint()
    {
        var h = await Get($"/api/chain-products/{fixture.TestProduct}/history?storeId={fixture.TestStore}");

        Assert.DoesNotContain(PriceHistoryFixture.MissingDay.ToString("yyyy-MM-dd"),
            h.GetProperty("points").EnumerateArray().Select(p => p.GetProperty("day").GetString()));
    }

    [Fact]
    public async Task Days_LimitsThePoints()
    {
        var h = await Get($"/api/chain-products/{fixture.TestProduct}/history?storeId={fixture.TestStore}&days=7");

        Assert.Equal(7, h.GetProperty("points").GetArrayLength());
        Assert.Equal("Inflated", h.GetProperty("promoClass").GetString());
    }

    [Fact]
    public async Task RegularProduct_HasNoAssessment()
    {
        var h = await Get($"/api/chain-products/{fixture.RegularProduct}/history?storeId={fixture.RegularStore}");

        Assert.Equal(10, h.GetProperty("points").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, h.GetProperty("promoClass").ValueKind);
        Assert.Equal(JsonValueKind.Null, h.GetProperty("p30").ValueKind);
        Assert.Empty(h.GetProperty("inflatedPeriods").EnumerateArray());
        Assert.False(h.GetProperty("isTestData").GetBoolean());
    }

    [Fact]
    public async Task UnknownProduct_Is404()
        => await AssertError($"/api/chain-products/999999/history?storeId={fixture.TestStore}",
            HttpStatusCode.NotFound, "PRODUCT_NOT_FOUND");

    [Fact]
    public async Task StoreOfAnotherChain_Is404()
        => await AssertError($"/api/chain-products/{fixture.TestProduct}/history?storeId={fixture.RegularStore}",
            HttpStatusCode.NotFound, "PRODUCT_NOT_FOUND");

    [Fact]
    public async Task MissingStore_Is400()
        => await AssertError($"/api/chain-products/{fixture.TestProduct}/history", HttpStatusCode.BadRequest, "INVALID_STORE");

    [Theory]
    [InlineData(6)]
    [InlineData(121)]
    public async Task DaysOutOfRange_Is400(int days)
        => await AssertError($"/api/chain-products/{fixture.TestProduct}/history?storeId={fixture.TestStore}&days={days}",
            HttpStatusCode.BadRequest, "INVALID_DAYS");

    [Theory]
    [InlineData(7)]
    [InlineData(120)]
    public async Task DaysAtTheLimits_Is200(int days)
        => Assert.Equal(HttpStatusCode.OK,
            (await _client.GetAsync($"/api/chain-products/{fixture.TestProduct}/history?storeId={fixture.TestStore}&days={days}")).StatusCode);

    private async Task<JsonElement> Get(string url)
    {
        var response = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task AssertError(string url, HttpStatusCode status, string errorCode)
    {
        var response = await _client.GetAsync(url);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(errorCode, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString());
    }
}

/// <summary>
/// A test chain with the СЦ-4 history (one day without an import of the chain inside the 30 days of P30)
/// and a regular chain with a product that is not in promotion.
/// </summary>
public sealed class PriceHistoryFixture : IAsyncLifetime
{
    public static readonly DateOnly T = new(2026, 12, 18);
    public static readonly DateOnly MissingDay = T.AddDays(-20);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private AuthTestFactory _factory = null!;
    public HttpClient Client { get; private set; } = null!;
    public int TestProduct, TestStore, RegularProduct, RegularStore;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _factory = new AuthTestFactory(_postgres.GetConnectionString());
        Client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        await Seed();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private async Task Seed()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        ChainEntity test = new() { Name = "Тестова_100000003", IsTest = true }, regular = new() { Name = "Редовна_100000004" };
        db.AddRange(test, regular);
        await db.SaveChangesAsync();

        StoreEntity testStore = new() { ChainId = test.Id, KzpObjectName = "Обект", Address = "", Ekatte = "68134" },
            regularStore = new() { ChainId = regular.Id, KzpObjectName = "Обект", Address = "", Ekatte = "68134" };
        ChainProductEntity testProduct = new() { ChainId = test.Id, Code = "1", Name = "Кафе", Category = 1 },
            regularProduct = new() { ChainId = regular.Id, Code = "1", Name = "Чай", Category = 1 };
        db.AddRange(testStore, regularStore, testProduct, regularProduct);
        await db.SaveChangesAsync();
        (TestProduct, TestStore, RegularProduct, RegularStore) = (testProduct.Id, testStore.Id, regularProduct.Id, regularStore.Id);

        db.PriceIntervals.AddRange(
            new() { StoreId = testStore.Id, ChainProductId = testProduct.Id, FromDay = T.AddDays(-37), ToDay = T.AddDays(-8), Retail = 2.00m },
            new() { StoreId = testStore.Id, ChainProductId = testProduct.Id, FromDay = T.AddDays(-7), ToDay = T.AddDays(-1), Retail = 2.60m },
            new() { StoreId = testStore.Id, ChainProductId = testProduct.Id, FromDay = T, Retail = 2.60m, Promo = 2.08m },
            new() { StoreId = regularStore.Id, ChainProductId = regularProduct.Id, FromDay = T.AddDays(-9), Retail = 3.00m });

        for (var d = T.AddDays(-37); d <= T; d = d.AddDays(1))
            if (d != MissingDay)
                db.ChainImportDays.Add(new ChainImportDayEntity { ChainId = test.Id, Day = d, Rows = 1 });
        for (var d = T.AddDays(-9); d <= T; d = d.AddDays(1))
            db.ChainImportDays.Add(new ChainImportDayEntity { ChainId = regular.Id, Day = d, Rows = 1 });
        await db.SaveChangesAsync();
    }
}
