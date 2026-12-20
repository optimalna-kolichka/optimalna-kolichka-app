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

    // Истински стойности от полето „Търговски обект“ в архива на КЗП за 19.12.2026.
    [Theory]
    [InlineData("123 - Бургас/ул. Транспортна 21", "Транспортна 21")]
    [InlineData("Минимарт, 1104 град София, район Триадица, ул. Нишава № 165, ет. 1", "Нишава 165")]
    [InlineData("ГЛОДЖЕВО - ул. Димитър Благоев", "Димитър Благоев")]
    [InlineData("049 Inmedio Kaufland Надежда София гр. София, УЛ.ХАН КУБРАТ 61", "ХАН КУБРАТ 61")]
    [InlineData("гр. Разград, ж.к. Орел, ул. Юмрукчал 15", "Юмрукчал 15")]
    [InlineData("гр. Кричим, пл. Демокрация №8", "Демокрация 8")]
    [InlineData("обект: ВАРНА адрес: гр. Варна ул. Г. Бенковски  № 53", "Бенковски 53")]
    [InlineData("Кауфланд София-Дружба -  rp.София,ул. Хайделберг 1", "Хайделберг 1")]
    [InlineData("Билла 315 ПЛОВДИВ УЛ. ДИМИТЪР ТАЛЕВ 132А", "ДИМИТЪР ТАЛЕВ 132А")]
    [InlineData("Билла 403 СТАРА ЗАГОРА УЛ. КАП.ПЕТКО ВОЙВОДА NO:20", "КАП.ПЕТКО ВОЙВОДА 20")]
    [InlineData("бул. Витоша 10", "Витоша 10")]
    public void StreetAddress_TakesOnlyTheStreetFromTheKzpObjectName(string objectName, string expected)
        => Assert.Equal(expected, PlaceNames.StreetAddress(objectName));

    [Theory]
    [InlineData("СЛИВНИЦА")]
    [InlineData("Магазин Дупнишка")]
    [InlineData("гр. София, ж.к. Младост 2, между блок 206 и 209")]
    [InlineData("")]
    public void StreetAddress_IsNull_WhenThereIsNoStreet(string objectName)
        => Assert.Null(PlaceNames.StreetAddress(objectName));

    [Theory]
    [InlineData("ул. Нишава 165, гр. София", "Нишава 165, София")]
    [InlineData("бул. Витоша 10, София", "Витоша 10, София")]
    [InlineData("ж.к. Младост 1, София", "Младост 1, София")]
    [InlineData("гр. Разград", "Разград")]
    [InlineData("Пловдив", "Пловдив")]
    public void ForNominatim_DropsTheStreetAndPlacePrefixes(string query, string expected)
        => Assert.Equal(expected, PlaceNames.ForNominatim(query));
}
