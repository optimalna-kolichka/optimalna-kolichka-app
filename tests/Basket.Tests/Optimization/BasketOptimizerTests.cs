using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Domain.Optimization;

namespace Basket.Tests.Optimization;

public class BasketOptimizerTests
{
    private readonly BasketOptimizer _optimizer = new();

    // ---- КП-1: петте малки набора срещу еталона ----

    public static TheoryData<string, int, OptimizationMode> SmallCases()
    {
        var data = new TheoryData<string, int, OptimizationMode>();
        foreach (var name in SmallCaseNames)
            for (var k = 1; k <= 3; k++)
                foreach (var mode in new[] { OptimizationMode.Car, OptimizationMode.Walk })
                    data.Add(name, k, mode);
        return data;
    }

    private static readonly string[] SmallCaseNames = ["близък-срещу-евтин", "разделена-кошница", "една-верига", "три-магазина", "далечен-магазин"];

    private static BasketCase SmallCase(string name) => name switch
    {
        // Близкият магазин е малко по-скъп; далечният е по-евтин, но горивото го изяжда.
        "близък-срещу-евтин" => BasketCase.Create()
            .Store(11, 0.4, 0.2).Store(12, 4.0, -2.0).Store(13, -1.0, 1.0)
            .Item(2.49m, 2.19m, 2.59m)
            .Item(1.20m, 0.99m, null)
            .Item(3.10m, 2.80m, 3.00m),
        // Всеки магазин е най-евтин за различни позиции, а един не предлага всичко.
        "разделена-кошница" => BasketCase.Create()
            .Store(21, 0.5, 0.5).Store(22, -0.6, 0.3).Store(23, 0.2, -0.8).Store(24, 1.5, 1.5)
            .Item(5.00m, 3.00m, 4.50m, 4.90m)
            .Item(2.00m, 2.50m, 1.10m, 2.20m)
            .Item(null, 7.00m, 7.20m, 6.10m)
            .Item(0.90m, 0.95m, 0.85m, null),
        // Обекти на една верига с еднакви цени на различно разстояние (равни цени, различна обиколка).
        "една-верига" => BasketCase.Create()
            .Store(35, 1.2, 0.0).Store(31, 0.7, 0.4).Store(33, -0.3, -0.9).Store(32, 0.0, 1.4)
            .Item(1.99m, 1.99m, 2.05m, 1.99m)
            .Item(4.49m, 4.49m, 4.10m, 4.49m)
            .Item(0.79m, 0.79m, 0.79m, 0.79m),
        // Всяка позиция е само в един магазин: трябват точно три.
        "три-магазина" => BasketCase.Create()
            .Store(41, 0.3, 0.0).Store(42, 0.0, 0.4).Store(43, -0.5, 0.0).Store(44, 0.0, -0.2)
            .Item(1.00m, null, null, null)
            .Item(null, 2.00m, null, 2.40m)
            .Item(null, null, 3.00m, null),
        // Най-евтиният магазин е далеч: в Режим Б се маха предварително.
        "далечен-магазин" => BasketCase.Create()
            .Store(51, 0.6, 0.3).Store(52, 3.0, 2.0).Store(53, -0.4, 0.5)
            .Item(10.00m, 6.00m, 9.50m)
            .Item(2.00m, 1.50m, 2.10m),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(SmallCases))]
    public void SmallCase_MatchesBruteForce(string name, int k, OptimizationMode mode)
    {
        var c = SmallCase(name);
        AssertMatchesReference(c.Query(k, mode), c.Prices(), c.Distances());
    }

    // ---- Случайни примери срещу еталона ----

    [Fact]
    public void RandomCases_MatchBruteForce()
    {
        var rng = new Random(20261217);
        var outcomes = new Dictionary<string, int>();
        for (var run = 0; run < 2000; run++)
        {
            var c = BasketCase.Create();
            var stores = rng.Next(1, 8);
            var ids = Enumerable.Range(1, 40).OrderBy(_ => rng.Next()).Take(stores).ToArray();
            foreach (var id in ids)
                c.Store(id, rng.NextDouble() * 6 - 3, rng.NextDouble() * 6 - 3);

            // Малко различни цени, за да има много равни резултати; някои магазини са „една верига“.
            var chainOf = ids.Select(_ => rng.Next(0, 3)).ToArray();
            var items = rng.Next(1, 6);
            for (var i = 0; i < items; i++)
            {
                var chainPrice = Enumerable.Range(0, 3).Select(_ => (decimal?)(1 + rng.Next(0, 5) * 0.25m)).ToArray();
                var row = new decimal?[stores];
                for (var s = 0; s < stores; s++)
                    row[s] = rng.NextDouble() < 0.25 ? null : chainPrice[chainOf[s]];
                c.Item(row);
            }

            var k = rng.Next(1, 4);
            var mode = rng.Next(2) == 0 ? OptimizationMode.Car : OptimizationMode.Walk;
            var fuel = rng.Next(3) == 0 ? 0m : 1.30m;
            var query = c.Query(k, mode, fuelPriceEur: fuel, maxTourKm: 1 + rng.NextDouble() * 8);

            var outcome = AssertMatchesReference(query, c.Prices(), c.Distances(), $"пример {run}");
            outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
        }

        // Наборът трябва да стига до всички изходи, иначе сравнението не доказва много.
        foreach (var expected in new[] { "1", "2", "3", nameof(BasketFailureCode.ProductUnavailable),
                     nameof(BasketFailureCode.StoreLimitExceeded), nameof(BasketFailureCode.TourLimitExceeded) })
            Assert.True(outcomes.GetValueOrDefault(expected) >= 10, $"{expected}: {outcomes.GetValueOrDefault(expected)}");
    }

    /// <returns>Кодът на неуспеха или броят избрани магазини.</returns>
    private string AssertMatchesReference(BasketQuery query, PriceMatrix prices, DistanceMatrix distances, string label = "")
    {
        var objective = OptimizationObjectives.For(query);
        var expected = BruteForceReference.Solve(query, prices, distances, objective);
        var actual = _optimizer.Optimize(query, prices, distances, objective);

        if (expected.Failure is { } code)
        {
            var failure = Assert.IsType<BasketFailure>(actual);
            Assert.True(code == failure.Code, $"{label}: очаквах {code}, получих {failure.Code}");
            return code.ToString();
        }

        var result = Assert.IsType<BasketResult>(actual);
        Assert.True(expected.StoreIds.SequenceEqual(result.StoreIdsInVisitOrder.Order()),
            $"{label}: очаквах [{string.Join(",", expected.StoreIds)}], получих [{string.Join(",", result.StoreIdsInVisitOrder)}]");
        Assert.Equal(expected.TotalCost, result.TotalCost);
        Assert.Equal(expected.BasketPrice, result.BasketPrice);
        Assert.Equal(expected.TourKm, result.TourKm, 9);
        Assert.Equal(expected.BestSingleId, result.BestSingleStoreId);
        Assert.Equal(expected.BestSingleCost, result.BestSingleStoreCost);

        // Всяка позиция е от най-евтиния магазин в K, при равна сума от този с по-малък идентификатор.
        foreach (var line in result.Lines)
        {
            var cheapest = Enumerable.Range(0, prices.StoreIds.Count)
                .Where(s => expected.StoreIds.Contains(prices.StoreIds[s]) && prices.Cells[line.ItemIndex, s] is not null)
                .OrderBy(s => prices.Cells[line.ItemIndex, s]!.Cost)
                .ThenBy(s => prices.StoreIds[s])
                .First();
            Assert.Equal(prices.StoreIds[cheapest], line.StoreId);
        }
        Assert.Equal(expected.BestSingleCost is null ? null : expected.BestSingleCost - expected.TotalCost, result.Savings);
        Assert.Equal(result.TotalCost, result.BasketPrice + result.FuelCost);
        Assert.Equal(result.BasketPrice, result.Lines.Sum(l => l.Sum));
        return result.StoreIdsInVisitOrder.Count.ToString();
    }

    // ---- Правилата при равен резултат (FR-18) ----

    [Fact]
    public void EqualCost_FewerStoresWins()
    {
        var c = BasketCase.Create()
            .Store(1, 1, 0).Store(2, -1, 0)
            .Item(1m, 1m)
            .Item(2m, 2m);

        var result = Optimize(c, c.Query(2, fuelPriceEur: 0m));

        Assert.Single(result.StoreIdsInVisitOrder);
    }

    [Fact]
    public void EqualCostAndSize_ShorterTourWins_EvenWhenFoundLater()
    {
        // Магазин 1 е първи по ред, но е по-далеч; в Режим Б цената е равна, затова отрязването трябва да е със строго „>“.
        var c = BasketCase.Create()
            .Store(1, 2, 0).Store(2, 1, 0)
            .Item(3m, 3m);

        var result = Optimize(c, c.Query(1, OptimizationMode.Walk, maxTourKm: 10));

        Assert.Equal([2], result.StoreIdsInVisitOrder);
    }

    [Fact]
    public void ToursWithinOneMetre_AreEqual_SoLowestIdWins()
    {
        // Обиколката до магазин 4 е с около 0,3 м по-дълга от тази до магазин 9. С точност 1 м двете са равни,
        // затова печели по-малкият идентификатор, а не по-късата обиколка.
        var c = BasketCase.Create()
            .Store(4, 1.00015, 0).Store(9, -1.00004, 0)
            .Item(3m, 3m);

        var tour4 = 2 * c.RoadKmFromOrigin(4);
        var tour9 = 2 * c.RoadKmFromOrigin(9);
        Assert.True(tour4 > tour9);
        Assert.Equal(Math.Round(tour4, 3), Math.Round(tour9, 3));

        var result = Optimize(c, c.Query(1, OptimizationMode.Walk, maxTourKm: 10));

        Assert.Equal([4], result.StoreIdsInVisitOrder);
        Assert.Equal(4, result.BestSingleStoreId);
    }

    [Fact]
    public void BestSingleStore_FollowsTheSameTieRules()
    {
        var c = BasketCase.Create()
            .Store(1, 2, 0).Store(2, 1, 0)
            .Item(3m, 3m);

        var result = Optimize(c, c.Query(2, OptimizationMode.Walk, maxTourKm: 10));

        Assert.Equal(2, result.BestSingleStoreId);
        Assert.Equal(0m, result.Savings);
    }

    [Fact]
    public void EqualEverything_LowestIdWins()
    {
        var c = BasketCase.Create()
            .Store(7, 1, 0).Store(3, -1, 0)
            .Item(3m, 3m);

        var result = Optimize(c, c.Query(1, OptimizationMode.Walk, maxTourKm: 10));

        Assert.Equal([3], result.StoreIdsInVisitOrder);
    }

    // ---- Резултатът (FR-19) ----

    [Fact]
    public void SplitBasket_BuysEachItemWhereCheapest()
    {
        var c = BasketCase.Create()
            .Store(1, 0.5, 0).Store(2, 0, 0.5)
            .Item(1.00m, 3.00m)
            .Item(5.00m, 2.00m);

        var result = Optimize(c, c.Query(2));

        Assert.Equal(1, result.Lines[0].StoreId);
        Assert.Equal(2, result.Lines[1].StoreId);
        Assert.Equal(3.00m, result.BasketPrice);
        var objective = new ModeACarObjective(7, 1.30m);
        Assert.Equal(objective.FuelCost(result.TourKm), result.FuelCost);
        Assert.Equal(2, result.BestSingleStoreId);  // сам: 6,00 € в магазин 1 и 5,00 € в магазин 2
        Assert.Equal(5.00m + objective.FuelCost(2 * c.RoadKmFromOrigin(2)), result.BestSingleStoreCost);
        Assert.Equal(result.BestSingleStoreCost - result.TotalCost, result.Savings);
        Assert.Equal(new DateOnly(2026, 12, 16), result.PricesDate);
    }

    [Fact]
    public void NoSingleStoreCoversList_SavingsAreNull()
    {
        var c = BasketCase.Create()
            .Store(1, 0.5, 0).Store(2, 0, 0.5)
            .Item(1.00m, null)
            .Item(null, 2.00m);

        var result = Optimize(c, c.Query(2));

        Assert.Null(result.BestSingleStoreId);
        Assert.Null(result.BestSingleStoreCost);
        Assert.Null(result.Savings);
    }

    [Fact]
    public void VisitOrder_IsTheShortestTour()
    {
        // Три магазина по права линия на изток: най-краткият път е 1 → 2 → 3 или обратно.
        var c = BasketCase.Create()
            .Store(3, 3, 0).Store(1, 1, 0).Store(2, 2, 0)
            .Item(1m, null, null)
            .Item(null, 1m, null)
            .Item(null, null, 1m);

        var result = Optimize(c, c.Query(3));

        Assert.True(result.StoreIdsInVisitOrder.SequenceEqual([1, 2, 3]) || result.StoreIdsInVisitOrder.SequenceEqual([3, 2, 1]));
        Assert.Equal(2 * c.RoadKmFromOrigin(3), result.TourKm, 6);
    }

    // ---- Неуспехите (FR-20, само кодът) ----

    [Fact]
    public void ItemMissingEverywhere_IsProductUnavailable()
    {
        var c = BasketCase.Create()
            .Store(1, 0.5, 0)
            .Item(1m)
            .Item((decimal?)null);

        Assert.Equal(BasketFailureCode.ProductUnavailable, Fail(c, c.Query(2)));
    }

    [Fact]
    public void NeedsMoreStoresThanK_IsStoreLimitExceeded()
    {
        var c = BasketCase.Create()
            .Store(1, 0.5, 0).Store(2, 0, 0.5)
            .Item(1m, null)
            .Item(null, 1m);

        Assert.Equal(BasketFailureCode.StoreLimitExceeded, Fail(c, c.Query(1)));
        Assert.Equal(BasketFailureCode.StoreLimitExceeded, Fail(c, c.Query(1, OptimizationMode.Walk, maxTourKm: 100)));
    }

    [Fact]
    public void CoverableOnlyBeyondMaxTour_IsTourLimitExceeded()
    {
        var c = BasketCase.Create()
            .Store(1, 1.0, 0).Store(2, -1.0, 0)
            .Item(1m, null)
            .Item(null, 1m);

        // Всеки магазин поотделно е в рамките на D_max, но заедно обиколката е по-дълга.
        var maxTour = 2 * c.RoadKmFromOrigin(1) + 0.1;

        Assert.Equal(BasketFailureCode.TourLimitExceeded, Fail(c, c.Query(2, OptimizationMode.Walk, maxTourKm: maxTour)));
    }

    [Fact]
    public void WalkMode_DropsStoresBeyondHalfOfMaxTour()
    {
        var c = BasketCase.Create()
            .Store(1, 0.5, 0).Store(2, 2.0, 0)
            .Item(5m, 1m);

        var walk = Optimize(c, c.Query(1, OptimizationMode.Walk, maxTourKm: 3));
        var car = Optimize(c, c.Query(1, OptimizationMode.Car));

        Assert.Equal([1], walk.StoreIdsInVisitOrder);
        Assert.Equal([2], car.StoreIdsInVisitOrder);
    }

    // ---- Невалиден вход ----

    [Fact]
    public void InvalidK_Throws()
    {
        var c = BasketCase.Create().Store(1, 0.5, 0).Item(1m);

        Assert.Throws<ArgumentOutOfRangeException>(() => Run(c, c.Query(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Run(c, c.Query(4)));
    }

    [Fact]
    public void EmptyList_Throws()
    {
        var c = BasketCase.Create().Store(1, 0.5, 0);

        Assert.Throws<ArgumentException>(() => Run(c, c.Query(2)));
    }

    [Fact]
    public void MismatchedMatrices_Throw()
    {
        var c = BasketCase.Create().Store(1, 0.5, 0).Store(2, 0, 0.5).Item(1m, 2m);
        var wrongDistances = new DistanceMatrix(new double[2, 2]);

        Assert.Throws<ArgumentException>(() =>
            _optimizer.Optimize(c.Query(2), c.Prices(), wrongDistances, new ModeACarObjective(7, 1.30m)));
    }

    private BasketOutcome Run(BasketCase c, BasketQuery query)
        => _optimizer.Optimize(query, c.Prices(), c.Distances(), OptimizationObjectives.For(query));

    private BasketResult Optimize(BasketCase c, BasketQuery query) => Assert.IsType<BasketResult>(Run(c, query));

    private BasketFailureCode Fail(BasketCase c, BasketQuery query) => Assert.IsType<BasketFailure>(Run(c, query)).Code;
}
