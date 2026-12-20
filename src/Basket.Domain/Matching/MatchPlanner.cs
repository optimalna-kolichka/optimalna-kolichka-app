using Basket.Domain.Models;

namespace Basket.Domain.Matching;

/// <summary>Съпоставяне на новите продукти с общите (FR-09, стъпки 1 до 7 от т. 5.2.3). Чиста функция без база.</summary>
public static class MatchPlanner
{
    /// <param name="products">Всички продукти; нови са тези без CanonicalId и тези с променена категория.</param>
    /// <param name="groupCategories">Категорията на всеки общ продукт.</param>
    public static MatchPlan Plan(
        IReadOnlyList<ChainProduct> products, IReadOnlyList<MatchReview> reviews, BrandDictionary brands,
        IReadOnlyDictionary<int, short> groupCategories)
    {
        var known = reviews.ToDictionary(r => (r.ProductAId, r.ProductBId), r => r.Status);
        var rejected = Partners(reviews, MatchReviewStatus.Rejected);

        var groups = new Dictionary<int, Group>();
        var byGtin = new Dictionary<string, Group>();
        var byCategory = new Dictionary<short, List<Entry>>();

        var changedCategory = WithChangedCategory(products, reviews, groupCategories);
        bool IsNew(ChainProduct p) => p.CanonicalId is null || changedCategory.Contains(p.Id);

        foreach (var p in products.Where(p => !IsNew(p)).OrderBy(p => p.Id))
        {
            if (!groups.TryGetValue(p.CanonicalId!.Value, out var group))
                groups[p.CanonicalId.Value] = group = new Group(p.CanonicalId);
            Place(p, ProductName.Normalize(p.Name), ProductName.DistinctiveWords(p.Name), group);
        }

        var changed = new List<Group>();
        var newReviews = new List<MatchReview>();
        var merged = 0;

        // Вече поставените нови продукти са кандидати за следващите, иначе първият ден не би обединил нищо.
        var newProducts = products.Where(IsNew).OrderBy(p => p.Id).ToList();
        foreach (var product in newProducts)
        {
            var quantity = QuantityParser.Parse(product.Name);
            var a = product with
            {
                Gtin = Gtin.IsValid(product.Code) ? product.Code : null,
                Brand = brands.Find(product.Name),
                Qty = quantity?.Quantity,
                Unit = quantity?.Unit,
            };
            var norm = ProductName.Normalize(a.Name);
            var words = ProductName.DistinctiveWords(a.Name);
            var uncertain = new List<(Entry Candidate, decimal Sim, bool IsQueued)>();

            var group = a.Gtin is not null && byGtin.TryGetValue(a.Gtin, out var sameBarcode)
                ? sameBarcode
                : FindBySimilarity(a, norm, words, uncertain);

            if (group is null)
                group = new Group(null);
            else
                merged++;

            if (group.NewMembers.Count == 0)
                changed.Add(group);
            group.NewMembers.Add(a);
            Place(a, norm, words, group);

            // Само най-близката двойка: с всички опашката е над милион и никой не може да я прегледа.
            var closest = uncertain.Where(u => u.Candidate.Group != group)
                .OrderByDescending(u => u.Sim).ThenBy(u => u.Candidate.Product.Id).FirstOrDefault();
            if (closest is { Candidate: not null, IsQueued: false })
                newReviews.Add(new MatchReview(
                    Math.Min(a.Id, closest.Candidate.Product.Id), Math.Max(a.Id, closest.Candidate.Product.Id),
                    closest.Sim, MatchReviewStatus.Pending));
        }

        return new MatchPlan(
            changed.Select(g => new MatchedGroup(
                g.CanonicalId, g.Members[0].Name, g.Members[0].Category,
                g.Members.Find(m => m.Unit is not null)?.Unit ?? UnitOfMeasure.Pack, g.NewMembers)).ToList(),
            newReviews,
            new MatchRunSummary(newProducts.Count, merged, newReviews.Count, newProducts.Count - merged));

        Group? FindBySimilarity(ChainProduct a, string norm, string[] words, List<(Entry, decimal, bool)> uncertain)
        {
            var matches = new List<(Entry Candidate, decimal Sim, bool IsConfirmed)>();
            var differing = new HashSet<Group>();
            foreach (var b in byCategory.GetValueOrDefault(a.Category, []))
            {
                if ((a.Gtin is not null && b.Product.Gtin is not null) || !b.Group.AcceptsQuantityOf(a))
                    continue;

                // Решението на администратора има предимство пред sim (FR-10).
                var isKnown = known.TryGetValue(
                    (Math.Min(a.Id, b.Product.Id), Math.Max(a.Id, b.Product.Id)), out var status);
                if (isKnown && status == MatchReviewStatus.Confirmed)
                    matches.Add((b, 1, true));
                if (isKnown && status != MatchReviewStatus.Pending)
                    continue;

                var sim = ProductSimilarity.Sim(a, norm, b.Product, b.Norm);
                var wordsDiffer = sim >= ProductSimilarity.MergeThreshold && ProductSimilarity.WordsDiffer(words, b.Words);
                if (wordsDiffer)
                    differing.Add(b.Group);
                if (sim >= ProductSimilarity.MergeThreshold && !wordsDiffer)
                    matches.Add((b, sim, false));
                else if (sim >= ProductSimilarity.ReviewThreshold)
                    uncertain.Add((b, sim, isKnown));
            }

            // Различаващ се член спира целия общ продукт, иначе „манго“ и „малина“ се събират през име без вкус.
            return matches.Where(m => m.IsConfirmed || !differing.Contains(m.Candidate.Group))
                .OrderByDescending(m => m.Sim)
                .Select(m => m.Candidate.Group)
                .FirstOrDefault(g => g.AcceptsBarcodeOf(a) && !g.Members.Exists(m => rejected[a.Id].Contains(m.Id)));
        }

        void Place(ChainProduct p, string norm, string[] words, Group group)
        {
            group.Members.Add(p);
            if (p.Gtin is not null)
                byGtin.TryAdd(p.Gtin, group);
            if (!byCategory.TryGetValue(p.Category, out var entries))
                byCategory[p.Category] = entries = [];
            entries.Add(new Entry(p, norm, words, group));
        }
    }

