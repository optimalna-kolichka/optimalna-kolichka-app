using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Domain.Optimization;

/// <summary>
/// Режим А, кола (FR-16, т. 4.1.3): C = Цена + round(c_km · D, 0,01), c_km = разход · цена на горивото / 100.
/// Допуска всички магазини и обиколки.
/// </summary>
public sealed class ModeACarObjective : IOptimizationObjective
{
    public ModeACarObjective(double consumptionL100, decimal fuelPriceEur)
    {
        if (!double.IsFinite(consumptionL100) || consumptionL100 < 0)
            throw new ArgumentOutOfRangeException(nameof(consumptionL100));
        if (fuelPriceEur < 0)
            throw new ArgumentOutOfRangeException(nameof(fuelPriceEur));

        CostPerKm = (decimal)consumptionL100 * fuelPriceEur / 100m;
    }

    /// <summary>c_km в € за км.</summary>
    public decimal CostPerKm { get; }

    public OptimizationMode Mode => OptimizationMode.Car;

    public bool IsStoreAllowed(double distanceFromOriginKm) => true;

    public bool IsTourAllowed(double tourKm) => true;

    public decimal Cost(decimal basketPrice, double tourKm) => basketPrice + FuelCost(tourKm);

    /// <summary>Разходът за гориво, закръглен до 0,01 €.</summary>
    public decimal FuelCost(double tourKm) => Money.Round(CostPerKm * (decimal)tourKm);
}
