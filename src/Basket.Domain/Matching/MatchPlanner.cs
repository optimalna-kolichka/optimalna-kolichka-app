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
        var newProducts = new List<ChainProduct>();
        var stale = new List<(ChainProduct Fresh, ChainProduct Stored, Group Group)>();
        foreach (var p in products.OrderBy(p => p.Id))
        {
            var fresh = WithAttributes(p, brands);
            if (p.CanonicalId is null || changedCategory.Contains(p.Id))
            {
                newProducts.Add(fresh);
                continue;
            }

            if (!groups.TryGetValue(p.CanonicalId.Value, out var group))
                groups[p.CanonicalId.Value] = group = new Group(p.CanonicalId);
            if (fresh == p)
                Place(p, ProductName.Normalize(p.Name), ProductName.DistinctiveWords(p.Name), group);
            else
                stale.Add((fresh, p, group));
        }

        var changed = new List<Group>();
        var newReviews = new List<MatchReview>();
        var merged = 0;

        // Веригата е сменила името или разпознаването е поправено. Продуктът остава в общия си продукт, ако баркодът и
        // мерната единица са същите и количеството още се побира; иначе се съпоставя наново.
        foreach (var (fresh, stored, group) in stale)
        {
            if (fresh.Gtin == stored.Gtin && (fresh.Unit is null || stored.Unit is null || fresh.Unit == stored.Unit)
                && group.AcceptsQuantityOf(fresh))
            {
                AddNewMember(group, fresh);
                Place(fresh, ProductName.Normalize(fresh.Name), ProductName.DistinctiveWords(fresh.Name), group);
            }
            else
                newProducts.Add(fresh);
        }
        newProducts.Sort((x, y) => x.Id.CompareTo(y.Id));

        // Вече поставените нови продукти са кандидати за следващите, иначе първият ден не би обединил нищо.
        foreach (var a in newProducts)
        {
            var norm = ProductName.Normalize(a.Name);
            var words = ProductName.DistinctiveWords(a.Name);
            var uncertain = new List<(Entry Candidate, decimal Sim, bool IsQueued)>();

            // Отхвърлянето има предимство и пред еднаквия баркод (FR-10).
            var group = a.Gtin is not null && byGtin.TryGetValue(a.Gtin, out var sameBarcode)
                ? (HasRejectedPartner(sameBarcode, a) ? null : sameBarcode)
                : FindBySimilarity(a, norm, words, uncertain);

            if (group is null)
                group = new Group(null);
            else
                merged++;

            AddNewMember(group, a);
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
                // Решението на администратора има предимство пред sim и правилото за 10%; спират го само баркод,
                // мерна единица и отхвърлена двойка (FR-10).
                var isKnown = known.TryGetValue(
                    (Math.Min(a.Id, b.Product.Id), Math.Max(a.Id, b.Product.Id)), out var status);
                if (isKnown && status == MatchReviewStatus.Confirmed && b.Group.AcceptsUnitOf(a))
                    matches.Add((b, 1, true));
                if ((isKnown && status != MatchReviewStatus.Pending)
                    || (a.Gtin is not null && b.Product.Gtin is not null) || !b.Group.AcceptsQuantityOf(a))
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
                .FirstOrDefault(g => g.AcceptsBarcodeOf(a) && !HasRejectedPartner(g, a));
        }

        bool HasRejectedPartner(Group group, ChainProduct a) => group.Members.Exists(m => rejected[a.Id].Contains(m.Id));

        void AddNewMember(Group group, ChainProduct a)
        {
            if (group.NewMembers.Count == 0)
                changed.Add(group);
            group.NewMembers.Add(a);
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

    /// <summary>Баркодът, марката и количеството, които съпоставянето записва, по текущите име и код.</summary>
    private static ChainProduct WithAttributes(ChainProduct p, BrandDictionary brands)
    {
        var quantity = QuantityParser.Parse(p.Name);
        return p with
        {
            Gtin = Gtin.IsValid(p.Code) ? p.Code : null,
            Brand = brands.Find(p.Name),
            Qty = quantity?.Quantity,
            Unit = quantity?.Unit,
        };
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

        public bool AcceptsUnitOf(ChainProduct a)
            => a.Unit is null || Members.TrueForAll(m => m.Unit is null || m.Unit == a.Unit);

        public bool AcceptsBarcodeOf(ChainProduct a)
            => a.Gtin is null || Members.TrueForAll(m => m.Gtin is null || m.Gtin == a.Gtin);
    }
}
