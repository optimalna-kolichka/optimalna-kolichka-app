namespace Basket.Domain.Models;

/// <summary>Стойностите по подразбиране от FR-06 и FR-14 (връщат се от GET /api/settings/defaults).</summary>
public static class OptimizationDefaults
{
    public const double RadiusKm = 5;                         // FR-06
    public const int K = 2;                                   // FR-14
    public const OptimizationMode Mode = OptimizationMode.Car; // FR-14, Режим А
    public const double ConsumptionL100 = 7;                  // FR-14
    public const decimal FuelPriceEur = 1.30m;                // FR-14, преди първото въвеждане от администратора
    public const double MaxTourKm = 3;                        // FR-14, D_max за Режим Б
    public const int MaxCandidates = 30;                      // FR-06
    public const double DetourFactor = 1.3;                   // FR-06, d = 1,3 · Хаверсин
}
