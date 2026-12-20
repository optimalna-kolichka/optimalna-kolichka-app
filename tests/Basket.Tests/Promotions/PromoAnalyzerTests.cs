using Basket.Domain.Models;
using Basket.Domain.Promotions;

namespace Basket.Tests.Promotions;

/// <summary>FR-21 to FR-24, architecture 5.2.4; the boundary cases of КП-2 and scenario СЦ-4.</summary>
public class PromoAnalyzerTests
{
    private static readonly DateOnly T = new(2026, 12, 18);
    private readonly PromoAnalyzer _analyzer = new();

    /// <summary>Builds a history day by day: each part is (days, retail, promo) and the parts follow each other.</summary>
    private static List<DailyPrice> History(DateOnly first, params (int Days, decimal? Retail, decimal? Promo)[] parts)
    {
        var result = new List<DailyPrice>();
        var day = first;
        foreach (var (days, retail, promo) in parts)
            for (var i = 0; i < days; i++, day = day.AddDays(1))
                if (retail is not null || promo is not null)
                    result.Add(new DailyPrice(day, retail, promo));
        return result;
    }

    /// <summary>40 days at <paramref name="retail"/> before t, then a promotion on t at <paramref name="promo"/>.</summary>
    private static List<DailyPrice> FlatThenPromo(decimal retail, decimal promo)
        => History(T.AddDays(-40), (40, retail, null), (1, retail, promo));

    [Fact]
    public void Assess_Sc4_IsInflated()
    {
        // СЦ-4: 30 days at 2,00 €, 7 days at 2,60 €, now 2,08 € in promotion (label "−20%").
        var history = History(T.AddDays(-37), (30, 2.00m, null), (7, 2.60m, null), (1, 2.60m, 2.08m));

        var a = _analyzer.Assess(history, 2.08m, T);

        Assert.Equal(T, a.PromoStart);
        Assert.Equal(2.00m, a.P30);
        Assert.Equal(-0.04m, a.Delta);
        Assert.True(a.H);
        Assert.Equal(PromoClass.Inflated, a.Class);
    }

    [Fact]
    public void Assess_DeltaExactlyZero_IsFictitious()
    {
        var a = _analyzer.Assess(FlatThenPromo(2.00m, 2.00m), 2.00m, T);

        Assert.Equal(0m, a.Delta);
        Assert.False(a.H);
        Assert.Equal(PromoClass.Fictitious, a.Class);
    }

    [Fact]
    public void Assess_DeltaExactlyFivePercent_IsReal()
    {
        var a = _analyzer.Assess(FlatThenPromo(2.00m, 1.90m), 1.90m, T);

        Assert.Equal(0.05m, a.Delta);
        Assert.Equal(PromoClass.Real, a.Class);
    }

    [Fact]
    public void Assess_DeltaJustBelowFivePercent_IsWeakDiscount()
    {
        var a = _analyzer.Assess(FlatThenPromo(2.00m, 1.91m), 1.91m, T);

        Assert.Equal(0.045m, a.Delta);
        Assert.Equal(PromoClass.WeakDiscount, a.Class);
    }

    [Fact]
    public void Assess_PriceAboveP30_IsFictitious()
    {
        var a = _analyzer.Assess(FlatThenPromo(2.00m, 2.10m), 2.10m, T);

        Assert.Equal(-0.05m, a.Delta);
        Assert.Equal(PromoClass.Fictitious, a.Class);
    }

    [Fact]
    public void Assess_RealDiscountWinsOverH()
    {
        // H is true, but δ ≥ 5% is checked first.
        var history = History(T.AddDays(-38), (31, 2.00m, null), (7, 2.60m, null), (1, 2.60m, 1.80m));

        var a = _analyzer.Assess(history, 1.80m, T);

        Assert.True(a.H);
        Assert.Equal(PromoClass.Real, a.Class);
    }

    [Theory]
    [InlineData(2.20, true, PromoClass.Inflated)]      // raised exactly 10%
    [InlineData(2.19, false, PromoClass.WeakDiscount)] // just below 10%
    public void Assess_RaisedExactlyTenPercent(decimal raised, bool h, PromoClass expected)
    {
        // The raised day is t₀−35: inside [t₀−38, t₀−1] for H, outside the P30 window.
        var history = History(T.AddDays(-38), (3, 2.00m, null), (1, raised, null), (34, 2.00m, null), (1, 2.00m, 1.95m));

        var a = _analyzer.Assess(history, 1.95m, T);

        Assert.Equal(2.00m, a.P30);
        Assert.Equal(h, a.H);
        Assert.Equal(expected, a.Class);
    }

