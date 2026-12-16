using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

// Външните услуги (т. 4.2.1, т. 4.3). В тестовете се заменят с Moq.
// Методите се добавят заедно с модула, който ползва клиента.

/// <summary>Архивите на КЗП: GET {Kzp:BaseUrl}{yyyy-MM-dd}.zip, таймаут 120 s.</summary>
public interface IKzpOpenDataClient
{
    Task<byte[]> DownloadArchiveAsync(
        DateOnly day,
        CancellationToken ct);
}
/// <summary>OSM Nominatim: до 1 заявка/с, задължителен User-Agent, приоритетна и фонова опашка.</summary>
public interface INominatimClient
{
    /// <summary>
    /// GET search?q=…&amp;format=jsonv2&amp;countrycodes=bg&amp;limit=1&amp;addressdetails=1, таймаут 10 s.
    /// Връща null, ако няма резултат; хвърля GeocodingUnavailableException, ако услугата не отговаря.
    /// </summary>
    Task<NominatimPlace?> SearchAsync(string query, GeocodeQueue queue, CancellationToken ct);
}

/// <summary>OSM Overpass API: само резерва за обекти.</summary>
public interface IOverpassClient
{
    /// <summary>
    /// Обектите (node, way, relation) с shop и brand = <paramref name="brand"/> в правоъгълника на населеното място.
    /// Хвърля GeocodingUnavailableException при 429, 504 и други откази.
    /// </summary>
    Task<IReadOnlyList<GeoPoint>> FindBrandStoresAsync(string brand, GeoBox area, CancellationToken ct);
}
