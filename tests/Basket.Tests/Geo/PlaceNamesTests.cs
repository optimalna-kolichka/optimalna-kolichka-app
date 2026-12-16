using Basket.Infrastructure.Geo;

namespace Basket.Tests.Geo;

public class PlaceNamesTests
{
    [Theory]
    [InlineData("гр. София", "софия")]
    [InlineData("  Град   Пловдив ", "пловдив")]
    [InlineData("с.Труд", "труд")]
    [InlineData("ж.к. Младост 1, гр. София", "младост 1, софия")]
    [InlineData("кв. Лозенец,София", "лозенец, софия")]
    [InlineData("бул. Витоша 10, София", "бул. витоша 10, софия")]
    [InlineData("Свети Влас", "свети влас")]
    [InlineData("", "")]
    public void Normalize_RemovesPrefixesCaseAndExtraSpaces(string text, string expected)
        => Assert.Equal(expected, PlaceNames.Normalize(text));
}
