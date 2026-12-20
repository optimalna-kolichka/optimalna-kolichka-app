using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Domain.Promotions;

/// <summary>
/// Promotion check and unusual price jumps (FR-21 to FR-24; architecture 4.1.4, 5.2.4).
/// <see cref="Assess"/> and <see cref="DetectAnomalies"/> are pure functions over the history
/// of one product in one store; only <see cref="AssessDayAsync"/> reads and writes through the repository.
/// </summary>
public class PromoAnalyzer(IPromoRepository? repository = null) : IPromoAnalyzer
{
    /// <summary>Days before t₀ used for P30 (FR-21).</summary>
    public const int P30Days = 30;

    /// <summary>Days before t₀ checked for condition H (FR-22).</summary>
    public const int HDays = 38;

    /// <summary>More missing days than this in [t₀−30, t₀−1] means "insufficient data" (FR-23).</summary>
    public const int MaxMissingDays = 2;

    /// <summary>δ at or above this is a real discount (FR-22).</summary>
    public const decimal RealDiscount = 0.05m;

    /// <summary>A price at or above P30 times this counts for H and for inflated periods (FR-22, FR-25).</summary>
    public const decimal RaisedFactor = 1.10m;

    /// <summary>Lower bound for δ (PromoAssessments.Delta, numeric(6,4)).</summary>
    public const decimal MinDelta = -99.9999m;

    /// <summary>Window and minimum observations for the robust z-index (FR-24).</summary>
    public const int AnomalyWindowDays = 30;
    public const int AnomalyMinObservations = 20;
    public const double AnomalyThreshold = 3.5;

    /// <summary>When MAD and MeanAD are both 0, a jump is a difference of at least 10% from the median.</summary>
    public const decimal FlatJump = 0.10m;

    private const double MadScale = 0.6745;
    private const double MeanAdScale = 1.253314;

    /// <summary>
    /// Assesses the promotion on <paramref name="day"/> (t) with promotional price <paramref name="current"/>.
    /// <paramref name="history"/> holds the days up to t; a missing day or a day with Retail = null
    /// and Promo = null is "no observation". Day t is treated as a promotion day even if it is missing
    /// from the history.
    /// </summary>
    public PromoAssessment Assess(IReadOnlyList<DailyPrice> history, decimal current, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (current <= 0)
            throw new ArgumentOutOfRangeException(nameof(current), "The current price must be positive.");

        var observations = Observations(history, day);
        var observed = observations.Prices;
        var promoStart = FindPromoStart(observations, day);
        var z = ZIndex(observed, day, current, out _);

        // 1. Insufficient data (FR-23).
        var windowStart = promoStart.AddDays(-P30Days);
        var missing = 0;
        for (var d = windowStart; d < promoStart; d = d.AddDays(1))
            if (!observed.ContainsKey(d))
                missing++;

        var carried = PriceOn(observations, windowStart);
        if (missing > MaxMissingDays || carried is null)
            return new PromoAssessment(day, promoStart, current, null, null, false, PromoClass.InsufficientData, z);

        // 2. P30: the lowest effective price in [t₀−30, t₀−1]; a day without observation takes the last observed price.
        var p30 = carried.Value;
        for (var d = windowStart; d < promoStart; d = d.AddDays(1))
        {
            if (observed.TryGetValue(d, out var price))
                carried = price;
            p30 = Math.Min(p30, carried!.Value);
        }

        // 3. δ = 1 − p(t) / P30, rounded as stored and bounded from below.
        var delta = Math.Max(Math.Round(1m - current / p30, 4, MidpointRounding.AwayFromZero), MinDelta);

        // 4. H: an observation in [t₀−38, t₀−1] at least 110% of P30.
        var raised = RaisedFactor * p30;
        var h = observed.Any(o => o.Key >= promoStart.AddDays(-HDays) && o.Key < promoStart && o.Value >= raised);

        // 5. Class (FR-22): the rules are checked in this order.
        var promoClass = delta >= RealDiscount ? PromoClass.Real
            : h ? PromoClass.Inflated
            : delta <= 0 ? PromoClass.Fictitious
            : PromoClass.WeakDiscount;

        return new PromoAssessment(day, promoStart, current, p30, delta, h, promoClass, z);
    }

