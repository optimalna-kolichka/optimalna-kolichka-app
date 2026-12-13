using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

/// <summary>Точна оптимизация (FR-14 до FR-18, NFR-01, т. 5.2.2).</summary>
public interface IBasketOptimizer
{
    // BasketOutcome е или BasketResult, или BasketFailure
    BasketOutcome Optimize(
        BasketQuery query,
        PriceMatrix prices,
        DistanceMatrix distances,
        IOptimizationObjective objective);
}
