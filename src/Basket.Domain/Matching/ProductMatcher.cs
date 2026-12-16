using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Domain.Matching;

/// <summary>Съпоставяне на продуктите между веригите (FR-08 до FR-10, т. 4.1.4).</summary>
public sealed class ProductMatcher(
    IProductRepository products, IMatchReviewRepository reviews, BrandDictionary brands) : IProductMatcher
{
    public ParsedQuantity? ParseQuantity(string productName) => QuantityParser.Parse(productName);

    public MatchDecision Compare(ChainProduct a, ChainProduct b) => ProductSimilarity.Compare(a, b);

    /// <summary>Нов е всеки продукт без общ номер, затова пропуснат или прекъснат ден се довършва при следващото пускане.</summary>
    public async Task<MatchRunSummary> MatchNewProductsAsync(DateOnly day, CancellationToken ct)
    {
        var plan = MatchPlanner.Plan(await products.GetAllAsync(ct), await reviews.GetAllAsync(ct), brands);

        // Опашката е първа: ако записът на продуктите се провали, те остават нови, а двойките не се повтарят.
        await reviews.AddAsync(plan.NewReviews, ct);
        await products.SaveMatchesAsync(plan.Groups, ct);
        return plan.Summary;
    }

    public Task<ReviewDecisionResult> DecideReviewAsync(int reviewId, bool confirm, string adminId, CancellationToken ct)
        => throw new NotImplementedException("FR-10 идва със следващата част на #10.");
}
