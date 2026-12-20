using Basket.Domain.Matching;
using Basket.Domain.Models;

namespace Basket.Tests.Matching;

public class QuantityParserTests
{
    [Theory]
    [InlineData("Захар 500 г", 0.5, UnitOfMeasure.Kg)]
    [InlineData("Брашно тип 500 1 кг", 1, UnitOfMeasure.Kg)]
    [InlineData("КАФЕ 250ГР", 0.25, UnitOfMeasure.Kg)]
    [InlineData("Олио 1,5 л", 1.5, UnitOfMeasure.L)]
    [InlineData("Вода 0.5л.", 0.5, UnitOfMeasure.L)]
    [InlineData("Сок 330 мл", 0.33, UnitOfMeasure.L)]
    [InlineData("Яйца 10 бр", 10, UnitOfMeasure.Pc)]
    public void Parse_SingleQuantity_InBaseUnit(string name, double quantity, UnitOfMeasure unit)
        => Assert.Equal(new ParsedQuantity((decimal)quantity, unit), QuantityParser.Parse(name));

    [Theory]
    [InlineData("Бира 6 x 0,5 л", 3, UnitOfMeasure.L)]       // латинско x
    [InlineData("Бира 6 х 0,5 л", 3, UnitOfMeasure.L)]       // кирилско х
    [InlineData("Кифла 8брх60гр", 0.48, UnitOfMeasure.Kg)]
    [InlineData("Кифла 8брx60гр", 0.48, UnitOfMeasure.Kg)]
    [InlineData("Мляко 6 бр. x 1 л", 6, UnitOfMeasure.L)]
    public void Parse_Pack_MultipliesCount(string name, double quantity, UnitOfMeasure unit)
        => Assert.Equal(new ParsedQuantity((decimal)quantity, unit), QuantityParser.Parse(name));

    [Theory]
    [InlineData("Nescafe 200g", 0.2, UnitOfMeasure.Kg)]
    [InlineData("Rice 1 KG", 1, UnitOfMeasure.Kg)]
    [InlineData("Cola 500 ml", 0.5, UnitOfMeasure.L)]
    [InlineData("Cola 2L", 2, UnitOfMeasure.L)]
    public void Parse_LatinUnits(string name, double quantity, UnitOfMeasure unit)
        => Assert.Equal(new ParsedQuantity((decimal)quantity, unit), QuantityParser.Parse(name));

    // Стоките на тегло идват като „БАНАНИ КГ“: цената е за 1 кг.
    [Theory]
    [InlineData("БАНАНИ КГ")]
    [InlineData("Банани кг.")]
    [InlineData("БАНАНИ/КГ")]
    [InlineData("Лимони на кг")]
    [InlineData("КРЕНВИРШИ БОНИ/ КГ/")]
    [InlineData("МАСЛИНИ ЧЕРНИ 240-280/КГ СТЕФАНИКА")]
    [InlineData("Bananas kg")]
    public void Parse_UnitWithoutNumber_IsOneKilogram(string name)
        => Assert.Equal(new ParsedQuantity(1m, UnitOfMeasure.Kg), QuantityParser.Parse(name));

    [Fact]
    public void Parse_UnitWithoutNumber_NumberWins()
        => Assert.Equal(new ParsedQuantity(0.4m, UnitOfMeasure.Kg), QuantityParser.Parse("Сирене кг 400 г"));

    [Theory]
    [InlineData("АКВАФРЕШ ПАСТА 50МЛ ДЕТСКА 3-8Г", 0.05, UnitOfMeasure.L)]
    [InlineData("Colgate Total паста зъби 7-12 г. 50 мл", 0.05, UnitOfMeasure.L)]
    [InlineData("МЛЯКО ФРИЗО 3 1-3Г 400ГР", 0.4, UnitOfMeasure.Kg)]
    [InlineData("Спагети Barilla №3 - 500 г", 0.5, UnitOfMeasure.Kg)]      // не е възраст: 500 > 12
    public void Parse_AgeRange_IsNotQuantity(string name, double quantity, UnitOfMeasure unit)
        => Assert.Equal(new ParsedQuantity((decimal)quantity, unit), QuantityParser.Parse(name));

    [Theory]
    [InlineData("ЕЛМЕКС ПАСТА 50МЛ ЗА ДЕЦА ДО 6Г", 0.05, UnitOfMeasure.L)]
    [InlineData("ПЗ КОЛГЕЙТ ЗА ДЕЦА ОТ 6 ДО 9Г 50МЛ", 0.05, UnitOfMeasure.L)]
    public void Parse_AgeUpTo_IsNotQuantity(string name, double quantity, UnitOfMeasure unit)
        => Assert.Equal(new ParsedQuantity((decimal)quantity, unit), QuantityParser.Parse(name));

