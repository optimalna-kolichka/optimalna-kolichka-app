using System.Text.RegularExpressions;
using Basket.Domain.Matching;
using Basket.Domain.Models;

namespace Basket.Tests.Matching;

/// <summary>NFR-04, КП-2: 200-те ръчно проверени двойки от docs/nfr-04-matching.csv.</summary>
public class MatchingPrecisionTests
{
    private static readonly string Folder = AppContext.BaseDirectory;

    [Fact]
    public void At_least_90_percent_of_the_checked_merged_pairs_are_correct()
    {
        var brands = new BrandDictionary(File.ReadLines(Path.Combine(Folder, "StaticData", "brands.txt")));
        var pairs = File.ReadLines(Path.Combine(Folder, "Matching", "nfr-04-matching.csv")).Skip(1)
            .Select(line => Regex.Match(line, "^[0-9]+;\"((?:[^\"]|\"\")*)\";\"((?:[^\"]|\"\")*)\";(да|не|не знам)$"))
            .ToList();
        Assert.Equal(200, pairs.Count);
        Assert.All(pairs, p => Assert.True(p.Success));

        var merged = pairs.Where(p => ProductSimilarity.Compare(
            Product(p.Groups[1].Value, brands), Product(p.Groups[2].Value, brands)) == MatchDecision.Merge).ToList();
        var correct = merged.Count(p => p.Groups[3].Value == "да"); // „не знам“ е грешка

        // № 199 е обединена по баркод, а него го няма в листа. Под 190 листът вече не мери правилото и се прави нов.
        Assert.InRange(merged.Count, 190, 200);
        Assert.True(correct >= 0.90 * merged.Count, $"Верни са {correct} от {merged.Count}.");
    }

    // Двойките са от една група на КЗП, затова категорията е еднаква.
    private static ChainProduct Product(string cell, BrandDictionary brands)
    {
        var name = cell.Replace("\"\"", "\"");
        var quantity = QuantityParser.Parse(name);
        return new(0, 0, "", name, 1, null, brands.Find(name), quantity?.Quantity, quantity?.Unit, null);
    }
}
