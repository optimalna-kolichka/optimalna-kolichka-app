using Basket.Domain.Matching;

namespace Basket.Tests.Matching;

public class GtinTests
{
    [Theory]
    [InlineData("4006381333931")]
    [InlineData("3800000000003")]
    [InlineData("0190000000008")]   // точно преди 020
    [InlineData("0300000000001")]   // точно след 029
    [InlineData("0390000000002")]   // точно преди 040
    [InlineData("0500000000005")]   // точно след 049
    [InlineData("1990000000003")]   // точно преди 200
    [InlineData("3000000000007")]   // точно след 299
    public void IsValid_RealBarcode(string code) => Assert.True(Gtin.IsValid(code));

    [Theory]
    [InlineData("4006381333932")]   // грешна контролна цифра
    [InlineData("0200000000004")]   // вътрешни префикси с вярна контролна цифра
    [InlineData("0290000000005")]
    [InlineData("0400000000008")]
    [InlineData("0490000000009")]
    [InlineData("2000000000008")]
    [InlineData("2990000000002")]
    [InlineData("0000000000000")]   // празен код с вярна контролна сума
    [InlineData("96385074")]        // EAN-8
    [InlineData("40063813339311")]
    [InlineData("400638133393A")]
    [InlineData("")]
    public void IsValid_NotABarcode(string code) => Assert.False(Gtin.IsValid(code));
}
