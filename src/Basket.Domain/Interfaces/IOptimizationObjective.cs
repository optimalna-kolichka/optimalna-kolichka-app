using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

/// <summary>Strategy: ModeACarObjective (Режим А), ModeBWalkObjective (Режим Б). FR-16, FR-17, т. 4.1.3.</summary>
public interface IOptimizationObjective
{
    OptimizationMode Mode { get; }

    bool IsStoreAllowed(double distanceFromOriginKm);

    bool IsTourAllowed(double tourKm);

    decimal Cost(decimal basketPrice, double tourKm);
}
