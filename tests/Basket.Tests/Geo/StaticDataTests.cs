using System.Text.Json;
using Basket.Infrastructure.Geo;

namespace Basket.Tests.Geo;

/// <summary>
/// Истинските статични файлове (StaticData), които се публикуват с приложението: без тях обектите
/// остават без координати (FR-05), затова тестът пада, ако файл липсва или е празен.
/// </summary>
public class StaticDataTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "StaticData");
    private static readonly GeoDirectory Directory = GeoDirectory.Load(Folder);

    [Theory]
    [InlineData("68134", "гр. София")]
    [InlineData("56784", "гр. Пловдив")]
    [InlineData("10135", "гр. Варна")]
    [InlineData("07079", "гр. Бургас")]
    public void Ekatte_HasTheSettlementNames(string code, string name)
        => Assert.Equal(name, Directory.SettlementName(code));

    [Fact]
    public void Ekatte_CoversTheWholeCountry_WithFiveDigitCodes()
    {
        var ekatte = Read<Dictionary<string, string>>("ekatte.json");

        Assert.True(ekatte.Count >= 5000, $"само {ekatte.Count} населени места");
        Assert.All(ekatte, e => Assert.Matches(@"^\d{5}$", e.Key));
        Assert.All(ekatte, e => Assert.Matches(@"^(гр|с)\. \S", e.Value));
    }

    [Theory]
    [InlineData("Лидл България_131071587", "Lidl")]
    [InlineData("Кауфланд България_131129282", "Kaufland")]
    [InlineData("Билла (Билла България ЕООД)_130007884", "Billa")]
    [InlineData("T Market (Максима България ЕООД)_131324923", "Т-Маркет")]
    [InlineData("ФАНТАСТИКО (ФАНТАСТИКО ГРУП ООД)_206255903", "Фантастико")]
    public void OsmBrands_HasTheBigChains(string chainName, string brand)
        => Assert.Equal(brand, Directory.BrandForChain(chainName));

    [Theory]
    [InlineData("София", "София")]
    [InlineData("Банско", "София")]
    [InlineData("Младост 1", "София")]
    [InlineData("ж.к. Тракия", "Пловдив")]
    [InlineData("Чайка", "Варна")]
    public void Places_FindsSettlementsAndQuartersOfRegionalCities(string query, string defaultCity)
        => Assert.NotNull(Directory.FindPlace(query, defaultCity));

    [Fact]
    public void Places_AreAllInsideBulgaria()
    {
        var places = Read<List<StaticPlace>>("places.json");

        Assert.True(places.Count >= 4000, $"само {places.Count} места");
        Assert.All(places, p =>
        {
            Assert.InRange(p.Lat, 41.2, 44.3);
            Assert.InRange(p.Lon, 22.3, 28.7);
        });
    }

    private static T Read<T>(string file)
        => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Folder, file)),
               new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
}
