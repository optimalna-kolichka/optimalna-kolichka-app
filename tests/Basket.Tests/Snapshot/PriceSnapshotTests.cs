using Basket.Domain.Models;
using Basket.Domain.Snapshot;

namespace Basket.Tests.Snapshot;

public class PriceSnapshotTests
{
    // Общ продукт 100 (в л): мляко 1 л (продукт 1) и 0,5 л (продукт 2); продукт 3 е без разпознато количество,
    // а продукт 5 е попаднал в групата с друга мерна единица (кг).
    private static readonly SnapshotProduct[] Products =
    [
        new(1, 100, UnitOfMeasure.L, 1m, UnitOfMeasure.L),
        new(2, 100, UnitOfMeasure.L, 0.5m, UnitOfMeasure.L),
        new(3, 100, UnitOfMeasure.L, null, null),
        new(4, null, null, 0.4m, UnitOfMeasure.Kg),
        new(5, 100, UnitOfMeasure.L, 0.4m, UnitOfMeasure.Kg),
    ];

    private static Task<PriceSnapshot> Build(params SnapshotPrice[] prices)
        => PriceSnapshot.BuildAsync(new DateOnly(2026, 12, 16), Products, prices.ToAsyncEnumerable(), CancellationToken.None);

    private static BasketItem Concrete(int productId, decimal packs) => new(productId, null, false, packs);

    private static BasketItem AnyOf(int canonicalId, decimal qty) => new(null, canonicalId, true, qty);

    [Fact]
    public async Task ConcreteProduct_CostsPacksTimesPrice()
    {
        var snapshot = await Build(new SnapshotPrice(10, 4, 3.19m, PromoClass.Real));

        var cell = snapshot.Cell(10, Concrete(4, 3))!;

        Assert.Equal(4, cell.ChainProductId);
        Assert.Equal(3.19m, cell.PackPrice);
        Assert.Equal(3, cell.Packs);
        Assert.Equal(9.57m, cell.Cost);
        Assert.Equal(7.98m, cell.UnitPrice);   // 3,19 / 0,4 кг = 7,975 → 7,98
        Assert.Equal(PromoClass.Real, cell.PromoClass);
    }

    [Fact]
    public async Task ConcreteProduct_WithoutQuantity_HasNoUnitPrice()
    {
        var snapshot = await Build(new SnapshotPrice(10, 3, 2.00m, null));

        var cell = snapshot.Cell(10, Concrete(3, 1))!;

        Assert.Null(cell.UnitPrice);
        Assert.Equal(2.00m, cell.Cost);
    }

    [Fact]
    public async Task MissingProductOrStore_IsNull()
    {
        var snapshot = await Build(new SnapshotPrice(10, 1, 2.00m, null));

        Assert.Null(snapshot.Cell(10, Concrete(2, 1)));
        Assert.Null(snapshot.Cell(11, Concrete(1, 1)));
        Assert.Null(snapshot.Cell(10, AnyOf(999, 1)));
    }

    [Fact]
    public async Task AnyEquivalent_TakesCheapestWholePacks()
    {
        // 1,2 л: два пакета по 1 л = 3,00 €, или три по 0,5 л = 2,70 €.
        var snapshot = await Build(
            new SnapshotPrice(10, 1, 1.50m, null),
            new SnapshotPrice(10, 2, 0.90m, PromoClass.WeakDiscount));

        var cell = snapshot.Cell(10, AnyOf(100, 1.2m))!;

        Assert.Equal(2, cell.ChainProductId);
        Assert.Equal(3, cell.Packs);
        Assert.Equal(2.70m, cell.Cost);
        Assert.Equal(1.80m, cell.UnitPrice);
        Assert.Equal(PromoClass.WeakDiscount, cell.PromoClass);
    }

    [Fact]
    public async Task AnyEquivalent_ExactQuantity_DoesNotRoundUp()
    {
        var snapshot = await Build(new SnapshotPrice(10, 2, 0.90m, null));

        Assert.Equal(2, snapshot.Cell(10, AnyOf(100, 1m))!.Packs);
    }

    [Fact]
    public async Task AnyEquivalent_EqualCost_KeepsLowerProductId()
    {
        var snapshot = await Build(
            new SnapshotPrice(10, 2, 1.00m, null),
            new SnapshotPrice(10, 1, 2.00m, null));

        Assert.Equal(1, snapshot.Cell(10, AnyOf(100, 1m))!.ChainProductId);
    }

    [Fact]
    public async Task AnyEquivalent_SkipsProductsWithoutQuantity()
    {
        var snapshot = await Build(new SnapshotPrice(10, 3, 0.10m, null));

        Assert.Null(snapshot.Cell(10, AnyOf(100, 1m)));
        Assert.Empty(snapshot.StoresOffering(AnyOf(100, 1m)));
        Assert.Equal([10], snapshot.StoresOffering(Concrete(3, 1)));
    }

    [Fact]
    public async Task StoresOffering_UsesReverseIndexes()
    {
        var snapshot = await Build(
            new SnapshotPrice(30, 1, 1.50m, null),
            new SnapshotPrice(10, 2, 0.90m, null),
            new SnapshotPrice(20, 1, 1.40m, null),
            new SnapshotPrice(20, 2, 0.80m, null));

        Assert.Equal([20, 30], snapshot.StoresOffering(Concrete(1, 1)));
        Assert.Equal([10, 20, 30], snapshot.StoresOffering(AnyOf(100, 1m)));
        Assert.Empty(snapshot.StoresOffering(Concrete(4, 1)));
    }

    [Fact]
    public async Task PricesOfUnknownProducts_AreSkipped()
    {
        // Продуктите на тестовите вериги не са в списъка с продукти.
        var snapshot = await Build(new SnapshotPrice(10, 77, 1.00m, null));

        Assert.Equal(0, snapshot.PriceCount);
        Assert.Null(snapshot.Cell(10, Concrete(77, 1)));
    }

    [Fact]
    public async Task AnyEquivalent_SkipsMembersInAnotherUnit()
    {
        var snapshot = await Build(
            new SnapshotPrice(10, 5, 0.10m, null),
            new SnapshotPrice(10, 1, 1.50m, null));

        var cell = snapshot.Cell(10, AnyOf(100, 1m))!;

        Assert.Equal(1, cell.ChainProductId);
        Assert.Equal(1.50m, cell.Cost);
    }

    [Fact]
    public async Task DuplicateOpenInterval_KeepsLowerPrice()
    {
        var snapshot = await Build(
            new SnapshotPrice(10, 1, 1.70m, null),
            new SnapshotPrice(10, 1, 1.60m, null),
            new SnapshotPrice(10, 1, 1.80m, null));

        Assert.Equal(1, snapshot.PriceCount);
        Assert.Equal(1.60m, snapshot.Cell(10, Concrete(1, 1))!.PackPrice);
    }

    [Fact]
    public async Task ImpossiblePrice_IsSkippedWithoutFailingTheLoad()
    {
        var snapshot = await Build(
            new SnapshotPrice(10, 1, 99_999_999.99m, null),
            new SnapshotPrice(10, 2, 0.90m, null));

        Assert.Null(snapshot.Cell(10, Concrete(1, 1)));
        Assert.NotNull(snapshot.Cell(10, Concrete(2, 1)));
    }

    [Fact]
    public void Empty_HasNoDate()
    {
        Assert.Null(PriceSnapshot.Empty.PricesDate);
        Assert.Null(PriceSnapshot.Empty.Cell(1, Concrete(1, 1)));
    }
}
