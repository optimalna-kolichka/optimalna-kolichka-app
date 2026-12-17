using Basket.Domain.Models;
using Basket.Domain.Optimization;

namespace Basket.Tests.Optimization;

public class ObjectivesTests
{
    [Fact]
    public void Car_CostIsPricePlusRoundedFuel()
    {
        var car = new ModeACarObjective(7, 1.30m);   // c_km = 0,091 €/км

        Assert.Equal(0.091m, car.CostPerKm);
        Assert.Equal(0.30m, car.FuelCost(3.3));      // 0,3003 → 0,30
        Assert.Equal(0.32m, car.FuelCost(3.5));      // 0,3185 → 0,32
        Assert.Equal(10.30m, car.Cost(10.00m, 3.3));
        Assert.True(car.IsStoreAllowed(50));
        Assert.True(car.IsTourAllowed(500));
        Assert.Equal(OptimizationMode.Car, car.Mode);
    }

    [Fact]
    public void Car_FuelRoundsHalfAwayFromZero()
    {
        var car = new ModeACarObjective(10, 1m);     // c_km = 0,1 €/км

        Assert.Equal(0.13m, car.FuelCost(1.25));     // 0,125 → 0,13
    }

    [Fact]
    public void Walk_CostIsPriceAndLimitsTour()
    {
        var walk = new ModeBWalkObjective(3);

        Assert.Equal(12.34m, walk.Cost(12.34m, 2.9));
        Assert.True(walk.IsStoreAllowed(1.5));
        Assert.False(walk.IsStoreAllowed(1.51));
        Assert.True(walk.IsTourAllowed(3));
        Assert.False(walk.IsTourAllowed(3.0001));
        Assert.Equal(OptimizationMode.Walk, walk.Mode);
    }

    [Fact]
    public void NegativeParameters_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModeACarObjective(-1, 1.30m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModeACarObjective(7, -0.01m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModeBWalkObjective(double.NaN));
    }

    [Fact]
    public void For_PicksStrategyByMode()
    {
        var items = new[] { new BasketItem(1, null, false, 1) };
        var origin = new GeoPoint(42.7, 23.3);

        var car = OptimizationObjectives.For(new BasketQuery(items, origin, 5, 2, OptimizationMode.Car, 6, 1.50m, 3));
        var walk = OptimizationObjectives.For(new BasketQuery(items, origin, 5, 2, OptimizationMode.Walk, 6, 1.50m, 2.5));

        Assert.Equal(0.09m, Assert.IsType<ModeACarObjective>(car).CostPerKm);
        Assert.Equal(2.5, Assert.IsType<ModeBWalkObjective>(walk).MaxTourKm);
    }
}
