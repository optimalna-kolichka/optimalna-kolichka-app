using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Basket.Tests.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Products;

/// <summary>GET /api/products (FR-07, Таблица 4).</summary>
public sealed class ProductSearchTests(ProductSearchFixture fixture) : IClassFixture<ProductSearchFixture>
{
    private static readonly DateOnly Day = ProductSearchFixture.Day;

    private readonly HttpClient _client = fixture.Client;

    [Fact]
    public async Task Finds_by_words_in_any_order_and_case_and_returns_the_whole_group()
    {
        var product = Assert.Single(await Search("q=верея мляко"));

        Assert.Equal(fixture.Milk, product.GetProperty("productId").GetInt32());
        Assert.Equal("л", product.GetProperty("unit").GetString());
        // „Verea milk“ няма думите от търсенето, но е в същия общ продукт.
        Assert.Equal(["Близка", "Тестова", "Далечна"], Offers(product).Select(o => o.GetProperty("chain").GetString()!));
    }

    [Fact]
    public async Task Offer_has_both_prices_unit_price_promo_class_and_test_flag()
    {
        var offers = Offers(Assert.Single(await Search("q=мляко верея")));

        // В промоция единичната цена е по промоционалната: 1,50 € / 0,5 л.
        var promo = offers.Single(o => o.GetProperty("storeId").GetInt32() == fixture.NearStore);
        Assert.Equal(2.00m, promo.GetProperty("price").GetDecimal());
        Assert.Equal(1.50m, promo.GetProperty("promoPrice").GetDecimal());
        Assert.Equal(3.00m, promo.GetProperty("unitPrice").GetDecimal());
        Assert.Equal("Inflated", promo.GetProperty("promoClass").GetString());
        Assert.False(promo.GetProperty("isTestData").GetBoolean());

        var regular = offers.Single(o => o.GetProperty("storeId").GetInt32() == fixture.FarStore);
        Assert.Equal(JsonValueKind.Null, regular.GetProperty("promoPrice").ValueKind);
        Assert.Equal(JsonValueKind.Null, regular.GetProperty("promoClass").ValueKind);

        Assert.True(offers.Single(o => o.GetProperty("storeId").GetInt32() == fixture.TestStore).GetProperty("isTestData").GetBoolean());
    }

    [Fact]
    public async Task Unknown_quantity_has_no_unit_price_and_closed_interval_is_not_an_offer()
    {
        var offer = Assert.Single(Offers(Assert.Single(await Search("category=2"))));

        Assert.Equal(JsonValueKind.Null, offer.GetProperty("unitPrice").ValueKind);
        Assert.Equal(4.00m, offer.GetProperty("price").GetDecimal()); // 3,00 € е от затворен интервал
    }

    [Fact]
    public async Task Query_and_category_are_combined()
        => Assert.Empty(await Search("q=мляко&category=2"));

    [Fact]
    public async Task Percent_sign_is_searched_literally()
        => Assert.Equal(fixture.Juice, Assert.Single(await Search("q=100%25")).GetProperty("productId").GetInt32());

    [Fact]
    public async Task With_coordinates_only_stores_in_the_radius_are_returned()
    {
        var product = Assert.Single(await Search("q=мляко&lat=42.70&lon=23.32&radiusKm=2"));

        Assert.Equal(fixture.NearStore, Assert.Single(Offers(product)).GetProperty("storeId").GetInt32());
        Assert.Empty(await Search("q=сок&lat=42.70&lon=23.32&radiusKm=2"));
    }

    [Fact]
    public async Task Without_coordinates_only_the_50_cheapest_offers_are_returned()
    {
        await fixture.InDb(async db =>
        {
            var group = new CanonicalProductEntity { DisplayName = "Вафла", Category = 3, Unit = "оп" };
            db.Add(group);
            await db.SaveChangesAsync();
            var chainId = db.Chains.Single(c => c.Name == "Далечна_100000002").Id;
            var product = new ChainProductEntity { ChainId = chainId, Code = "в", Name = "Вафла", Category = 3, CanonicalId = group.Id };
            db.Add(product);
            var stores = Enumerable.Range(1, 60).Select(i => new StoreEntity
                { ChainId = product.ChainId, KzpObjectName = $"Обект {i}", Address = "", Ekatte = "68134" }).ToList();
            db.Stores.AddRange(stores);
            await db.SaveChangesAsync();
            db.PriceIntervals.AddRange(stores.Select((s, i) => new PriceIntervalEntity
                { StoreId = s.Id, ChainProductId = product.Id, FromDay = Day, Retail = 100 - i }));
            await db.SaveChangesAsync();
        });

        var prices = Offers(Assert.Single(await Search("q=вафла"))).Select(o => o.GetProperty("price").GetDecimal()).ToList();

        Assert.Equal(50, prices.Count);
        Assert.Equal(41m, prices[0]);
        Assert.Equal(prices.Order(), prices);
    }

