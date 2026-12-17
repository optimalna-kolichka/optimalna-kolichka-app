using Basket.Domain.Optimization;

namespace Basket.Tests.Optimization;

public class TourPlannerTests
{
    // 0 е изходната точка; кандидатите 0, 1, 2 са с индекси 1, 2, 3 в матрицата.
    private static readonly double[,] D =
    {
        { 0, 1, 5, 2 },
        { 1, 0, 2, 9 },
        { 5, 2, 0, 2 },
        { 2, 9, 2, 0 },
    };

    [Fact]
    public void Empty_IsZero()
    {
        var (km, order) = TourPlanner.Shortest([], D);

        Assert.Equal(0, km);
        Assert.Empty(order);
    }

    [Fact]
    public void SingleStore_IsThereAndBack()
    {
        var (km, order) = TourPlanner.Shortest([1], D);

        Assert.Equal(10, km);
        Assert.Equal([1], order);
    }

    [Fact]
    public void ThreeStores_FindsShortestOrder()
    {
        // 0 → a(1) → b(2) → c(2) → 0(2) = 1 + 2 + 2 + 2 = 7; обратният път е също 7, остава първият.
        var (km, order) = TourPlanner.Shortest([0, 1, 2], D);

        Assert.Equal(7, km);
        Assert.Equal([0, 1, 2], order);
    }

    [Fact]
    public void MoreThanThreeStores_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TourPlanner.Shortest([0, 1, 2, 3], new double[5, 5]));
    }
}
