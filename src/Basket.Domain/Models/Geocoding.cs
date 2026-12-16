namespace Basket.Domain.Models;

/// <summary>Опашките към Nominatim с общ интервал 1 s (т. 4.3): приоритетна за адресите на потребителите, фонова за обектите.</summary>
public enum GeocodeQueue : short { Priority = 0, Background = 1 }

/// <summary>Правоъгълник в градуси (boundingbox на Nominatim).</summary>
public record GeoBox(double South, double North, double West, double East);

/// <summary>Първият резултат от Nominatim (format=jsonv2, addressdetails=1).</summary>
/// <param name="Category">Полето category (OSM class): place, building, shop, amenity, highway, boundary…</param>
/// <param name="AddressType">Полето addresstype: house, building, road, suburb, city, village…</param>
/// <param name="Settlement">Населеното място от address: city, town, village или hamlet.</param>
public record NominatimPlace(
    GeoPoint Location,
    string DisplayName,
    string Category,
    string Type,
    string AddressType,
    string? Settlement,
    GeoBox? BoundingBox);

/// <summary>
/// Nominatim или Overpass не отговарят (мрежа, таймаут, HTTP 429 или 5xx).
/// За потребителя това е HTTP 503, а обектът остава „чака“ до следващия внос (т. 4.3).
/// </summary>
public sealed class GeocodingUnavailableException(string message, Exception? inner = null)
    : Exception(message, inner);
