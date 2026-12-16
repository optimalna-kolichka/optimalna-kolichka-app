namespace Basket.Domain.Matching;

/// <summary>Речникът на марките от brands.txt: по една на ред, изписванията ѝ са през запетая, „#“ е коментар (т. 5.2.3).</summary>
public sealed class BrandDictionary(IEnumerable<string> lines)
{
    private readonly (string Spelling, string Brand)[] _spellings = lines
        .Where(line => !line.StartsWith('#'))
        .Select(line => line.Split(',').Select(InNameOrder).Where(s => s.Length > 0).ToArray())
        .SelectMany(spellings => spellings.Select(s => (Spelling: s, Brand: spellings[0])))
        .DistinctBy(x => x.Spelling)
        .OrderByDescending(x => x.Spelling.Length)
        .ToArray();

    /// <summary>Марката с най-дългото изписване, което се среща в наименованието като цели думи, или null.</summary>
    public string? Find(string productName)
    {
        // Редът на думите се пази: в подреденото norm марка от две думи може да се разкъса.
        var name = $" {InNameOrder(productName)} ";
        return _spellings.FirstOrDefault(x => name.Contains($" {x.Spelling} ", StringComparison.Ordinal)).Brand;
    }

    private static string InNameOrder(string text) => string.Join(' ', ProductName.Words(text));
}