    [Theory]
    [InlineData("", "EMPTY_SEARCH")]
    [InlineData("q=%20", "EMPTY_SEARCH")]
    [InlineData("q=мляко&lat=42.7", "INVALID_LOCATION")]
    [InlineData("q=мляко&lat=142.7&lon=23.3", "INVALID_LOCATION")]
    [InlineData("q=мляко&lat=42.7&lon=23.3&radiusKm=0.4", "INVALID_RADIUS")]
    [InlineData("q=мляко&lat=42.7&lon=23.3&radiusKm=20.1", "INVALID_RADIUS")]
    public async Task Invalid_input_is_400(string query, string errorCode)
    {
        var response = await _client.GetAsync($"/api/products?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(errorCode, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString());
    }

    private async Task<List<JsonElement>> Search(string query)
        => (await _client.GetFromJsonAsync<JsonElement>($"/api/products?{query}")).EnumerateArray().ToList();

    private static List<JsonElement> Offers(JsonElement product)
        => product.GetProperty("offers").EnumerateArray().ToList();
}

/// <summary>Една база за всички тестове на търсенето; тестовете само четат или добавят свои продукти.</summary>
public sealed class ProductSearchFixture : IAsyncLifetime
{
    public static readonly DateOnly Day = new(2026, 12, 15);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private AuthTestFactory _factory = null!;
    public HttpClient Client { get; private set; } = null!;
    public int Milk, Juice, NearStore, FarStore, TestStore;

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

    private Task Seed() => InDb(async db =>
    {
        var milk = new CanonicalProductEntity { DisplayName = "МЛЯКО ВЕРЕЯ 500 МЛ", Category = 1, Unit = "л" };
        var juice = new CanonicalProductEntity { DisplayName = "Сок 100%", Category = 2, Unit = "оп" };
        db.AddRange(milk, juice);
        ChainEntity near = new() { Name = "Близка_100000001" }, far = new() { Name = "Далечна_100000002" },
            test = new() { Name = "Тестова_100000003", IsTest = true };
        db.AddRange(near, far, test);
        await db.SaveChangesAsync();
        (Milk, Juice) = (milk.Id, juice.Id);

        StoreEntity Store(ChainEntity chain, double? lat, double? lon) => new()
        {
            ChainId = chain.Id, KzpObjectName = "Обект", Address = "", Ekatte = "68134", Lat = lat, Lon = lon,
            GeoStatus = lat is null ? GeoStatus.Pending : GeoStatus.Found,
        };
        // 42,70 → 42,71 е 1,11 км по права линия и 1,45 км по FR-06; до Пловдив са над 100 км.
        StoreEntity nearStore = Store(near, 42.71, 23.32), farStore = Store(far, 42.14, 24.75), testStore = Store(test, null, null);
        ChainProductEntity Product(ChainEntity chain, string name, int canonicalId, decimal? qty, short category = 1) => new()
        {
            ChainId = chain.Id, Code = name, Name = name, Category = category, CanonicalId = canonicalId,
            Qty = qty, Unit = qty is null ? null : "л",
        };
        ChainProductEntity nearMilk = Product(near, "Прясно мляко Верея 500 мл", milk.Id, 0.5m),
            farMilk = Product(far, "Verea milk 0.5 l", milk.Id, 0.5m), testMilk = Product(test, "МЛЯКО ВЕРЕЯ 500МЛ", milk.Id, 0.5m),
            farJuice = Product(far, "Сок 100%", juice.Id, null, 2);
        db.AddRange(nearStore, farStore, testStore, nearMilk, farMilk, testMilk, farJuice);
        await db.SaveChangesAsync();
        (NearStore, FarStore, TestStore) = (nearStore.Id, farStore.Id, testStore.Id);

        db.PriceIntervals.AddRange(
            new() { StoreId = nearStore.Id, ChainProductId = nearMilk.Id, FromDay = Day, Retail = 2.00m, Promo = 1.50m },
            new() { StoreId = testStore.Id, ChainProductId = testMilk.Id, FromDay = Day, Retail = 1.70m },
            new() { StoreId = farStore.Id, ChainProductId = farMilk.Id, FromDay = Day, Retail = 1.80m },
            new() { StoreId = farStore.Id, ChainProductId = farJuice.Id, FromDay = Day.AddDays(-5), ToDay = Day.AddDays(-1), Retail = 3.00m },
            new() { StoreId = farStore.Id, ChainProductId = farJuice.Id, FromDay = Day, Retail = 4.00m });
        db.PromoAssessments.AddRange(
            new() { StoreId = nearStore.Id, ChainProductId = nearMilk.Id, Day = Day, Current = 1.5m, Class = PromoClass.Real },
            new() { StoreId = nearStore.Id, ChainProductId = nearMilk.Id, Day = Day.AddDays(1), Current = 1.5m, Class = PromoClass.Inflated },
            // Стара промоция, която вече е свършила.
            new() { StoreId = farStore.Id, ChainProductId = farMilk.Id, Day = Day.AddDays(-9), Current = 1m, Class = PromoClass.Real });
        await db.SaveChangesAsync();
    });

    public async Task InDb(Func<AppDbContext, Task> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
