namespace Basket.Domain.Models;

/// <summary>Клас на промоцията (FR-22, FR-23).</summary>
public enum PromoClass : short
{
    Real = 1,
    Inflated = 2,
    Fictitious = 3,
    WeakDiscount = 4,
    InsufficientData = 5
}

/// <summary>
/// Наблюдение за ден: цена на дребно и цена в промоция. Retail = null значи „няма наблюдение“ (FR-23).
/// Promo != null значи, че денят е в промоция; по поредицата от такива дни се намира t₀ (т. 5.2.4).
/// </summary>
public record DailyPrice(DateOnly Day, decimal? Retail, decimal? Promo)
{
    /// <summary>Ефективната цена: промоционалната, ако има, иначе на дребно.</summary>
    public decimal? Effective => Promo ?? Retail;
}

/// <summary>Оценка на промоцията (PromoAssessments, FR-21 до FR-24). PromoStart е началният ден t₀.</summary>
public record PromoAssessment(
    DateOnly Day,
    DateOnly PromoStart,
    decimal Current,
    decimal? P30,
    decimal? Delta,
    bool H,
    PromoClass Class,
    double? Z);

/// <summary>A price interval of one product in one store (PriceIntervals): the price is valid from FromDay to ToDay.</summary>
public record PriceIntervalRow(DateOnly FromDay, DateOnly? ToDay, decimal Retail, decimal? Promo);

/// <summary>
/// What the price history is built from (FR-25): the intervals of one product in one store and the days its chain
/// was imported (ChainImportDays). A day without an import of the chain is a day without observation (FR-23).
/// </summary>
public record PriceHistorySource(bool IsTestData, IReadOnlyList<PriceIntervalRow> Intervals, IReadOnlyList<DateOnly> ImportedDays);

/// <summary>One observed day in the history: retail price and promotional price, if any.</summary>
public record PricePoint(DateOnly Day, decimal Price, decimal? PromoPrice);

/// <summary>Consecutive days from From to To, both included.</summary>
public record DayRange(DateOnly From, DateOnly To);

/// <summary>
/// The price history of a product in a store (FR-25; GET /api/chain-products/{id}/history).
/// The assessment fields are null when the product is not in promotion on the last imported day.
/// Delta is a fraction (−0,04 = −4%), as in PromoAssessments.
/// </summary>
public record PriceHistory(
    IReadOnlyList<PricePoint> Points,
    DateOnly? PromoStart,
    decimal? P30,
    decimal? Delta,
    bool? H,
    string? PromoClass,
    IReadOnlyList<DayRange> InflatedPeriods,
    IReadOnlyList<DateOnly> Anomalies,
    bool IsTestData);

/// <summary>
/// A product in a store with a promotional price on the assessed day (AssessDayAsync): the promotional price
/// and the history to assess it on. Products of the same chain share the list of import days.
/// </summary>
public record PromoCandidate(int StoreId, int ChainProductId, decimal Promo, PriceHistorySource History);

/// <summary>An assessment to save in PromoAssessments (key StoreId, ChainProductId, Day).</summary>
public record StoredPromoAssessment(int StoreId, int ChainProductId, PromoAssessment Assessment);
