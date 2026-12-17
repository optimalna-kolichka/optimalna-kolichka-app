using Basket.Domain.Geo;
using Basket.Domain.Models;

namespace Basket.Tests.Optimization;

/// <summary>
/// Малък пример за оптимизатора: изходна точка, магазини с координати в км спрямо нея и цени P[i][s].
/// Разстоянията се смятат както в системата (1,3 · Хаверсин), затова са истинска метрика.
/// </summary>
public sealed class BasketCase
{
    private static readonly GeoPoint Origin = new(42.6977, 23.3219);
    private const double KmPerDegreeLat = 111.195;

    private readonly List<(int Id, GeoPoint Location)> _stores = [];
    private readonly List<decimal?[]> _prices = [];

    public static BasketCase Create() => new();

    /// <summary>Магазин на x км на изток и y км на север от изходната точка.</summary>
    public BasketCase Store(int id, double eastKm, double northKm)
    {
        var lat = Origin.Lat + northKm / KmPerDegreeLat;
        var lon = Origin.Lon + eastKm / (KmPerDegreeLat * Math.Cos(Origin.Lat * Math.PI / 180));
        _stores.Add((id, new GeoPoint(lat, lon)));
        return this;
    }

    /// <summary>Позиция с цена във всеки магазин (в реда на добавяне); null значи, че липсва.</summary>
    public BasketCase Item(params decimal?[] costs)
    {
        if (costs.Length != _stores.Count)
            throw new ArgumentException("Цените трябва да са колкото магазините.");
        _prices.Add(costs);
        return this;
    }

    public PriceMatrix Prices()
    {
        var cells = new PriceCell?[_prices.Count, _stores.Count];
        for (var i = 0; i < _prices.Count; i++)
        {
            for (var s = 0; s < _stores.Count; s++)
            {
                if (_prices[i][s] is { } cost)
                    cells[i, s] = new PriceCell(1000 * (i + 1) + _stores[s].Id, cost, null, 1, cost, null);
            }
        }
        return new PriceMatrix(cells, _stores.Select(s => s.Id).ToArray(), new DateOnly(2026, 12, 16));
    }

    public DistanceMatrix Distances()
    {
        var points = new[] { Origin }.Concat(_stores.Select(s => s.Location)).ToArray();
        var km = new double[points.Length, points.Length];
        for (var a = 0; a < points.Length; a++)
            for (var b = 0; b < points.Length; b++)
                km[a, b] = a == b ? 0 : GeoDistance.RoadKm(points[a], points[b]);
        return new DistanceMatrix(km);
    }

    public BasketQuery Query(int k, OptimizationMode mode = OptimizationMode.Car,
        double consumptionL100 = 7, decimal fuelPriceEur = 1.30m, double maxTourKm = 3)
    {
        var items = _prices.Select(_ => new BasketItem(null, null, false, 1)).ToArray();
        return new BasketQuery(items, Origin, 5, k, mode, consumptionL100, fuelPriceEur, maxTourKm);
    }

    public double RoadKmFromOrigin(int storeId)
    {
        var store = _stores.Single(s => s.Id == storeId);
        return GeoDistance.RoadKm(Origin, store.Location);
    }
}