    // Цената е за една бутилка: „х6бр“ е броят в кашона.
    [Theory]
    [InlineData("ВИНО Ч МЕЗЕК МЕРЛО 0.75л х6бр", 0.75, UnitOfMeasure.L)]
    [InlineData("СОЛ ПЕРЛА 1кг х10бр", 1, UnitOfMeasure.Kg)]
    [InlineData("ОЛИО КАРИНА 1л Х12бр", 1, UnitOfMeasure.L)]
    [InlineData("ЗАХАР 1кг ПАКЕТ х10бр", 1, UnitOfMeasure.Kg)]
    public void Parse_CaseCountAfterVolume_IsIgnored(string name, double quantity, UnitOfMeasure unit)
        => Assert.Equal(new ParsedQuantity((decimal)quantity, unit), QuantityParser.Parse(name));

    [Fact]
    public void Parse_CountWithoutVolume_IsPieces()
        => Assert.Equal(new ParsedQuantity(10m, UnitOfMeasure.Pc), QuantityParser.Parse("САЛФЕТКИ х10бр"));

    [Fact]
    public void Parse_AgeRangeOnly_IsNull()
        => Assert.Null(QuantityParser.Parse("ЧЗ КОЛГЕЙТ ЗА ДЕЦА 3-5Г"));

    // Калибър на маслини или риба („201-260кг“) не е тегло на опаковка: стоката е на кг.
    [Theory]
    [InlineData("Черни маслини Услу,201-260кг")]
    [InlineData("Маслини Каламата 201/260,13кг")]
    [InlineData("РИБА СКУМРИЯ 400/600 КГ ЗАМР.")]
    public void Parse_ImplausibleWeight_IsOneKilogram(string name)
        => Assert.Equal(new ParsedQuantity(1m, UnitOfMeasure.Kg), QuantityParser.Parse(name));

    // Веригите пишат килограми и литри с „гр“ и „мл“: „0.400ГР“, „0,75 МЛ“.
    [Theory]
    [InlineData("КРАВЕ СИРЕНЕ РАЛИЦА 0.400ГР ВАК", 0.4, UnitOfMeasure.Kg)]
    [InlineData("ВИНО ШЕВАЛ МЕРЛО 0,75 МЛ", 0.75, UnitOfMeasure.L)]
    [InlineData("~0,500Г СВ.ФИЛЕ", 0.5, UnitOfMeasure.Kg)]
    [InlineData("ВИНО EXCENTRIC МАВРУД 075Л", 0.75, UnitOfMeasure.L)]        // пропусната запетая
    [InlineData("ПОМОРИЙСКА СПЕЦ. РАКИЯ 0700МЛ", 0.7, UnitOfMeasure.L)]
    [InlineData("Бира Каменица 2.200мл.", 2.2, UnitOfMeasure.L)]              // точка за хиляди
    [InlineData("Мериленд боб 1.060гр. бял", 1.06, UnitOfMeasure.Kg)]
    [InlineData("Подправка 1,5 г", 0.0015, UnitOfMeasure.Kg)]                 // един знак след запетаята: грамове
    public void Parse_BelowOneGramOrMillilitre_IsKilogramOrLitre(string name, double quantity, UnitOfMeasure unit)
        => Assert.Equal(new ParsedQuantity((decimal)quantity, unit), QuantityParser.Parse(name));

    [Theory]
    [InlineData("ЧАЙ БИОСЕТ-МЕНТА 20*2Г", 0.04, UnitOfMeasure.Kg)]
    [InlineData("САПУН ТЕО БЯЛ 5*70 Г**", 0.35, UnitOfMeasure.Kg)]
    [InlineData("МАСЛИНИ ЧЕРНИ 231-260  *2КГ.**", 2, UnitOfMeasure.Kg)]   // „*“ след интервал е знак, не пакет
    public void Parse_PackWithStar(string name, double quantity, UnitOfMeasure unit)
        => Assert.Equal(new ParsedQuantity((decimal)quantity, unit), QuantityParser.Parse(name));

    [Fact]
    public void Parse_SeveralQuantities_TakesLast()
        => Assert.Equal(new ParsedQuantity(0.4m, UnitOfMeasure.Kg), QuantityParser.Parse("Салам 2 бр 400 г"));

    [Theory]
    [InlineData("Хляб Добруджа")]
    [InlineData("")]
    [InlineData("Крем 5 години")]                              // „г“ е начало на дума
    [InlineData("Филм 100 лв")]
    [InlineData("Чай гинкго")]
    [InlineData("РАКИЯ МАНАСТИРСКА СПЕЦИАЛНА ОТЛЕЖАЛА 6Г")]           // 6 години                                 // „кг“ вътре в дума
    [InlineData("Захар 0 г")]                                  // количество 0 би дало деление на нула
    [InlineData("Захар 99999999999999999999999999999999 г")]   // не се побира в decimal
    public void Parse_NoUsableQuantity_IsNull(string name)
        => Assert.Null(QuantityParser.Parse(name));

    [Fact]
    public void UnitPrice_IsPriceOverQuantity()
        => Assert.Equal(4m, QuantityParser.UnitPrice(2m, new ParsedQuantity(0.5m, UnitOfMeasure.Kg)));

    [Fact]
    public void UnitPrice_UnknownQuantity_IsNull()
        => Assert.Null(QuantityParser.UnitPrice(2m, null));
}