    /// <summary>
    /// Продуктите, чиято категория вече не е тази на общия им продукт (т. 5.2.3). Остават тези, които еднакъв баркод
    /// (FR-09) или решение на администратор (FR-10) свързва с останал член, и съпоставените към тях.
    /// </summary>
    private static HashSet<int> WithChangedCategory(
        IReadOnlyList<ChainProduct> products, IReadOnlyList<MatchReview> reviews,
        IReadOnlyDictionary<int, short> groupCategories)
    {
        var confirmed = Partners(reviews, MatchReviewStatus.Confirmed);

        var changed = new HashSet<int>();
        foreach (var group in products.Where(p => p.CanonicalId is not null).GroupBy(p => p.CanonicalId!.Value))
        {
            if (!groupCategories.TryGetValue(group.Key, out var category))
                continue;

            var rest = group.ToList();
            HashSet<short> categories = [category];
            HashSet<string> barcodes = [];
            HashSet<int> partners = [];
            while (rest.Find(p => categories.Contains(p.Category) || partners.Contains(p.Id)
                                  || (p.Gtin is not null && barcodes.Contains(p.Gtin))) is { } kept)
            {
                rest.Remove(kept);
                categories.Add(kept.Category);
                partners.UnionWith(confirmed[kept.Id]);
                if (kept.Gtin is not null)
                    barcodes.Add(kept.Gtin);
            }
            changed.UnionWith(rest.Select(p => p.Id));
        }
        return changed;
    }

    /// <summary>За всеки продукт: другите продукти от двойките с това решение.</summary>
    private static ILookup<int, int> Partners(IReadOnlyList<MatchReview> reviews, MatchReviewStatus status)
        => reviews.Where(r => r.Status == status)
            .SelectMany(r => new[] { (Id: r.ProductAId, Other: r.ProductBId), (Id: r.ProductBId, Other: r.ProductAId) })
            .ToLookup(x => x.Id, x => x.Other);

    private sealed record Entry(ChainProduct Product, string Norm, string[] Words, Group Group);

    private sealed class Group(int? canonicalId)
    {
        public int? CanonicalId { get; } = canonicalId;
        public List<ChainProduct> Members { get; } = [];
        public List<ChainProduct> NewMembers { get; } = [];

        public bool AcceptsQuantityOf(ChainProduct a)
            => a.Qty is null || Members.TrueForAll(m => m.Qty is null || ProductSimilarity.QuantitiesMatch(a, m));

        public bool AcceptsBarcodeOf(ChainProduct a)
            => a.Gtin is null || Members.TrueForAll(m => m.Gtin is null || m.Gtin == a.Gtin);
    }
}
