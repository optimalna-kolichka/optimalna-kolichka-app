using Basket.Domain.Matching;

namespace Basket.Tests.Matching;

public class ProductNameTests
{
    [Theory]
    [InlineData("КАФЕ", "кафе")]
    [InlineData("Milka", "милка")]
    [InlineData("Coca Cola", "кока кола")]
    [InlineData("Shiro", "широ")]
    [InlineData("500 g x 2", "500 г х 2")]
    public void ToCyrillic_LowersAndTransliterates(string name, string expected)
        => Assert.Equal(expected, ProductName.ToCyrillic(name));

    [Fact]
    public void Normalize_SortsWords()
        => Assert.Equal(ProductName.Normalize("Прясно мляко Верея"), ProductName.Normalize("Верея мляко прясно"));

    [Fact]
    public void Normalize_RemovesServiceWordsAndPunctuation()
        => Assert.Equal("кифла", ProductName.Normalize("@ПРОМО Кифла, пакет (щанд) бр."));

    [Fact]
    public void Normalize_SameQuantityWrittenDifferently_IsEqual()
        => Assert.Equal(ProductName.Normalize("Олио 1,5л"), ProductName.Normalize("Олио 1.5 л"));

    [Fact]
    public void Brand_LongestPhraseWins()
    {
        var brands = new BrandDictionary(["# коментар", "", "Кока", "Coca Cola"]);

        Assert.Equal("кока кола", brands.Find("Напитка COCA-COLA 2л"));
    }

    [Fact]
    public void Brand_MatchesWholeWordsOnly()
        => Assert.Null(new BrandDictionary(["Ета"]).Find("Бета сирене"));

    [Fact]
    public void Brand_Unknown_IsNull()
        => Assert.Null(new BrandDictionary(["Верея"]).Find("Мляко 1 л"));
}
