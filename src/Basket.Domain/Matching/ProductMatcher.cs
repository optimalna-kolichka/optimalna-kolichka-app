using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Domain.Matching;

/// <summary>Съпоставяне на продуктите между веригите (FR-08 до FR-10, т. 4.1.4).</summary>
public sealed class ProductMatcher(
    IProductRepository products, IMatchReviewRepository reviews, BrandDictionary brands) : IProductMatcher
{
    public ParsedQuantity? ParseQuantity(string productName) => QuantityParser.Parse(productName);

    public MatchDecision Compare(ChainProduct a, ChainProduct b) => ProductSimilarity.Compare(a, b);

    /// <summary>Нов е всеки продукт без общ номер или с променена категория, затова пропуснат или прекъснат ден се довършва при следващото пускане.</summary>
    public async Task<MatchRunSummary> MatchNewProductsAsync(DateOnly day, CancellationToken ct)
    {
        var plan = MatchPlanner.Plan(
            await products.GetAllAsync(ct), await reviews.GetAllAsync(ct), brands, await products.GetGroupCategoriesAsync(ct));

        // Опашката е първа: ако записът на продуктите се провали, те остават нови, а двойките не се повтарят.
        await reviews.AddAsync(plan.NewReviews, ct);
        await products.SaveMatchesAsync(plan.Groups, ct);
        return plan.Summary;
    }

    /// <exception cref="KeyNotFoundException">Няма такава двойка.</exception>
    public async Task<ReviewDecisionResult> DecideReviewAsync(
        int reviewId, bool confirm, string adminId, CancellationToken ct)
    {
        var review = await reviews.FindAsync(reviewId, ct) ?? throw new KeyNotFoundException();
        if (review.Status != MatchReviewStatus.Pending)
            return Refuse(review.Status, AlreadyDecided);

        var members = await products.GetGroupsOfAsync(review.ProductAId, review.ProductBId, ct);
        var groupA = members.Single(p => p.Id == review.ProductAId).CanonicalId;
        var groupB = members.Single(p => p.Id == review.ProductBId).CanonicalId;
        if (groupA is null || groupB is null)
            return Refuse(review.Status, "Продуктите още не са съпоставени.");

        if (!confirm && groupA == groupB)
            return Refuse(review.Status, "Двата продукта вече са в един общ продукт.");

        (int Keep, int Remove)? merge = null;
        if (confirm && groupA != groupB)
        {
            if (await MergeConflictAsync(members, ct) is { } reason)
                return Refuse(review.Status, reason);
            merge = (Math.Min(groupA.Value, groupB.Value), Math.Max(groupA.Value, groupB.Value)); // остава по-старият
        }

        var status = confirm ? MatchReviewStatus.Confirmed : MatchReviewStatus.Rejected;
        return await reviews.DecideAsync(reviewId, status, adminId, merge, ct)
            ? new ReviewDecisionResult(true, status, null)
            : Refuse(review.Status, AlreadyDecided);
    }

    private const string AlreadyDecided = "За тази двойка вече има решение.";

    private static ReviewDecisionResult Refuse(MatchReviewStatus status, string reason) => new(false, status, reason);

    private async Task<string?> MergeConflictAsync(IReadOnlyList<ChainProduct> members, CancellationToken ct)
    {
        if (members.Where(p => p.Gtin is not null).DistinctBy(p => p.Gtin).Count() > 1)
            return "В общия продукт биха попаднали продукти с различни баркодове.";
        if (members.Where(p => p.Unit is not null).DistinctBy(p => p.Unit).Count() > 1)
            return "В общия продукт биха попаднали продукти с различни мерни единици.";
        if (await reviews.HasRejectedPairAsync(members.Select(p => p.Id).ToList(), ct))
            return "В общия продукт би попаднала отхвърлена двойка.";
        return null;
    }
}
