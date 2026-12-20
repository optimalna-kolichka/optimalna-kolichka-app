
using Basket.Infrastructure.Import;

namespace Basket.Tests.Import;

public class KzpRowValidatorTests
{
    private readonly KzpRowValidator _validator = new();

    private static KzpCsvRow CreateRow(
        string retail = "4.59",
        string promo = "3.34")
    {
        return new KzpCsvRow
        {
            Ekatte = "07702",
            StoreName = "Test Store",
            ProductName = "Test Product",
            ProductCode = "00123",
            Category = "79",
            RetailPrice = retail,
            PromoPrice = promo
        };
    }

    [Fact]
    public void Validate_InvalidEkatte_ReturnsInvalidResult()
    {
        var row = CreateRow();
        row.Ekatte = "7702";

        var result = _validator.Validate(row);

        Assert.False(result.IsValid);
        Assert.Contains("Invalid Ekatte", result.Errors);
    }

    [Fact]
    public void Validate_InvalidCategory_ReturnsInvalidResult()
    {
        var row = CreateRow();
        row.Category = "102";

        var result = _validator.Validate(row);

        Assert.False(result.IsValid);
        Assert.Contains("unknown_category", result.Errors);
    }

    [Fact]
    public void Validate_RetailPrice_RoundsToTwoDecimals()
    {
        var result = _validator.Validate(
            CreateRow(retail: "4.567", promo: "3.334"));

        Assert.True(result.IsValid);
        Assert.Equal(4.57m, result.RetailPrice);
        Assert.Equal(3.33m, result.PromoPrice);
    }

    [Fact]
    public void Validate_ZeroPromo_ReturnsNullPromoPrice()
    {
        var result = _validator.Validate(CreateRow(promo: "0"));

        Assert.True(result.IsValid);
        Assert.Null(result.PromoPrice);
    }

    [Fact]
    public void Validate_ValidRow_ReturnsValidResult()
    {
        var result = _validator.Validate(CreateRow());

        Assert.True(result.IsValid);
        Assert.Equal(4.59m, result.RetailPrice);
        Assert.Equal(3.34m, result.PromoPrice);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_EmptyPromo_ReturnsNullPromoPrice()
    {
        var result = _validator.Validate(CreateRow(promo: ""));

        Assert.True(result.IsValid);
        Assert.Null(result.PromoPrice);
    }

    [Fact]
    public void Validate_PromoHigherThanRetail_ReturnsNullPromoPrice()
    {
        var result = _validator.Validate(
            CreateRow(retail: "4.59", promo: "5.00"));

        Assert.True(result.IsValid);
        Assert.Null(result.PromoPrice);
    }

    [Fact]
    public void Validate_InvalidRetailPrice_ReturnsInvalidResult()
    {
        var result = _validator.Validate(
            CreateRow(retail: "invalid"));

        Assert.False(result.IsValid);
        Assert.Contains("Invalid retail price", result.Errors);
    }

    [Fact]
    public void Validate_MissingProductCode_ReturnsInvalidResult()
    {
        var row = CreateRow();
        row.ProductCode = "";

        var result = _validator.Validate(row);

        Assert.False(result.IsValid);
        Assert.Contains("Missing product code", result.Errors);
    }

    [Fact]
    public void Validate_CommaDecimalSeparator_ParsesRetailPrice()
    {
        var result = _validator.Validate(
            CreateRow(retail: "12,50"));

        Assert.True(result.IsValid);
        Assert.Equal(12.50m, result.RetailPrice);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-1.20")]
    [InlineData("1,2.3")]
    public void Validate_InvalidPromoPrice_MeansNoPromotion(string promo)
    {
        // FR-02 (б): нечислова или отрицателна промоция не е причина за отхвърляне.
        var result = _validator.Validate(
            CreateRow(promo: promo));

        Assert.True(result.IsValid);
        Assert.Null(result.PromoPrice);
        Assert.Empty(result.Errors);
    }
}