    /// <summary>
    /// The observed days with an unusual price jump (FR-24). A day is checked against the observations
    /// of the 30 days before it (without the day itself); with fewer than 20 the day is not marked.
    /// </summary>
    public IReadOnlyList<DateOnly> DetectAnomalies(IReadOnlyList<DailyPrice> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        var observed = Observations(history, DateOnly.MaxValue).Prices;
        var result = new List<DateOnly>();
        foreach (var (day, price) in observed)
        {
            ZIndex(observed, day, price, out var jump);
            if (jump)
                result.Add(day);
        }
        return result;
    }

    /// <summary>
    /// Assesses all promotions of <paramref name="day"/> and saves them in PromoAssessments (architecture 4.1.4).
    /// Runs once after each import; the assessments of the day are replaced. Returns the number saved.
    /// </summary>
    public async Task<int> AssessDayAsync(DateOnly day, CancellationToken ct)
    {
        if (repository is null)
            throw new InvalidOperationException("AssessDayAsync needs an IPromoRepository.");

        var candidates = await repository.GetPromoCandidatesAsync(day, ct);
        var assessments = candidates
            .Select(c => new StoredPromoAssessment(c.StoreId, c.ChainProductId,
                Assess(PriceHistoryReport.ToDailyPrices(c.History), c.Promo, day)))
            .ToList();

        await repository.SaveAssessmentsAsync(day, assessments, ct);
        return assessments.Count;
    }

    /// <summary>
    /// The robust z-index of <paramref name="price"/> on <paramref name="day"/> against [day−30, day−1].
    /// Returns null when it is not calculated: fewer than 20 observations, or MAD = MeanAD = 0
    /// (then <paramref name="jump"/> follows the 10% rule).
    /// </summary>
    private static double? ZIndex(SortedDictionary<DateOnly, decimal> observed, DateOnly day, decimal price, out bool jump)
    {
        jump = false;
        var from = day.AddDays(-AnomalyWindowDays);
        var window = observed.Where(o => o.Key >= from && o.Key < day).Select(o => o.Value).ToList();
        if (window.Count < AnomalyMinObservations)
            return null;

        var median = Median(window);
        var deviations = window.Select(p => Math.Abs(p - median)).ToList();
        var mad = Median(deviations);

        double z;
        if (mad > 0)
        {
            z = MadScale * (double)(price - median) / (double)mad;
        }
        else
        {
            var meanAd = deviations.Average();
            if (meanAd == 0)
            {
                jump = Math.Abs(price - median) >= FlatJump * median;
                return null;
            }
            z = (double)(price - median) / (MeanAdScale * (double)meanAd);
        }

        jump = Math.Abs(z) > AnomalyThreshold;
        return z;
    }

    /// <summary>
    /// t₀: the first day of the current run of promotion days that ends on t. A day without observation
    /// does not break the run; an observed day without a promotional price does.
    /// </summary>
    private static DateOnly FindPromoStart(History history, DateOnly day)
    {
        var start = day;
        foreach (var d in history.Prices.Keys.Where(d => d < day).Reverse())
        {
            if (!history.PromoDays.Contains(d))
                break;
            start = d;
        }
        return start;
    }

    /// <summary>The effective price on <paramref name="day"/>, or the last observed one before it; null if there is none.</summary>
    private static decimal? PriceOn(History history, DateOnly day)
    {
        decimal? price = null;
        foreach (var (d, p) in history.Prices)
        {
            if (d > day)
                break;
            price = p;
        }
        return price;
    }

    /// <summary>The observed days up to <paramref name="until"/> (inclusive) with their effective price.</summary>
    private static History Observations(IReadOnlyList<DailyPrice> history, DateOnly until)
    {
        var result = new History(new SortedDictionary<DateOnly, decimal>(), []);
        foreach (var point in history)
        {
            if (point.Day > until || point.Effective is not { } price)
                continue;
            result.Prices[point.Day] = price;
            if (point.Promo is not null)
                result.PromoDays.Add(point.Day);
            else
                result.PromoDays.Remove(point.Day);
        }
        return result;
    }

    /// <summary>The observations of one product in one store: effective price by day and the days in promotion.</summary>
    private sealed record History(SortedDictionary<DateOnly, decimal> Prices, HashSet<DateOnly> PromoDays);

    private static decimal Median(List<decimal> values)
    {
        values.Sort();
        var mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }
}
