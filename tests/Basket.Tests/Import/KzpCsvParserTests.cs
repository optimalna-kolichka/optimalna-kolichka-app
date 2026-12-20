
using System.Text;
using Basket.Infrastructure.Import;

namespace Basket.Tests.Import;

public class KzpCsvParserTests
{
    private readonly KzpCsvParser _parser = new();
    [Theory]
    [InlineData("7702", "07702")]
    [InlineData("7079", "07079")]
    [InlineData("702", "00702")]
    [InlineData("2676", "02676")]
    [InlineData("7598", "07598")]
    [InlineData("15", "00015")]
    [InlineData("0007702", "07702")]
    [InlineData(" 68134 ", "68134")]
    public void Parse_EkatteWithoutLeadingZeros_NormalizesToFiveDigits(
     string ekatte,
     string expected)
    {
        var csv = $"""
        Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
        {ekatte},Test Store,Test Product,00123,79,1.68,
        """;

        using var stream = CreateStream(csv);

        var result = _parser.Parse(stream);

        Assert.Single(result.Rows);
        Assert.Equal(expected, result.Rows[0].Ekatte);
        Assert.Empty(result.Rejected);
    }
    [Fact]
    public void Parse_RealKzpFormat_ReturnsCorrectRow()
    {
        var csv = """
        Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
        68850,"СИБИЕС МАРКЕТ, гр. Стара Загора, кв. ""Железник"", ул. ""Загорка"" срещу бл. 29",КАШК КУКЕРИ КГ ВАК,2200,11,12.89,
        """;

        using var stream = CreateStream(csv);

        var result = _parser.Parse(stream);

        Assert.Single(result.Rows);
        Assert.Empty(result.Rejected);

        var row = result.Rows[0];

        Assert.Equal("68850", row.Ekatte);
        Assert.Contains("СИБИЕС МАРКЕТ", row.StoreName);
        Assert.Contains("Стара Загора", row.StoreName);
        Assert.Equal("КАШК КУКЕРИ КГ ВАК", row.ProductName);
        Assert.Equal("2200", row.ProductCode);
        Assert.Equal("11", row.Category);
        Assert.Equal("12.89", row.RetailPrice);
        Assert.Equal("", row.PromoPrice);
    }
    [Fact]
    public void Parse_ValidCsv_ReturnsCorrectRow()
    {
        var csv = """
            Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
            07702,"GStroy, бул. Симеон Велики 4",ВЕРО ЕХО БАЛСАМ 400мл,31900060275,79,4.59,3.34
            """;

        using var stream = CreateStream(csv);

        var result = _parser.Parse(stream);
        var rows = result.Rows;

        Assert.Single(rows);
        Assert.Empty(result.Rejected);
        Assert.Equal("07702", rows[0].Ekatte);
        Assert.Equal("GStroy, бул. Симеон Велики 4", rows[0].StoreName);
        Assert.Equal("ВЕРО ЕХО БАЛСАМ 400мл", rows[0].ProductName);
        Assert.Equal("31900060275", rows[0].ProductCode);
        Assert.Equal("79", rows[0].Category);
        Assert.Equal("4.59", rows[0].RetailPrice);
        Assert.Equal("3.34", rows[0].PromoPrice);
    }

    [Fact]
    public void Parse_EmptyPromoPrice_PreservesEmptyValue()
    {
        var csv = """
            Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
            07702,Test Store,Test Product,00123,79,1.68,
            """;

        using var stream = CreateStream(csv);

        var result = _parser.Parse(stream);
        var rows = result.Rows;

        Assert.Single(rows);
        Assert.Empty(result.Rejected);
        Assert.Equal("", rows[0].PromoPrice);
        Assert.Equal("00123", rows[0].ProductCode);
    }

    [Fact]
    public void Parse_WhitespaceBeforeQuotes_ReadsFieldsCorrectly()
    {
        var csv = """
            Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
            07702, "Test Store, Sofia", "Test Product", 00123, 79, 4.45,
            """;

        using var stream = CreateStream(csv);

        var result = _parser.Parse(stream);
        var rows = result.Rows;

        Assert.Single(rows);
        Assert.Empty(result.Rejected);
        Assert.Equal("07702", rows[0].Ekatte);
        Assert.Equal("Test Store, Sofia", rows[0].StoreName);
        Assert.Equal("Test Product", rows[0].ProductName);
        Assert.Equal("00123", rows[0].ProductCode);
        Assert.Equal("4.45", rows[0].RetailPrice);
    }

    [Fact]
    public void Parse_SemicolonSeparatedCsv_ReturnsCorrectRow()
    {
        var csv = """
        Населено място;Търговски обект;Наименование на продукта;Код на продукта;Категория;Цена на дребно;Цена в промоция
        07702;"Test Store, Sofia";Test Product;00123;79;12,50;10,50
        """;

        using var stream = CreateStream(csv);

        var result = _parser.Parse(stream);

        Assert.Single(result.Rows);
        Assert.Empty(result.Rejected);

        Assert.Equal("07702", result.Rows[0].Ekatte);
        Assert.Equal("Test Store, Sofia", result.Rows[0].StoreName);
        Assert.Equal("00123", result.Rows[0].ProductCode);
        Assert.Equal("12,50", result.Rows[0].RetailPrice);
        Assert.Equal("10,50", result.Rows[0].PromoPrice);
    }
    [Fact]
    public void Parse_SixDigitEkatteWithLeadingZero_NormalizesToFiveDigits()
    {
        var csv = """
        Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
        068134,Test Store,Test Product,00123,79,1.68,
        """;

        using var stream = CreateStream(csv);

        var result = _parser.Parse(stream);

        Assert.Single(result.Rows);
        Assert.Equal("68134", result.Rows[0].Ekatte);
        Assert.Empty(result.Rejected);
    }

    [Fact]
    public void Parse_SixDigitEkatteWithoutLeadingZero_RemainsUnchanged()
    {
        var csv = """
        Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
        123456,Test Store,Test Product,00123,79,1.68,
        """;

        using var stream = CreateStream(csv);

        var result = _parser.Parse(stream);

        Assert.Single(result.Rows);
        Assert.Equal("123456", result.Rows[0].Ekatte);
    }
    private static MemoryStream CreateStream(string content)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(content));
    }

    [Fact]
    public void Parse_InvalidColumnCount_RecordsRejection()
    {
        var csv = """
        Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
        07702,Test Store,Test Product,00123,79,1.68,
        07702,Invalid Row,Missing Columns
        """;

        using var stream = CreateStream(csv);

        var result = _parser.Parse(stream);

        Assert.Single(result.Rows);
        Assert.Equal(1, result.Rejected["Incorrect number of columns"]);
    }

    [Fact]
    public void Parse_InvalidHeader_ThrowsInvalidDataException()
    {
        var csv = """
        Wrong,Header,Names,Here,One,Two,Three
        07702,Test Store,Test Product,00123,79,1.68,
        """;

        using var stream = CreateStream(csv);

        Assert.Throws<InvalidDataException>(
            () => _parser.Parse(stream));
    }
}
