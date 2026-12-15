using Basket.Domain.Models;

namespace Basket.Domain.Geo;

/// <summary>Разстоянията от FR-06: d(a, b) = 1,3 · Хаверсин(a, b).</summary>
public static class GeoDistance
{
    /// <summary>Среден радиус на Земята в км.</summary>
    public const double EarthRadiusKm = 6371.0;

    /// <summary>Разстояние по права линия (по дъгата на сферата) в км.</summary>
    public static double HaversineKm(GeoPoint a, GeoPoint b)
    {
        var dLat = ToRadians(b.Lat - a.Lat);
        var dLon = ToRadians(b.Lon - a.Lon);
        var lat1 = ToRadians(a.Lat);
        var lat2 = ToRadians(b.Lat);

        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);

        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>Разстоянието d от FR-06, с коефициента на заобикаляне в градска среда.</summary>
    public static double RoadKm(GeoPoint a, GeoPoint b)
        => OptimizationDefaults.DetourFactor * HaversineKm(a, b);

    private static double ToRadians(double degrees) => degrees * Math.PI / 180.0;
}