    [Fact]
    public void Assess_RaisedDayBeforeHWindow_DoesNotCount()
    {
        // t₀−39 is outside [t₀−38, t₀−1].
        var history = History(T.AddDays(-39), (1, 2.60m, null), (38, 2.00m, null), (1, 2.00m, 1.95m));

        Assert.False(_analyzer.Assess(history, 1.95m, T).H);
    }

    [Fact]
    public void Assess_TwoMissingDays_IsAssessed()
    {
        var history = History(T.AddDays(-40), (20, 2.00m, null), (2, null, null), (18, 2.00m, null), (1, 2.00m, 1.80m));

        var a = _analyzer.Assess(history, 1.80m, T);

        Assert.Equal(PromoClass.Real, a.Class);
        Assert.Equal(2.00m, a.P30);
    }

    [Fact]
    public void Assess_ThreeMissingDays_IsInsufficientData()
    {
        var history = History(T.AddDays(-40), (20, 2.00m, null), (3, null, null), (17, 2.00m, null), (1, 2.00m, 1.80m));

        var a = _analyzer.Assess(history, 1.80m, T);

        Assert.Equal(PromoClass.InsufficientData, a.Class);
        Assert.Null(a.P30);
        Assert.Null(a.Delta);
        Assert.False(a.H);
        Assert.Equal(T, a.PromoStart);
    }

    [Fact]
    public void Assess_FirstWindowDayMissingWithNothingBefore_IsInsufficientData()
    {
        // History starts on t₀−29: only one missing day, but there is no price to carry into t₀−30.
        var history = History(T.AddDays(-29), (29, 2.00m, null), (1, 2.00m, 1.80m));

        Assert.Equal(PromoClass.InsufficientData, _analyzer.Assess(history, 1.80m, T).Class);
    }

    [Fact]
    public void Assess_FirstWindowDayMissing_CarriesEarlierPrice()
    {
        // t₀−31 is 1,70 €, t₀−30 has no observation and takes 1,70 €, so P30 = 1,70 €.
        // 2,00 € ≥ 1,87 € (110% of P30), so H holds and the promotion is inflated.
        var history = History(T.AddDays(-31), (1, 1.70m, null), (1, null, null), (29, 2.00m, null), (1, 2.00m, 1.80m));

        var a = _analyzer.Assess(history, 1.80m, T);

        Assert.Equal(1.70m, a.P30);
        Assert.True(a.H);
        Assert.Equal(PromoClass.Inflated, a.Class);
    }

    [Fact]
    public void Assess_MissingDayTakesPreviousPrice()
    {
        // The low price 1,50 € is on t₀−10 and t₀−9 has no observation: P30 is 1,50 €, not something higher.
        var history = History(T.AddDays(-40), (30, 2.00m, null), (1, 1.50m, null), (1, null, null), (8, 2.00m, null),
            (1, 2.00m, 1.80m));

        Assert.Equal(1.50m, _analyzer.Assess(history, 1.80m, T).P30);
    }

    [Fact]
    public void Assess_PromotionOnItsFifthDay_UsesDaysBeforeItsStart()
    {
        var history = History(T.AddDays(-44), (40, 2.00m, null), (5, 2.00m, 1.80m));

        var a = _analyzer.Assess(history, 1.80m, T);

        Assert.Equal(T.AddDays(-4), a.PromoStart);
        Assert.Equal(2.00m, a.P30);
        Assert.Equal(0.10m, a.Delta);
        Assert.Equal(PromoClass.Real, a.Class);
    }

    [Fact]
    public void Assess_DayWithoutObservation_DoesNotBreakThePromotion()
    {
        var history = History(T.AddDays(-44), (40, 2.00m, null), (2, 2.00m, 1.80m), (1, null, null), (2, 2.00m, 1.80m));

        Assert.Equal(T.AddDays(-4), _analyzer.Assess(history, 1.80m, T).PromoStart);
    }

    [Fact]
    public void Assess_DayWithoutPromotion_EndsThePreviousPromotion()
    {
        // An earlier promotion (1,50 €) ended on t−6: t₀ = t−4 and the earlier promotion is part of P30.
        // The regular 2,00 € is ≥ 110% of 1,50 €, so H holds.
        var history = History(T.AddDays(-44), (35, 2.00m, null), (4, 2.00m, 1.50m), (1, 2.00m, null), (5, 2.00m, 1.80m));

        var a = _analyzer.Assess(history, 1.80m, T);

        Assert.Equal(T.AddDays(-4), a.PromoStart);
        Assert.Equal(1.50m, a.P30);
        Assert.Equal(PromoClass.Inflated, a.Class);
    }

