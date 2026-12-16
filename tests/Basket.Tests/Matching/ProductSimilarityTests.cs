using Basket.Domain.Matching;
using Basket.Domain.Models;

namespace Basket.Tests.Matching;

public class ProductSimilarityTests
{
    private static ChainProduct Product(
        string name, string? brand = null, decimal? qty = null, UnitOfMeasure? unit = null,
        string? gtin = null, short category = 1)
        => new(0, 0, "", name, category, gtin, brand, qty, unit, null);

    // Имената са от една дума, за да е T точно 1 − (разлики / дължина).
    [Theory]
    [InlineData("абвг", "абвг", 1.0)]
    [InlineData("абвг", "абвж", 0.75)]
    [InlineData("абвг", "деж", 0.0)]
    public void NameSimilarity_IsNormalizedLevenshtein(string a, string b, double expected)
        => Assert.Equal((decimal)expected, ProductSimilarity.NameSimilarity(a, b));

    [Fact]
    public void Sim_KnownBrands_UsesAllWeights()
    {
        var a = Product("абвг", brand: "м", qty: 1, unit: UnitOfMeasure.Kg);

        // 0,6 · 0,75 + 0,25 + 0,15
        Assert.Equal(0.85m, ProductSimilarity.Sim(a, a with { Name = "абвж" }));
        // 0,6 · 0,75 + 0 + 0,15
        Assert.Equal(0.60m, ProductSimilarity.Sim(a, a with { Name = "абвж", Brand = "н" }));
    }

    [Fact]
    public void Sim_UnknownBrand_IsRescaled()
    {
        var a = Product("абвг", brand: "м", qty: 1, unit: UnitOfMeasure.Kg);

        // (0,6 · 0,5 + 0,15) / 0,75
        Assert.Equal(0.60m, ProductSimilarity.Sim(a, a with { Name = "абдж", Brand = null }));
    }

    [Fact]
    public void Sim_UnknownQuantity_GivesNoQuantityPoints()
    {
        var a = Product("абвг", brand: "м", qty: 1, unit: UnitOfMeasure.Kg);

        Assert.Equal(0.85m, ProductSimilarity.Sim(a, a with { Qty = null, Unit = null }));
    }

    [Theory]
    [InlineData("абвж", MatchDecision.Merge)]      // T = 0,75 → sim точно 0,80
    [InlineData("абдж", MatchDecision.Review)]     // T = 0,50 → sim точно 0,60
    [InlineData("аежз", MatchDecision.Distinct)]   // T = 0,25 → sim 0,40
    public void Compare_ExactThresholds(string name, MatchDecision expected)
    {
        var a = Product("абвг", qty: 1, unit: UnitOfMeasure.Kg);

        Assert.Equal(expected, ProductSimilarity.Compare(a, a with { Name = name }));
    }

    [Fact]
    public void Compare_ThresholdWithRepeatingFraction_IsStillMerge()
    {
        // T = 2/3, същата марка и количество: 0,4 + 0,25 + 0,15 = 0,80
        var a = Product("абвг", brand: "м", qty: 1, unit: UnitOfMeasure.Kg);

        Assert.Equal(MatchDecision.Merge, ProductSimilarity.Compare(a, a with { Name = "абвгде" }));
    }

    [Theory]
    [InlineData(0.9, MatchDecision.Merge)]         // точно 10% разлика
    [InlineData(0.899, MatchDecision.Distinct)]
    public void Compare_QuantityTolerance(double qty, MatchDecision expected)
    {
        var a = Product("абвг", qty: 1, unit: UnitOfMeasure.Kg);

        Assert.Equal(expected, ProductSimilarity.Compare(a, a with { Qty = (decimal)qty }));
        Assert.Equal(expected, ProductSimilarity.Compare(a with { Qty = (decimal)qty }, a));
    }

    [Fact]
    public void Compare_DifferentUnits_IsDistinct()
    {
        var a = Product("абвг", qty: 1, unit: UnitOfMeasure.Kg);

        Assert.Equal(MatchDecision.Distinct, ProductSimilarity.Compare(a, a with { Unit = UnitOfMeasure.L }));
    }

    [Fact]
    public void Compare_SameBarcode_MergesAcrossCategories()
        => Assert.Equal(MatchDecision.Merge, ProductSimilarity.Compare(
            Product("абвг", gtin: "4006381333931", category: 1),
            Product("съвсем друго", gtin: "4006381333931", category: 2)));

