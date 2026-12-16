namespace Basket.Domain.Models;

/// <summary>Количество и мерна единица, извлечени от наименованието (FR-08).</summary>
public record ParsedQuantity(decimal Quantity, UnitOfMeasure Unit);

/// <summary>Продукт на верига (ChainProducts).</summary>
public record ChainProduct(
    int Id,
    int ChainId,
    string Code,
    string Name,
    short Category,
    string? Gtin,
    string? Brand,
    decimal? Qty,
    UnitOfMeasure? Unit,
    int? CanonicalId);

/// <summary>Решение за двойка продукти (FR-09): sim ≥ 0,80 Merge; от 0,60 до 0,80 Review; иначе Distinct.</summary>
public enum MatchDecision : short { Merge = 1, Review = 2, Distinct = 3 }

/// <summary>MatchReviews.Status (т. 5.1).</summary>
public enum MatchReviewStatus : short { Pending = 0, Confirmed = 1, Rejected = 2 }

/// <summary>Обобщение на дневното съпоставяне.</summary>
public record MatchRunSummary(int NewProducts, int Merged, int ToReview, int Distinct);

/// <summary>Резултат от решение на администратора (FR-10). При невъзможно обединяване контролерът връща 409 с причината.</summary>
public record ReviewDecisionResult(bool Applied, MatchReviewStatus Status, string? ConflictReason);

/// <summary>Двойка от опашката или решение на администратора (MatchReviews); ProductAId &lt; ProductBId.</summary>
public record MatchReview(int ProductAId, int ProductBId, decimal Sim, MatchReviewStatus Status);

/// <summary>Ред от опашката за администратора (FR-10), с двата продукта един до друг.</summary>
public record MatchReviewItem(int Id, decimal Sim, string Status, MatchReviewProduct A, MatchReviewProduct B);

public record MatchReviewProduct(int ChainProductId, string Name, string Chain, decimal? Qty, string? Unit);

/// <summary>Общ продукт с новите му членове от едно съпоставяне; CanonicalId е null, когато и той е нов.</summary>
public record MatchedGroup(
    int? CanonicalId,
    string DisplayName,
    short Category,
    UnitOfMeasure Unit,
    IReadOnlyList<ChainProduct> NewMembers);

/// <summary>Какво трябва да се запише след съпоставянето.</summary>
public record MatchPlan(
    IReadOnlyList<MatchedGroup> Groups,
    IReadOnlyList<MatchReview> NewReviews,
    MatchRunSummary Summary);
