using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

/// <summary>Проверка на промоциите и необичайни скокове (FR-21 до FR-25, т. 4.1.4, 5.2.4).</summary>
public interface IPromoAnalyzer
{
    PromoAssessment Assess(IReadOnlyList<DailyPrice> history, decimal current, DateOnly day);

    IReadOnlyList<DateOnly> DetectAnomalies(IReadOnlyList<DailyPrice> history);

    Task<int> AssessDayAsync(DateOnly day, CancellationToken ct);
}
