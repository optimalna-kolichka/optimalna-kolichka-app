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
