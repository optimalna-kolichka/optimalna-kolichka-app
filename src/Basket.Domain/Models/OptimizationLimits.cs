namespace Basket.Domain.Models;

/// <summary>Допустимите стойности на параметрите (т. 4.2 от спецификацията, FR-11).</summary>
public static class OptimizationLimits
{
    public const double MinRadiusKm = 0.5;
    public const double MaxRadiusKm = 20;
    public const double MinTourKm = 0.5;     // D_max, през 0,5 км
    public const double MaxTourKm = 10;
    public const double MinConsumptionL100 = 3;
    public const double MaxConsumptionL100 = 20;
    public const int MinK = 1;
    public const int MaxK = 3;
    public const int MaxItems = 20;          // FR-11
}
