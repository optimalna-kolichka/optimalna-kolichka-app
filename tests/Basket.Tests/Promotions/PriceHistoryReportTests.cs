using Basket.Domain.Models;
using Basket.Domain.Promotions;

namespace Basket.Tests.Promotions;

/// <summary>Building the price history (FR-25) from intervals and import days, without a database.</summary>
public class PriceHistoryReportTests
{
    private static readonly DateOnly T = new(2026, 12, 18);
    private readonly PromoAnalyzer _analyzer = new();

    private static List<DateOnly> Days(DateOnly from, DateOnly to)
    {
        var result = new List<DateOnly>();
        for (var d = from; d <= to; d = d.AddDays(1))
            result.Add(d);
        return result;
    }

    /// <summary>СЦ-4: 30 days at 2,00 €, 7 days at 2,60 €, on t the promotion 2,08 €.</summary>
    private static PriceHistorySource Sc4(bool isTest = true) => new(isTest,
        [
            new(T.AddDays(-37), T.AddDays(-8), 2.00m, null),
            new(T.AddDays(-7), T.AddDays(-1), 2.60m, null),
            new(T, null, 2.60m, 2.08m),
        ],
        Days(T.AddDays(-37), T));

    [Fact]
    public void ToDailyPrices_DayWithoutImport_IsNotObserved()
    {
        var source = new PriceHistorySource(false, [new(T.AddDays(-3), null, 2m, null)],
            [T.AddDays(-3), T.AddDays(-1), T]);

        Assert.Equal([T.AddDays(-3), T.AddDays(-1), T], PriceHistoryReport.ToDailyPrices(source).Select(d => d.Day));
    }

    [Fact]
    public void ToDailyPrices_DayOutsideAnyInterval_IsNotObserved()
    {
        // The product was not offered on t−2 (between two intervals) and before its first interval.
        var source = new PriceHistorySource(false,
            [new(T.AddDays(-4), T.AddDays(-3), 2m, null), new(T.AddDays(-1), null, 2.5m, 2.2m)],
            Days(T.AddDays(-6), T));

        var daily = PriceHistoryReport.ToDailyPrices(source);

        Assert.Equal([T.AddDays(-4), T.AddDays(-3), T.AddDays(-1), T], daily.Select(d => d.Day));
        Assert.Equal(new DailyPrice(T, 2.5m, 2.2m), daily[^1]);
    }

    [Fact]
    public void Build_Sc4_IsInflatedWithItsRaisedPeriod()
    {
        var h = PriceHistoryReport.Build(Sc4(), 60, _analyzer);

        Assert.Equal(38, h.Points.Count);
        Assert.Equal(new PricePoint(T, 2.60m, 2.08m), h.Points[^1]);
        Assert.Equal(T, h.PromoStart);
        Assert.Equal(2.00m, h.P30);
        Assert.Equal(-0.04m, h.Delta);
        Assert.True(h.H);
        Assert.Equal("Inflated", h.PromoClass);
        Assert.Equal([new DayRange(T.AddDays(-7), T.AddDays(-1))], h.InflatedPeriods);
        Assert.Contains(T.AddDays(-7), h.Anomalies);
        Assert.DoesNotContain(T, h.Anomalies);
        Assert.True(h.IsTestData);
    }

    [Fact]
    public void Build_ShowsOnlyTheLastDaysButAssessesOnTheWholeHistory()
    {
        var h = PriceHistoryReport.Build(Sc4(), 7, _analyzer);

        Assert.Equal(Days(T.AddDays(-6), T), h.Points.Select(p => p.Day));
        Assert.Equal(2.00m, h.P30);
        Assert.All(h.Anomalies, d => Assert.True(d >= T.AddDays(-6)));
    }

