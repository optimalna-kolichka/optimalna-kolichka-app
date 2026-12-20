using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Infrastructure.Geo;

/// <summary>Населеното място по подразбиране за адрес без населено място (Geocode__DefaultCity, Таблица 7).</summary>
public record GeocodeSettings(string DefaultCity);

/// <summary>Намерен адрес: координати и името, което се показва на потребителя.</summary>
public record AddressHit(GeoPoint Location, string DisplayName);

/// <summary>
/// Адресът на потребителя (т. 4.1.2): статичният списък, после GeocodeCache (30 дни),
/// после приоритетната опашка към Nominatim.
/// </summary>
public sealed class AddressResolver(
    GeoDirectory directory,
    IStoreRepository repository,
    INominatimClient nominatim,
    GeocodeSettings settings,
    TimeProvider time)
{
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(30);

    /// <summary>Връща null за ненамерен адрес; хвърля GeocodingUnavailableException, ако Nominatim не отговаря.</summary>
    public async Task<AddressHit?> ResolveAsync(string query, CancellationToken ct)
    {
        var key = PlaceNames.Normalize(query);
        if (key.Length == 0)
            return null;

        if (directory.FindPlace(query, settings.DefaultCity) is { } place)
            return new AddressHit(GeoDirectory.ToPoint(place), place.Name);

        var now = time.GetUtcNow();
        var cached = await repository.GetCachedAddressAsync(key, now - CacheLifetime, ct);
        if (cached is not null)
            return cached.Location is { } location ? new AddressHit(location, query.Trim()) : null;

        var search = directory.HasSettlement(query) ? query.Trim() : $"{query.Trim()}, {settings.DefaultCity}";
        var result = await nominatim.SearchAsync(PlaceNames.ForNominatim(search), GeocodeQueue.Priority, ct);

        // Пазим и „ненамерен“, за да не питаме Nominatim пак за същото в следващите 30 дни.
        await repository.CacheAddressAsync(key, result?.Location, now, ct);

        return result is null ? null : new AddressHit(result.Location, result.DisplayName);
    }
}
