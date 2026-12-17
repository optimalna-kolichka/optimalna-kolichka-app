namespace Basket.Domain.Optimization;

/// <summary>Закръгляне на суми до 0,01 € (FR-15, FR-16).</summary>
public static class Money
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
