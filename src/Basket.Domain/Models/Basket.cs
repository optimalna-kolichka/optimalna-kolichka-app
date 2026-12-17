namespace Basket.Domain.Models;

/// <summary>Позиция за оптимизация: конкретен продукт на верига или „всеки еквивалент“ (общ продукт), с количество m_i.</summary>
public record BasketItem(int? ChainProductId, int? CanonicalId, bool AnyEquivalent, decimal Quantity);

/// <summary>
/// Заявка за оптимизация (FR-14). Липсващите стойности се вземат от /api/settings/defaults
/// преди да се построи заявката.
/// </summary>
public record BasketQuery(
    IReadOnlyList<BasketItem> Items,
    GeoPoint Origin,
    double RadiusKm,
    int K,
    OptimizationMode Mode,
    double ConsumptionL100,
    decimal FuelPriceEur,
    double MaxTourKm);

/// <summary>
/// Клетка P[i][s]: какво се купува за позиция i в кандидат s. Cost е цената за нужното количество
/// (ефективна цена за опаковка × брой опаковки); при „всеки еквивалент“ е избраният най-евтин продукт.
/// </summary>
public record PriceCell(
    int ChainProductId,
    decimal PackPrice,
    decimal? UnitPrice,
    decimal Packs,
    decimal Cost,
    PromoClass? PromoClass);

/// <summary>
/// P[i][s] за позиция i и кандидат s. null значи, че позицията липсва в магазина (+∞ в псевдокода от т. 5.2.2).
/// StoreIds[s] е идентификаторът на s-тия кандидат (колоната s), в реда на CandidateSet.Stores.
/// Строи се от PriceSnapshotCache.BuildPriceMatrix.
/// </summary>
public record PriceMatrix(PriceCell?[,] Cells, IReadOnlyList<int> StoreIds, DateOnly PricesDate);

/// <summary>d[a][b] в км (1,3 × Хаверсин). Индекс 0 е изходната точка.</summary>
public record DistanceMatrix(double[,] Km);

/// <summary>BasketOutcome е или BasketResult, или BasketFailure.</summary>
public abstract record BasketOutcome;

/// <summary>Ред „какво откъде“ (FR-19): цена за опаковка, единична цена, брой опаковки, сума. ItemIndex е индексът в BasketQuery.Items (от 0).</summary>
public record BasketLine(
    int ItemIndex,
    int StoreId,
    int ChainProductId,
    decimal PackPrice,
    decimal? UnitPrice,
    decimal Packs,
    decimal Sum,
    PromoClass? PromoClass);

/// <summary>Успешен резултат (FR-19). BestSingleStore и Savings са null, когато нито един магазин сам не покрива списъка.</summary>
public record BasketResult(
    IReadOnlyList<int> StoreIdsInVisitOrder,
    IReadOnlyList<BasketLine> Lines,
    decimal BasketPrice,
    double TourKm,
    decimal FuelCost,
    decimal TotalCost,
    int? BestSingleStoreId,
    decimal? BestSingleStoreCost,
    decimal? Savings,
    DateOnly PricesDate) : BasketOutcome;

/// <summary>Причина за невъзможна кошница (FR-20).</summary>
public enum BasketFailureCode : short
{
    ProductUnavailable = 1,
    StoreLimitExceeded = 2,
    TourLimitExceeded = 3
}

/// <summary>errorCode в отговора 422 (т. 4.2.2).</summary>
public static class BasketFailureCodes
{
    public static string ToErrorCode(this BasketFailureCode code) => code switch
    {
        BasketFailureCode.ProductUnavailable => "PRODUCT_UNAVAILABLE",
        BasketFailureCode.StoreLimitExceeded => "STORE_LIMIT_EXCEEDED",
        BasketFailureCode.TourLimitExceeded => "TOUR_LIMIT_EXCEEDED",
        _ => throw new ArgumentOutOfRangeException(nameof(code)),
    };
}

/// <summary>BasketOptimizer връща само кода; подробностите ги намира IBasketDiagnostics (т. 4.1.3).</summary>
public record BasketFailure(BasketFailureCode Code) : BasketOutcome;

/// <summary>Най-близкият обект, който предлага дадена позиция.</summary>
public record NearestStore(int StoreId, string Chain, string Address, double DistanceKm);

/// <summary>Недостъпна позиция (номерата започват от 1). NotSelected: обектът е в радиус R, но не е сред 30-те кандидата.</summary>
public record UnavailableItem(int ItemIndex, string ProductName, NearestStore? NearestStore, bool NotSelected);

/// <summary>Минимална стойност; OutOfRange е отметката от т. 4.2.2.</summary>
public record MinValue<T>(T Value, bool OutOfRange) where T : struct;

/// <summary>Подробностите при HTTP 422 (т. 4.2.2, т. 5.2.2).</summary>
public record BasketDiagnosis(
    BasketFailureCode Code,
    IReadOnlyList<UnavailableItem> Products,
    MinValue<double>? MinRadiusKm,
    MinValue<double>? MinMaxTourKm,
    MinValue<int>? MinStores,
    bool MoreThanThree);
