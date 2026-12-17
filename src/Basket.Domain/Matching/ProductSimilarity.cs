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
    private const int MinAbbreviation = 4; // при 3 „био“ е съкращение на „биобронхо“
    private const decimal SameWordThreshold = 0.75m; // при 0,70 „телешко“ и „пилешко“ са една дума

    public static MatchDecision Compare(ChainProduct a, ChainProduct b)
    {
        if (a.Gtin is not null && b.Gtin is not null)
            return a.Gtin == b.Gtin ? MatchDecision.Merge : MatchDecision.Distinct;

        if (a.Category != b.Category || (BothQuantitiesKnown(a, b) && !QuantitiesMatch(a, b)))
            return MatchDecision.Distinct;

        return Sim(a, b) switch
        {
            >= MergeThreshold when !WordsDiffer(
                ProductName.DistinctiveWords(a.Name), ProductName.DistinctiveWords(b.Name)) => MatchDecision.Merge,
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

    /// <summary>
    /// И в двете имена има дума или число, което липсва в другото („манго“ и „малина“, 2% и 3,6%). Такава двойка не се
    /// обединява автоматично. Правилото е във FR-09 от версия 1.2 на спецификацията.
    /// </summary>
    internal static bool WordsDiffer(string[] a, string[] b) => HasMissingWord(a, b) && HasMissingWord(b, a);

    private static bool HasMissingWord(string[] from, string[] other)
        => Array.Exists(from, word => !Array.Exists(other, o => IsSameWord(word, o)));

    // Числата се сравняват точно; при думите се допускат съкращение и малка разлика в изписването.
    private static bool IsSameWord(string a, string b)
    {
        if (a == b)
            return true;
        if (char.IsAsciiDigit(a[0]) || char.IsAsciiDigit(b[0]))
            return false;
        return (Math.Min(a.Length, b.Length) >= MinAbbreviation
                && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)))
            || NameSimilarity(a, b) >= SameWordThreshold;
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
