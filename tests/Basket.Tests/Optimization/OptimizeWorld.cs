using System.Text.Json;
using Basket.Api.Controllers;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Domain.Optimization;
using Basket.Domain.Snapshot;
using Basket.Infrastructure.Geo;
using Basket.Infrastructure.Optimization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Basket.Tests.Optimization;

/// <summary>
/// Малък свят за оптимизацията през контролера: обекти с координати (в км от изходната точка),
/// продукти и цени. Всичко е истинско (StoreLocator, PriceSnapshotCache, BasketOptimizer, BasketDiagnostics),
/// само базата е заменена с данни в паметта.
/// </summary>
public sealed class OptimizeWorld
{
    public static readonly GeoPoint Origin = new(42.6500, 23.3800);   // ж.к. „Младост 1“
    private const double KmPerDegreeLat = 111.195;

    private readonly List<GridStore> _stores = [];
    private readonly List<SnapshotProduct> _products = [];
    private readonly List<SnapshotPrice> _prices = [];
    private readonly Dictionary<int, string> _canonicalNames = [];

    public StoreLocator Locator { get; } = new(Mock.Of<IServiceScopeFactory>(), new StoreGeocodingQueue());

    public PriceSnapshotCache Cache { get; private set; } = null!;

    /// <summary>Обект на road км по права линия на изток (d = 1,3 · Хаверсин = roadKm).</summary>
    public OptimizeWorld Store(int id, int chainId, double roadKm, double bearingDeg = 90)
    {
        var km = roadKm / 1.3;
        var rad = bearingDeg * Math.PI / 180;
        var lat = Origin.Lat + km * Math.Cos(rad) / KmPerDegreeLat;
        var lon = Origin.Lon + km * Math.Sin(rad) / (KmPerDegreeLat * Math.Cos(Origin.Lat * Math.PI / 180));
        _stores.Add(new GridStore(id, chainId, $"Верига {chainId}", $"Обект {id}", new GeoPoint(lat, lon)));
        return this;
    }

    public OptimizeWorld Product(int id, string name, int? canonicalId = null, decimal? qty = null, UnitOfMeasure? unit = null)
    {
        _products.Add(new SnapshotProduct(id, canonicalId, unit, qty, unit, name));
        if (canonicalId is { } c)
            _canonicalNames[c] = name;
        return this;
    }

    public OptimizeWorld Price(int storeId, int productId, decimal price)
    {
        _prices.Add(new SnapshotPrice(storeId, productId, price, null));
        return this;
    }

    public async Task<BasketController> BuildAsync()
    {
        Locator.Load(_stores);
        Cache = new PriceSnapshotCache(new Source(this));
        await Cache.ReloadAsync(CancellationToken.None);
        return new BasketController(Cache, Locator, new BasketOptimizer(), new BasketDiagnostics(Cache, Locator));
    }

    public static async Task<IActionResult> Post(BasketController controller, OptimizeRequest request, decimal? adminFuel = null)
    {
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(s => s.GetFuelPriceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(adminFuel);
        return await controller.Optimize(request, settings.Object, CancellationToken.None);
    }

    public static OptimizeRequest Request(IEnumerable<OptimizeItemDto> items, string mode = "Car", int k = 2,
        double radiusKm = 5, double maxTourKm = 3, double consumption = 7, decimal? fuel = 1.30m)
        => new(null, items.ToList(), new OriginDto(Origin.Lat, Origin.Lon), radiusKm, k, mode, consumption, fuel, maxTourKm);

    public static OptimizeItemDto Item(int productId, decimal qty = 1) => new(productId, null, false, qty);

    /// <summary>Отговорът като JSON, както го вижда клиентът.</summary>
    public static JsonElement Json(IActionResult result)
    {
        var value = Assert.IsAssignableFrom<ObjectResult>(result).Value;
        return JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    public static int? Status(IActionResult result) => (result as ObjectResult)?.StatusCode ?? (result is OkObjectResult ? 200 : null);

    /// <summary>Пълното изброяване върху същите кандидати и цени, както ги строи контролерът.</summary>
    public BruteForceReference.Answer Reference(BasketQuery query)
    {
        var snapshot = Cache.Current;
        var allowed = query.Items.SelectMany(snapshot.StoresOffering).ToHashSet();
        var candidates = Locator.FindCandidates(query.Origin, query.RadiusKm, allowed);
        var matrix = Cache.BuildPriceMatrix(query.Items, candidates);
        return BruteForceReference.Solve(query, matrix, candidates.Distances, OptimizationObjectives.For(query));
    }

    private sealed class Source(OptimizeWorld world) : IPriceSnapshotSource
    {
        public Task<PriceSnapshot> LoadAsync(CancellationToken ct) => PriceSnapshot.BuildAsync(
            new DateOnly(2026, 12, 17), world._products, world._prices.ToAsyncEnumerable(), ct, world._canonicalNames);
    }
}
