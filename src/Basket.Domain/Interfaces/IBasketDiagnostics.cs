using Basket.Domain.Models;
using Basket.Domain.Snapshot;

namespace Basket.Domain.Interfaces;

/// <summary>Подробности при невъзможна кошница (FR-20, т. 4.1.3, 5.2.2).</summary>
public interface IBasketDiagnostics
{
    BasketDiagnosis Explain(
        BasketFailure failure,
        BasketQuery query,
        CandidateSet candidates,
        IOptimizationObjective objective,
        PriceSnapshot? snapshot = null);   // снимката (по подразбиране текущата) и StoreLocator чете сам
}
