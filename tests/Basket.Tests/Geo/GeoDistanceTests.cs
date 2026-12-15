using Basket.Domain.Geo;
using Basket.Domain.Models;

namespace Basket.Tests.Geo;

public class GeoDistanceTests
{
    [Fact]
    public void Haversine_SamePoint_IsZero()
    {
        var p = new GeoPoint(42.6977, 23.3219);

        Assert.Equal(0, GeoDistance.HaversineKm(p, p), 9);
    }

    [Fact]
    public void Haversine_OneDegreeAlongMeridian_Is111Km()
    {
        var a = new GeoPoint(42, 23);
        var b = new GeoPoint(43, 23);

        Assert.Equal(111.195, GeoDistance.HaversineKm(a, b), 0.01);
    }

    [Fact]
    public void Haversine_OneDegreeAlongEquator_Is111Km()
    {
        Assert.Equal(111.195, GeoDistance.HaversineKm(new GeoPoint(0, 0), new GeoPoint(0, 1)), 0.01);
    }

    [Fact]
    public void Haversine_IsSymmetric()
    {
        var sofia = new GeoPoint(42.6977, 23.3219);
        var plovdiv = new GeoPoint(42.1354, 24.7453);

        Assert.Equal(GeoDistance.HaversineKm(sofia, plovdiv), GeoDistance.HaversineKm(plovdiv, sofia), 9);
    }

    [Fact]
    public void RoadKm_IsHaversineTimesDetourFactor()
    {
        var a = new GeoPoint(42.6977, 23.3219);
        var b = new GeoPoint(42.6500, 23.3800);

        Assert.Equal(1.3 * GeoDistance.HaversineKm(a, b), GeoDistance.RoadKm(a, b), 9);
    }
}
