using Basket.Domain.Models;

namespace Basket.Domain.Matching;

/// <summary>Сходство и решение за двойка продукти (FR-09, т. 5.2.3).</summary>
public static class ProductSimilarity
{
    public const decimal MergeThreshold = 0.80m;
    public const decimal ReviewThreshold = 0.60m;

    private const decimal NameWeight = 0.60m;
    private const decimal BrandWeight = 0.25m;
    private const decimal QuantityWeight = 0.15m;
    private const decimal QuantityTolerance = 0.10m;

    public static MatchDecision Compare(ChainProduct a, ChainProduct b)
    {
        if (a.Gtin is not null && b.Gtin is not null)
            return a.Gtin == b.Gtin ? MatchDecision.Merge : MatchDecision.Distinct;

        if (a.Category != b.Category || (BothQuantitiesKnown(a, b) && !QuantitiesMatch(a, b)))
            return MatchDecision.Distinct;

        return Sim(a, b) switch
        {
            >= MergeThreshold => MatchDecision.Merge,
            >= ReviewThreshold => MatchDecision.Review,
            _ => MatchDecision.Distinct,
        };
    }

    public static decimal Sim(ChainProduct a, ChainProduct b)
        => Sim(a, ProductName.Normalize(a.Name), b, ProductName.Normalize(b.Name));

    /// <summary>С готови norm, за да не се нормализира едно име за всяка двойка.</summary>
    internal static decimal Sim(ChainProduct a, string normA, ChainProduct b, string normB)
    {
        var sim = NameWeight * NameSimilarity(normA, normB)
                + (QuantitiesMatch(a, b) ? QuantityWeight : 0);

        if (a.Brand is null || b.Brand is null)
            sim /= NameWeight + QuantityWeight;
        else if (a.Brand == b.Brand)
            sim += BrandWeight;

        // Без закръгляне 2/3 в T дава 0,7999… вместо точно 0,80.
        return Math.Round(sim, 10);
    }

    /// <summary>T = 1 − Левенщайн / по-голямата дължина, върху нормализирани наименования.</summary>
    public static decimal NameSimilarity(string a, string b)
    {
        var length = Math.Max(a.Length, b.Length);
        // Две имена само от служебни думи не са доказателство за еднакъв продукт.
        return length == 0 ? 0 : 1 - (decimal)Levenshtein(a, b) / length;
    }

    private static bool BothQuantitiesKnown(ChainProduct a, ChainProduct b) => a.Qty is not null && b.Qty is not null;

    internal static bool QuantitiesMatch(ChainProduct a, ChainProduct b)
        => a.Qty is { } qa && b.Qty is { } qb && a.Unit == b.Unit
           && Math.Abs(qa - qb) <= QuantityTolerance * Math.Max(qa, qb);

    private static int Levenshtein(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var substitution = diagonal + (a[i - 1] == b[j - 1] ? 0 : 1);
                diagonal = row[j];
                row[j] = Math.Min(substitution, Math.Min(row[j], row[j - 1]) + 1);
            }
        }
        return row[b.Length];
    }
}
