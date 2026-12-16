using Basket.Domain.Models;

namespace Basket.Infrastructure.Geo;

/// <summary>Обект с координати, който участва в подбора на кандидатите.</summary>
public record GridStore(int StoreId, int ChainId, string Chain, string Address, GeoPoint Location);

/// <summary>
/// Обектите с координати, разпределени в клетки по 0,05° (т. 4.1.2).
/// За радиус R се обхождат само клетките около изходната точка, а не всички обекти.
/// </summary>
public sealed class StoreGrid
{
    public const double CellDegrees = 0.05;
    private const double KmPerDegreeLat = 111.195;

    private readonly Dictionary<(int Row, int Col), List<GridStore>> _cells = new();
    private readonly Dictionary<int, GridStore> _byId = new();

    public StoreGrid(IEnumerable<GridStore> stores)
    {
        foreach (var store in stores)
        {
            _byId[store.StoreId] = store;
            var key = CellOf(store.Location);
            if (!_cells.TryGetValue(key, out var list))
                _cells[key] = list = new List<GridStore>();
            list.Add(store);
        }
    }

    public static StoreGrid Empty { get; } = new(Array.Empty<GridStore>());

    public int Count => _byId.Count;

    public GridStore? Find(int storeId) => _byId.GetValueOrDefault(storeId);

    /// <summary>
    /// Обектите от клетките, които покриват кръг с радиус radiusKm по права линия около origin.
    /// Резултатът може да съдържа и по-далечни обекти; точното разстояние се проверява после.
    /// </summary>
    public IEnumerable<GridStore> Around(GeoPoint origin, double radiusKm)
    {
        var latSpan = radiusKm / KmPerDegreeLat;
        // Градусът дължина е най-къс на най-отдалечената от екватора ширина в кръга, затова косинусът се взема там.
        var farLat = Math.Min(89.9, Math.Abs(origin.Lat) + latSpan);
        var cosLat = Math.Max(0.01, Math.Cos(farLat * Math.PI / 180.0));
        var lonSpan = radiusKm / (KmPerDegreeLat * cosLat);

        var (minRow, minCol) = CellOf(new GeoPoint(origin.Lat - latSpan, origin.Lon - lonSpan));
        var (maxRow, maxCol) = CellOf(new GeoPoint(origin.Lat + latSpan, origin.Lon + lonSpan));

        for (var row = minRow; row <= maxRow; row++)
        for (var col = minCol; col <= maxCol; col++)
        {
            if (!_cells.TryGetValue((row, col), out var list))
                continue;
            foreach (var store in list)
                yield return store;
        }
    }

    private static (int Row, int Col) CellOf(GeoPoint p)
        => ((int)Math.Floor(p.Lat / CellDegrees), (int)Math.Floor(p.Lon / CellDegrees));
}
