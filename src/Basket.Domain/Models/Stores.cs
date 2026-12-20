namespace Basket.Domain.Models;

/// <summary>Stores.GeoStatus (т. 5.1): 0 чака, 1 намерен, 2 ненамерен.</summary>
public enum GeoStatus : short { Pending = 0, Found = 1, NotFound = 2 }

/// <summary>Кандидат-магазин с d ≤ R (FR-06).</summary>
public record CandidateStore(
    int StoreId,
    int ChainId,
    string Chain,
    string Address,
    GeoPoint Location,
    double DistanceKm);

/// <summary>
/// Резултат от IStoreLocator.FindCandidates: до 30 обекта и матрицата d[31][31]
/// (индекс 0 е изходната точка, индекс s + 1 е s-тият кандидат), т. 4.1.2.
/// </summary>
public record CandidateSet(GeoPoint Origin, IReadOnlyList<CandidateStore> Stores, DistanceMatrix Distances);

/// <summary>
/// Обект за геокодиране: адресът е полето „Търговски обект“ от КЗП (FR-05).
/// ChainStoresHere е броят обекти на същата верига в същото населено място.
/// </summary>
public record StoreGeoTask(int StoreId, string ChainName, string KzpObjectName, string Ekatte, int ChainStoresHere = 1);

/// <summary>Ред от административния отчет за обектите (FR-27).</summary>
public record StoreAdminRow(
    int Id,
    string Chain,
    string KzpObjectName,
    string Ekatte,
    GeoStatus GeoStatus,
    double? Lat,
    double? Lon);

/// <summary>Запис от GeocodeCache; Location = null значи, че адресът не е намерен.</summary>
public record CachedAddress(string Query, GeoPoint? Location, DateTimeOffset CreatedAt);
