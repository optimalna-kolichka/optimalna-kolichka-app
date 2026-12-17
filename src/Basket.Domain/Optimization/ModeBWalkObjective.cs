using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Domain.Optimization;

/// <summary>
/// Режим Б, пеша (FR-17, т. 4.1.3): C = Цена при D ≤ D_max. Магазин, до който не може
/// да се стигне и да се върнем в рамките на D_max (2 · d(0, s) > D_max), се маха предварително.
/// </summary>
public sealed class ModeBWalkObjective : IOptimizationObjective
{
    public ModeBWalkObjective(double maxTourKm)
    {
        if (!double.IsFinite(maxTourKm) || maxTourKm < 0)
            throw new ArgumentOutOfRangeException(nameof(maxTourKm));

        MaxTourKm = maxTourKm;
    }

    /// <summary>D_max в км.</summary>
    public double MaxTourKm { get; }

    public OptimizationMode Mode => OptimizationMode.Walk;

    public bool IsStoreAllowed(double distanceFromOriginKm) => 2 * distanceFromOriginKm <= MaxTourKm;

    public bool IsTourAllowed(double tourKm) => tourKm <= MaxTourKm;

    public decimal Cost(decimal basketPrice, double tourKm) => basketPrice;
}