    [Fact]
    public void Compare_DifferentBarcodes_NeverMerge()
        => Assert.Equal(MatchDecision.Distinct, ProductSimilarity.Compare(
            Product("абвг", gtin: "4006381333931"), Product("абвг", gtin: "3800000000003")));

    [Fact]
    public void Compare_DifferentCategories_IsDistinct()
        => Assert.Equal(MatchDecision.Distinct, ProductSimilarity.Compare(
            Product("абвг", category: 1), Product("абвг", category: 2)));

    [Fact]
    public void Compare_NamesOfServiceWordsOnly_DoNotMerge()
        => Assert.Equal(MatchDecision.Distinct, ProductSimilarity.Compare(Product("промо бр"), Product("пакет")));

    // Имената са от реалните данни. Всички двойки имат sim поне 0,80.
    [Theory]
    [InlineData("ЧАЙ АХМАД МАНГО И ЛИЧИ 20Х2ГР", "ЧАЙ АХМАД МАЛИНА И НАР 20Х2ГР", MatchDecision.Review)]
    [InlineData("КМ ВЕРЕЯ 2% 400ГР", "КМ ВЕРЕЯ 2.9% 400ГР", MatchDecision.Review)]
    [InlineData("ПРЕЗИДЕНТ СИРЕНЕ 0.770 КУТИЯ", "ПРЕЗИДЕНТ СИРЕНЕ 0.330 КУТИЯ", MatchDecision.Review)]
    [InlineData("ВИНО БЯЛО МЕЛНИК ЛОГОДАЖ 750МЛ", "ВИНО РОЗЕ МЕЛНИК ЛОГОДАЖ 750МЛ", MatchDecision.Review)]
    [InlineData("ПЮРЕ ТЕЛЕШКО С МОРКОВИ И КАРТОФИ 190ГР ГАНЧЕВ", "ПЮРЕ ПИЛЕШКО С МОРКОВИ И КАРТОФИ 190ГР ГАНЧЕВ", MatchDecision.Review)]
    [InlineData("ЧАЙ БИО БИОПРОГРАМА ЛАЙКА 20 БР Х 1.5 ГР", "ЧАЙ БИОПРОГРАМА БИОБРОНХО 20БР Х 1.5Г КУТИЯ", MatchDecision.Review)]
    [InlineData("БИСКВИТИ ЕВЕРЕСТ МАСЛО 220Г ПОБЕДА", "БИСКВИТИ ЕВЕРЕСТ КАКАО 215Г ПОБЕДА", MatchDecision.Review)]
    // Само едното име има нещо повече.
    [InlineData("МОКРИ КЪРПИ ЛАРА УНИВЕРСАЛНИ АЛОЕ 50БР", "МОКРИ КЪРПИ ЛАРА УНИВЕРСАЛНИ 50БР", MatchDecision.Merge)]
    // Изписване, съкращение, количество, дълъг код и общи думи не са разлика.
    [InlineData("ШАМПОАН ЛИПА И ЛАЙКА БОЧКО 400МЛ", "Шампоан БОЧКО Липа&Лайки 400 мл", MatchDecision.Merge)]
    [InlineData("ЛЮТЕНИЦА ДЕРОНИ ЕДРОСМЛ. 520ГР", "ЛЮТЕНИЦА DERONI ЕДРОСМЛЯНА 500 Г", MatchDecision.Merge)]
    [InlineData("БЕБЕЛАН КРУША 190ГР 4218", "БЕБЕЛАН КРУША 190ГР 1175", MatchDecision.Merge)]
    [InlineData("БОЧКО ПЗ ПЪПЕШ 75мл", "ПАСТА БОЧКО 75 мл. ПЪПЕШ", MatchDecision.Merge)]
    public void Compare_WordsMissingOnBothSides_GoToReview(string a, string b, MatchDecision expected)
    {
        var (x, y) = (Parsed(a), Parsed(b));

        Assert.True(ProductSimilarity.Sim(x, y) >= ProductSimilarity.MergeThreshold);
        Assert.Equal(expected, ProductSimilarity.Compare(x, y));
        Assert.Equal(expected, ProductSimilarity.Compare(y, x));
    }

    private static ChainProduct Parsed(string name)
    {
        var quantity = QuantityParser.Parse(name);
        return Product(name, "м", quantity?.Quantity, quantity?.Unit);
    }
}
