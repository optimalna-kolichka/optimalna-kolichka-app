namespace Basket.Domain.Matching;

/// <summary>Речникът на марките от brands.txt: по една на ред, „#“ е коментар (т. 5.2.3).</summary>
public sealed class BrandDictionary(IEnumerable<string> lines)
{
    private readonly string[] _brands = lines
        .Where(line => !line.StartsWith('#'))
        .Select(InNameOrder)
        .Where(brand => brand.Length > 0)
        .Distinct()
        .OrderByDescending(brand => brand.Length)
        .ToArray();

    /// <summary>Най-дългата марка, която се среща в наименованието като цели думи, или null.</summary>
    public string? Find(string productName)
    {
        // Редът на думите се пази: в подреденото norm марка от две думи може да се разкъса.
        var name = $" {InNameOrder(productName)} ";
        return _brands.FirstOrDefault(brand => name.Contains($" {brand} ", StringComparison.Ordinal));
    }

    private static string InNameOrder(string text) => string.Join(' ', ProductName.Words(text));
}
