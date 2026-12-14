
using Basket.Infrastructure.Import;

namespace Basket.Tests.Import;

public class ChainResolverTests
{
    private readonly ChainResolver _resolver = new();

    [Fact]
    public void Resolve_ValidFileName_ReturnsChainIdentity()
    {
        var result = _resolver.Resolve(
            "Метро България_121644736.csv");

        Assert.Equal(
            "Метро България_121644736",
            result.Name);

        Assert.Equal("121644736", result.Eik);
    }

    [Fact]
    public void Resolve_LeadingZeroEik_PreservesLeadingZero()
    {
        var result = _resolver.Resolve(
            "КОМЕ СВА_030466961.csv");

        Assert.Equal("030466961", result.Eik);
    }

    [Fact]
    public void Resolve_ComplexChainName_PreservesFullName()
    {
        var result = _resolver.Resolve(
            "ТРИСТА (Премиум 12 ЕООД и Крам Комерс БГ ЕООД)_202133777.csv");

        Assert.Equal(
            "ТРИСТА (Премиум 12 ЕООД и Крам Комерс БГ ЕООД)_202133777",
            result.Name);

        Assert.Equal("202133777", result.Eik);
    }

    [Theory]
    [InlineData("InvalidName.csv")]
    [InlineData("Chain_12345.csv")]
    [InlineData("Chain_12345678.csv")]
    [InlineData("Chain_1234567890.csv")]
    [InlineData("Chain_12A456789.csv")]
    public void Resolve_InvalidFileName_ThrowsInvalidDataException(
        string fileName)
    {
        Assert.Throws<InvalidDataException>(
            () => _resolver.Resolve(fileName));
    }

    [Fact]
    public void Resolve_EmptyFileName_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(
            () => _resolver.Resolve(""));
    }
}
