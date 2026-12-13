using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

/// <summary>Количество, съпоставяне и опашката за ръчна проверка (FR-08 до FR-10, т. 4.1.4, 5.2.3).</summary>
public interface IProductMatcher
{
    ParsedQuantity? ParseQuantity(string productName);

    MatchDecision Compare(ChainProduct a, ChainProduct b);   // Merge | Review | Distinct

    Task<MatchRunSummary> MatchNewProductsAsync(DateOnly day, CancellationToken ct);

    Task<ReviewDecisionResult> DecideReviewAsync(int reviewId, bool confirm, string adminId, CancellationToken ct);
}
