using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Basket.Domain.Models;
using Basket.Domain.Snapshot;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Basket.Infrastructure.Geo;
using Basket.Tests.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit.Abstractions;

namespace Basket.Tests.Optimization;

/// <summary>
/// POST /api/basket/optimize през HTTP с истинска база: вход, договорът на отговора (т. 4.2.2)
/// и пълният HTTP отговор за N3 (20 продукта, 30 обекта, k = 3) ≤ 1,5 s (NFR-01).
/// </summary>
public sealed class OptimizeHttpTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 12, 17);
    private static readonly GeoPoint Origin = new(42.6500, 23.3800);

    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private AuthTestFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _database.StartAsync();
        _factory = new AuthTestFactory(_database.GetConnectionString());
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = true,
        });

        using (var scope = _factory.Services.CreateScope())
            await Seed(scope.ServiceProvider.GetRequiredService<AppDbContext>());

        await _factory.Services.GetRequiredService<PriceSnapshotCache>().ReloadAsync(CancellationToken.None);
        await _factory.Services.GetRequiredService<StoreLocator>().ReloadAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    /// <summary>30 обекта на 10 вериги до 4 км; 20 продукта; продукт 21 е само в обект 99 на 1,7 км на юг.</summary>
    private static async Task Seed(AppDbContext db)
    {
        for (var c = 1; c <= 10; c++)
            db.Chains.Add(new ChainEntity { Id = c, Name = $"Верига {c}_{c:D9}" });

        var rng = new Random(16);
        for (var s = 1; s <= 30; s++)
        {
            var km = 0.3 + rng.NextDouble() * 3.7;
            var bearing = rng.NextDouble() * 2 * Math.PI;
            db.Stores.Add(Store(s, (s - 1) % 10 + 1, km, bearing));
        }
        db.Stores.Add(Store(99, 1, 1.7, Math.PI));

        for (var p = 1; p <= 21; p++)
            db.ChainProducts.Add(new ChainProductEntity { Id = p, ChainId = 1, Code = $"{p}", Name = $"Продукт {p}", Category = 1 });
        await db.SaveChangesAsync();

        for (var s = 1; s <= 30; s++)
            for (var p = 1; p <= 20; p++)
                if (rng.NextDouble() < 0.8)
                    db.PriceIntervals.Add(new PriceIntervalEntity
                    {
                        StoreId = s, ChainProductId = p, FromDay = Day, Retail = 1 + rng.Next(0, 500) / 100m,
                    });
        db.PriceIntervals.Add(new PriceIntervalEntity { StoreId = 99, ChainProductId = 21, FromDay = Day, Retail = 8.99m });
        for (var c = 1; c <= 10; c++)
            db.ChainImportDays.Add(new ChainImportDayEntity { ChainId = c, Day = Day, Rows = 60 });
        await db.SaveChangesAsync();
    }

    private static StoreEntity Store(int id, int chainId, double roadKm, double bearing)
    {
        var km = roadKm / 1.3;
        return new StoreEntity
        {
            Id = id, ChainId = chainId, KzpObjectName = $"Обект {id}", Ekatte = "68134",
            GeoStatus = GeoStatus.Found,
            Lat = Origin.Lat + km * Math.Cos(bearing) / 111.195,
            Lon = Origin.Lon + km * Math.Sin(bearing) / (111.195 * Math.Cos(Origin.Lat * Math.PI / 180)),
        };
    }

    private async Task<string> CsrfAsync()
    {
        var response = await _client.GetAsync("/__csrf-token-probe");
        var cookie = response.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN="));
        return cookie.Split(';')[0]["XSRF-TOKEN=".Length..];
    }

    private async Task<HttpResponseMessage> PostAsync(string url, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await CsrfAsync());
        return await _client.SendAsync(request);
    }

    private async Task LoginAsync()
    {
        var response = await PostAsync("/api/auth/register",
            new { userName = "optimizer", email = "optimizer@example.com", password = "StrongPassword123!" });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static object Request(IEnumerable<int> products, string mode, int k, double radiusKm = 5, double maxTourKm = 10)
        => new
        {
            items = products.Select(p => new { chainProductId = p, qty = 1 }).ToArray(),
            origin = new { lat = Origin.Lat, lon = Origin.Lon },
            radiusKm, k, mode, maxTourKm,
        };

    [Fact]
    public async Task WithoutLogin_Is401()
    {
        var response = await PostAsync("/api/basket/optimize", Request([1], "Car", 2));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task N3_FullHttpResponse_WithinOneAndAHalfSeconds()
    {
        await LoginAsync();

        foreach (var mode in new[] { "Car", "Walk" })
        {
            var request = Request(Enumerable.Range(1, 20), mode, 3);
            await PostAsync("/api/basket/optimize", request);   // подгряване

            var watch = Stopwatch.StartNew();
            var response = await PostAsync("/api/basket/optimize", request);
            watch.Stop();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(30, body.GetProperty("candidates").GetArrayLength());
            Assert.Equal(20, body.GetProperty("lines").GetArrayLength());
            Assert.InRange(body.GetProperty("stores").GetArrayLength(), 1, 3);
            output.WriteLine($"N3 {mode}: пълен HTTP отговор {watch.Elapsed.TotalMilliseconds:0} ms");
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), $"{mode}: {watch.Elapsed}");
        }
    }

    [Fact]
    public async Task SC3_OverHttp_IsProblemJson422()
    {
        await LoginAsync();

        var response = await PostAsync("/api/basket/optimize", Request([21], "Walk", 2, radiusKm: 1, maxTourKm: 1));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PRODUCT_UNAVAILABLE", body.GetProperty("errorCode").GetString());
        var product = Assert.Single(body.GetProperty("products").EnumerateArray());
        Assert.Equal("Продукт 21", product.GetProperty("productName").GetString());
        Assert.Equal(99, product.GetProperty("nearestStore").GetProperty("storeId").GetInt32());
        Assert.Equal(1.7, product.GetProperty("nearestStore").GetProperty("distanceKm").GetDouble());
        Assert.Equal(2.0, body.GetProperty("minRadiusKm").GetDouble());
        Assert.Equal(3.5, body.GetProperty("minMaxTourKm").GetDouble());
    }

    [Fact]
    public async Task InvalidParameter_Is400WithErrorCode()
    {
        await LoginAsync();

        var response = await PostAsync("/api/basket/optimize", Request([1], "Car", 5));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("INVALID_K", body.GetProperty("errorCode").GetString());
    }
}
