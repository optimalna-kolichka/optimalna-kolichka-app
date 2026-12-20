using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Domain.Promotions;

/// <summary>
/// Builds the price history of a product in a store (FR-25): the observed days, the assessment of the promotion
/// on the last imported day, the periods with a raised price and the unusual jumps (architecture 4.1.4).
/// </summary>
public static class PriceHistoryReport
{
    public const int DefaultDays = 60;
    public const int MinDays = 7;
    public const int MaxDays = 120;

    public static PriceHistory Build(PriceHistorySource source, int days, IPromoAnalyzer analyzer)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(analyzer);
        if (days is < MinDays or > MaxDays)
            throw new ArgumentOutOfRangeException(nameof(days), $"days must be from {MinDays} to {MaxDays}.");

        var daily = ToDailyPrices(source);
        if (source.ImportedDays.Count == 0)
            return Empty(source.IsTestData);

        // The history ends on the last day the chain was imported; the chart shows the last `days` days.
        var end = source.ImportedDays.Max();
        var from = end.AddDays(1 - days);
        var points = daily
            .Where(d => d.Day >= from)
            .Select(d => new PricePoint(d.Day, d.Retail!.Value, d.Promo))
            .ToList();
        var anomalies = analyzer.DetectAnomalies(daily).Where(d => d >= from).ToList();

        // The assessment is for the last imported day, and only when the product is in promotion on it.
        if (daily.Count == 0 || daily[^1].Day != end || daily[^1].Promo is not { } promo)
            return new PriceHistory(points, null, null, null, null, null, [], anomalies, source.IsTestData);

        var a = analyzer.Assess(daily, promo, end);
        if (a.Class == PromoClass.InsufficientData)
            return new PriceHistory(points, a.PromoStart, null, null, null, a.Class.ToString(), [], anomalies, source.IsTestData);

        var inflated = a.Class == PromoClass.Inflated ? InflatedPeriods(daily, a.PromoStart, a.P30!.Value) : [];
        return new PriceHistory(points, a.PromoStart, a.P30, a.Delta, a.H, a.Class.ToString(), inflated, anomalies,
            source.IsTestData);
    }

    /// <summary>
    /// One price per observed day: a day is observed when the chain was imported that day and an interval covers it.
    /// A day covered by no interval (the product was not offered) is a day without observation.
    /// </summary>
    public static List<DailyPrice> ToDailyPrices(PriceHistorySource source)
    {
        var intervals = source.Intervals.OrderBy(i => i.FromDay).ToList();
        var result = new List<DailyPrice>();
        var next = 0;
        PriceIntervalRow? current = null;
        foreach (var day in source.ImportedDays.Distinct().Order())
        {
            while (next < intervals.Count && intervals[next].FromDay <= day)
                current = intervals[next++];
            if (current is not null && (current.ToDay is null || current.ToDay >= day))
                result.Add(new DailyPrice(day, current.Retail, current.Promo));
        }
        return result;
    }

    /// <summary>The days in [t₀−38, t₀−1] with an observed price of at least 110% of P30, joined into ranges of consecutive days.</summary>
    private static List<DayRange> InflatedPeriods(List<DailyPrice> daily, DateOnly promoStart, decimal p30)
    {
        var raised = PromoAnalyzer.RaisedFactor * p30;
        var first = promoStart.AddDays(-PromoAnalyzer.HDays);
        var result = new List<DayRange>();
        foreach (var day in daily.Where(d => d.Day >= first && d.Day < promoStart && d.Effective >= raised).Select(d => d.Day))
        {
            if (result.Count > 0 && result[^1].To.AddDays(1) == day)
                result[^1] = result[^1] with { To = day };
            else
                result.Add(new DayRange(day, day));
        }
        return result;
    }

    private static PriceHistory Empty(bool isTestData) => new([], null, null, null, null, null, [], [], isTestData);
}
