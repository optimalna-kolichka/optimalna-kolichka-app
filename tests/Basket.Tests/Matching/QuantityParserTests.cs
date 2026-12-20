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

    [Fact]
    public void Parse_SeveralQuantities_TakesLast()
        => Assert.Equal(new ParsedQuantity(0.4m, UnitOfMeasure.Kg), QuantityParser.Parse("Салам 2 бр 400 г"));

    [Theory]
    [InlineData("Хляб Добруджа")]
    [InlineData("")]
    [InlineData("Крем 5 години")]                              // „г“ е начало на дума
    [InlineData("Филм 100 лв")]
    [InlineData("Чай гинкго")]                                 // „кг“ вътре в дума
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