    [Fact]
    public void Assess_DayTMissingFromHistory_UsesCurrentPrice()
    {
        var history = History(T.AddDays(-40), (40, 2.00m, null));

        var a = _analyzer.Assess(history, 1.80m, T);

        Assert.Equal(T, a.PromoStart);
        Assert.Equal(0.10m, a.Delta);
        Assert.Equal(1.80m, a.Current);
    }

    [Fact]
    public void Assess_DaysAfterT_AreIgnored()
    {
        var history = FlatThenPromo(2.00m, 1.80m);
        history.Add(new DailyPrice(T.AddDays(1), 1.00m, null));

        Assert.Equal(2.00m, _analyzer.Assess(history, 1.80m, T).P30);
    }

    [Fact]
    public void Assess_DeltaIsBoundedFromBelow()
    {
        var history = History(T.AddDays(-40), (40, 0.01m, null), (1, 0.01m, 5.00m));

        Assert.Equal(PromoAnalyzer.MinDelta, _analyzer.Assess(history, 5.00m, T).Delta);
    }

    [Fact]
    public void Assess_ZOfCurrentPrice_IsCalculated()
    {
        // СЦ-4 window: 23 × 2,00 and 7 × 2,60 → MAD = 0, MeanAD = 0,14; z = 0,08 / (1,253314 · 0,14).
        var history = History(T.AddDays(-37), (30, 2.00m, null), (7, 2.60m, null), (1, 2.60m, 2.08m));

        var z = _analyzer.Assess(history, 2.08m, T).Z;

        Assert.NotNull(z);
        Assert.Equal(0.08 / (1.253314 * 0.14), z!.Value, 6);
    }

    [Fact]
    public void Assess_NonPositivePrice_Throws()
        => Assert.Throws<ArgumentOutOfRangeException>(() => _analyzer.Assess(FlatThenPromo(2m, 1m), 0m, T));

    // ---------- DetectAnomalies (FR-24) ----------

    [Fact]
    public void DetectAnomalies_FewerThanTwentyObservations_MarksNothing()
    {
        var history = History(T.AddDays(-19), (19, 2.00m, null), (1, 9.00m, null));

        Assert.Empty(_analyzer.DetectAnomalies(history));
    }

    [Fact]
    public void DetectAnomalies_MissingDaysAreNotObservations()
    {
        // 30 days, but 11 without observation: 19 observations in the window.
        var history = History(T.AddDays(-30), (19, 2.00m, null), (11, null, null), (1, 9.00m, null));

        Assert.Empty(_analyzer.DetectAnomalies(history));
    }

    [Theory]
    [InlineData(2.20, true)]  // MAD = MeanAD = 0: exactly 10% from the median
    [InlineData(2.19, false)]
    [InlineData(1.80, true)]
    public void DetectAnomalies_FlatPrice_UsesTenPercentRule(decimal price, bool jump)
    {
        var history = History(T.AddDays(-30), (30, 2.00m, null), (1, price, null));

        Assert.Equal(jump, _analyzer.DetectAnomalies(history).Contains(T));
    }

    [Theory]
    [InlineData(3.00, true)]  // z = 0,6745 · 0,95 / 0,05 ≈ 12,8
    [InlineData(2.20, false)] // z = 0,6745 · 0,15 / 0,05 ≈ 2,0
    public void DetectAnomalies_RobustZ(decimal price, bool jump)
    {
        // 15 × 2,00 and 15 × 2,10: median 2,05, MAD 0,05.
        var history = new List<DailyPrice>();
        for (var i = 30; i >= 1; i--)
            history.Add(new DailyPrice(T.AddDays(-i), i % 2 == 0 ? 2.00m : 2.10m, null));
        history.Add(new DailyPrice(T, price, null));

        Assert.Equal(jump, _analyzer.DetectAnomalies(history).Contains(T));
    }

    [Theory]
    [InlineData(2.40, true)]  // z = 0,40 / (1,253314 · 0,08333) ≈ 3,83
    [InlineData(2.35, false)] // z ≈ 3,35
    public void DetectAnomalies_MadZero_UsesMeanAd(decimal price, bool jump)
    {
        // 25 × 2,00 and 5 × 2,50: median 2,00, MAD 0, MeanAD 0,0833.
        var history = History(T.AddDays(-30), (25, 2.00m, null), (5, 2.50m, null), (1, price, null));

        Assert.Equal(jump, _analyzer.DetectAnomalies(history).Contains(T));
    }

    [Fact]
    public void DetectAnomalies_UsesPromoPriceAndReturnsDaysInOrder()
    {
        // Two promotional days at 1,00 € after a flat month; both are jumps against the window before them.
        var history = History(T.AddDays(-31), (30, 2.00m, null), (2, 2.00m, 1.00m));
        history.Reverse();

        Assert.Equal([T.AddDays(-1), T], _analyzer.DetectAnomalies(history));
    }
}
