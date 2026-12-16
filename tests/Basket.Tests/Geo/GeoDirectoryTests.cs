using Basket.Infrastructure.Geo;

namespace Basket.Tests.Geo;

public class GeoDirectoryTests
{
    private static GeoDirectory Directory() => new(
        new Dictionary<string, string> { ["68134"] = "гр. София", ["56784"] = "гр. Пловдив" },
        [new StaticPlace("София", 42.6977, 23.3219), new StaticPlace("Младост, София", 42.6500, 23.3800)],
        new Dictionary<string, string> { ["131071587"] = "Lidl" });

    [Fact]
    public void SettlementName_ReturnsNameByEkatte()
    {
        Assert.Equal("гр. София", Directory().SettlementName("68134"));
        Assert.Null(Directory().SettlementName("00000"));
    }

    [Fact]
    public void BrandForChain_TakesEikAfterTheLastUnderscore()
    {
        Assert.Equal("Lidl", Directory().BrandForChain("Лидл_България_131071587"));
        Assert.Null(Directory().BrandForChain("Друга_верига_000000000"));
    }

    [Theory]
    [InlineData("софия", "София")]
    [InlineData("ж.к. Младост, гр. София", "Младост, София")]
    [InlineData("Младост", "Младост, София")]   // кварталът без град: с населеното място по подразбиране
    public void FindPlace_MatchesNormalizedNameOrDefaultCity(string query, string expected)
        => Assert.Equal(expected, Directory().FindPlace(query, "София")?.Name);

    [Fact]
    public void FindPlace_ReturnsNull_ForUnknownPlace()
        => Assert.Null(Directory().FindPlace("бул. Витоша 10", "София"));

    [Theory]
    [InlineData("бул. Витоша 10, София", true)]
    [InlineData("ул. Капитан Райчо 5, гр. Пловдив", true)]
    [InlineData("бул. Витоша 10", false)]
    public void HasSettlement_LooksForAKnownSettlementName(string query, bool expected)
        => Assert.Equal(expected, Directory().HasSettlement(query));

    [Fact]
    public void HasSettlement_WithoutLoadedList_ReliesOnTheComma()
    {
        Assert.True(GeoDirectory.Empty.HasSettlement("бул. Витоша 10, София"));
        Assert.False(GeoDirectory.Empty.HasSettlement("бул. Витоша 10"));
    }

    [Fact]
    public void Load_WithMissingFiles_GivesEmptyLists()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        var directory = GeoDirectory.Load(folder);

        Assert.Equal(0, directory.SettlementCount);
        Assert.Null(directory.SettlementName("68134"));
    }
}
