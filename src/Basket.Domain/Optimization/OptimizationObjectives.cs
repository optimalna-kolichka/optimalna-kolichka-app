using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Domain.Optimization;

/// <summary>Избира стратегията по режима от заявката (FR-14).</summary>
public static class OptimizationObjectives
{
    public static IOptimizationObjective For(BasketQuery query) => query.Mode switch
    {
        OptimizationMode.Car => new ModeACarObjective(query.ConsumptionL100, query.FuelPriceEur),
        OptimizationMode.Walk => new ModeBWalkObjective(query.MaxTourKm),
        _ => throw new ArgumentOutOfRangeException(nameof(query), query.Mode, "Непознат режим."),
    };
}