    [Fact]
    public void Build_NotInPromotionOnLastDay_HasNoAssessment()
    {
        var source = new PriceHistorySource(false, [new(T.AddDays(-40), null, 2m, null)], Days(T.AddDays(-40), T));

        var h = PriceHistoryReport.Build(source, 60, _analyzer);

        Assert.Equal(41, h.Points.Count);
        Assert.Null(h.PromoStart);
        Assert.Null(h.P30);
        Assert.Null(h.Delta);
        Assert.Null(h.H);
        Assert.Null(h.PromoClass);
        Assert.Empty(h.InflatedPeriods);
        Assert.False(h.IsTestData);
    }

    [Fact]
    public void Build_ProductMissingOnLastImportedDay_HasNoAssessment()
    {
        // The promotion ended with the interval on t−1, but the chain was imported on t.
        var source = new PriceHistorySource(false, [new(T.AddDays(-40), T.AddDays(-1), 2m, 1.5m)], Days(T.AddDays(-40), T));

        var h = PriceHistoryReport.Build(source, 60, _analyzer);

        Assert.Null(h.PromoClass);
        Assert.Equal(T.AddDays(-1), h.Points[^1].Day);
    }

    [Fact]
    public void Build_InsufficientData_HasClassButNoNumbers()
    {
        var source = new PriceHistorySource(false, [new(T.AddDays(-10), T.AddDays(-1), 2m, null), new(T, null, 2m, 1.5m)],
            Days(T.AddDays(-10), T));

        var h = PriceHistoryReport.Build(source, 60, _analyzer);

        Assert.Equal("InsufficientData", h.PromoClass);
        Assert.Equal(T, h.PromoStart);
        Assert.Null(h.P30);
        Assert.Null(h.Delta);
        Assert.Null(h.H);
    }

    [Fact]
    public void Build_RealPromotion_HasNoInflatedPeriods()
    {
        // Raised to 2,60 € for a week, but the promotion 1,50 € is 25% below P30: real, so no periods are shown.
        var source = new PriceHistorySource(false,
            [new(T.AddDays(-37), T.AddDays(-8), 2.00m, null), new(T.AddDays(-7), T.AddDays(-1), 2.60m, null), new(T, null, 2.60m, 1.50m)],
            Days(T.AddDays(-37), T));

        var h = PriceHistoryReport.Build(source, 60, _analyzer);

        Assert.Equal("Real", h.PromoClass);
        Assert.True(h.H);
        Assert.Empty(h.InflatedPeriods);
    }

    [Fact]
    public void Build_InflatedPeriodsAreSplitByLowerDays()
    {
        // Raised on t−20..t−19 and again on t−5..t−4; P30 = 2,00 €, promotion 2,05 €.
        var source = new PriceHistorySource(false,
        [
            new(T.AddDays(-40), T.AddDays(-21), 2.00m, null),
            new(T.AddDays(-20), T.AddDays(-19), 2.40m, null),
            new(T.AddDays(-18), T.AddDays(-6), 2.00m, null),
            new(T.AddDays(-5), T.AddDays(-4), 2.40m, null),
            new(T.AddDays(-3), T.AddDays(-1), 2.00m, null),
            new(T, null, 2.40m, 2.05m),
        ], Days(T.AddDays(-40), T));

        var h = PriceHistoryReport.Build(source, 60, _analyzer);

        Assert.Equal("Inflated", h.PromoClass);
        Assert.Equal([new DayRange(T.AddDays(-20), T.AddDays(-19)), new DayRange(T.AddDays(-5), T.AddDays(-4))], h.InflatedPeriods);
    }

    [Fact]
    public void Build_NoImportedDays_IsEmpty()
    {
        var h = PriceHistoryReport.Build(new PriceHistorySource(true, [], []), 60, _analyzer);

        Assert.Empty(h.Points);
        Assert.Null(h.PromoClass);
        Assert.True(h.IsTestData);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(121)]
    public void Build_DaysOutOfRange_Throws(int days)
        => Assert.Throws<ArgumentOutOfRangeException>(() => PriceHistoryReport.Build(Sc4(), days, _analyzer));
}
