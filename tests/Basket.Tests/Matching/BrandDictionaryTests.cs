using Basket.Domain.Matching;

namespace Basket.Tests.Matching;

/// <summary>Файлът brands.txt: по една марка на ред, с изписванията ѝ през запетая (т. 5.2.3).</summary>
public class BrandDictionaryTests
{
    private static readonly BrandDictionary Brands = new(["# коментар", "Лаваца, Lavazza", "Бор Чвор", " "]);

    [Theory]
    [InlineData("КАФЕ LAVAZZA QUALITA ORO 250Г")]
    [InlineData("Лаваца Куалита Оро 250 гр")]
    public void Every_spelling_gives_the_same_brand(string name)
        => Assert.Equal("лаваца", Brands.Find(name));

    [Fact]
    public void Brand_of_two_words_is_found_only_as_a_phrase()
    {
        Assert.Equal("бор чвор", Brands.Find("Бор Чвор кисело мляко 2%"));
        Assert.Null(Brands.Find("Чвор бор"));
    }

    // Файлът се редактира на ръка от всички: едно изписване на два реда разделя марката („Меззек“ и „Mezzek“).
    [Fact]
    public void Shipped_file_has_no_spelling_on_two_lines()
    {
        var spellings = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "StaticData", "brands.txt"))
            .Where(line => !line.StartsWith('#'))
            .SelectMany(line => line.Split(',').Select(s => ProductName.ToCyrillic(s.Trim())).Where(s => s != "").Distinct())
            .ToList();

        Assert.True(spellings.Count > 100);
        Assert.Empty(spellings.GroupBy(s => s).Where(g => g.Count() > 1).Select(g => g.Key));
    }
}
