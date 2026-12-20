using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Microsoft.Extensions.Logging;

namespace Basket.Infrastructure.Geo;

/// <summary>Резултатът за един обект: Pending значи „опитай пак при следващия внос“.</summary>
public readonly record struct GeoOutcome(GeoStatus Status, GeoPoint? Location)
{
    public static GeoOutcome Pending => new(GeoStatus.Pending, null);
    public static GeoOutcome NotFound => new(GeoStatus.NotFound, null);
    public static GeoOutcome Found(GeoPoint p) => new(GeoStatus.Found, p);
}

/// <summary>
/// Координатите на един обект по FR-05 и т. 4.1.2: Nominatim по адреса и населеното място,
/// после резервно Overpass по марката на веригата, прието само при единствен обект на веригата там
/// (и в данните на КЗП, и в OpenStreetMap).
/// </summary>
public sealed class StoreGeocoder(
    GeoDirectory directory,
    INominatimClient nominatim,
    IOverpassClient overpass,
    ILogger<StoreGeocoder> log)
{
    // Видовете резултати, които са цяло населено място, район или улица, а не адрес, сграда или обект.
    private static readonly HashSet<string> AreaTypes =
    [
        "country", "state", "region", "province", "county", "municipality", "city", "town", "village",
        "hamlet", "suburb", "quarter", "neighbourhood", "city_district", "district", "borough",
        "isolated_dwelling", "locality", "road", "postcode",
    ];

    public async Task<GeoOutcome> LocateAsync(StoreGeoTask store, CancellationToken ct)
    {
        var settlement = directory.SettlementName(store.Ekatte);
        if (settlement is null)
        {
            // Без името от ЕКАТТЕ не може да се провери „същото населено място“; обектът чака.
            log.LogWarning("Няма име по ЕКАТТЕ {Ekatte} за обект {StoreId}.", store.Ekatte, store.StoreId);
            return GeoOutcome.Pending;
        }

        // Онлайн магазин или обект без адрес (например „1“ или уеб адрес) остава без координати (FR-05).
        if (!LooksLikeAddress(store.KzpObjectName))
            return GeoOutcome.NotFound;

        try
        {
            // Адресите на КЗП носят кода и името на обекта („123 - Бургас/ул. Транспортна 21“); търси се само улицата.
            // Без улица с номер Nominatim връща случаен обект по името или по улицата, затова не се пита.
            var street = PlaceNames.StreetAddress(store.KzpObjectName);
            if (HasHouseNumber(street))
            {
                var place = await nominatim.SearchAsync(
                    $"{street}, {PlaceNames.WithoutPrefix(settlement)}", GeocodeQueue.Background, ct);
                if (place is not null && IsAcceptedForStore(place, settlement))
                    return GeoOutcome.Found(place.Location);
            }

            return await FallbackAsync(store, settlement, ct);
        }
        catch (GeocodingUnavailableException e)
        {
            log.LogWarning("Обект {StoreId} остава „чака“: {Reason}", store.StoreId, e.Message);
            return GeoOutcome.Pending;
        }
    }

    /// <summary>Адрес, сграда или обект (не населено място, район или улица) в същото населено място.</summary>
    public static bool IsAcceptedForStore(NominatimPlace place, string settlement)
    {
        if (AreaTypes.Contains(place.AddressType))
            return false;
        if (place.Category is "boundary" or "highway")
            return false;
        if (place.Category == "place" && place.Type != "house")
            return false;

        return place.Settlement is not null
               && PlaceNames.Normalize(place.Settlement) == PlaceNames.Normalize(settlement);
    }

    /// <summary>Има ли улицата номер („Витоша 10“), а не само име („Ботевградско шосе“).</summary>
    public static bool HasHouseNumber(string? street)
        => street is not null && street.Any(char.IsDigit);

    /// <summary>Има ли поне една буква и не е ли уеб адрес.</summary>
    public static bool LooksLikeAddress(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.Any(char.IsLetter))
            return false;

        var t = text.Trim().ToLowerInvariant();
        return !(t.StartsWith("http") || t.StartsWith("www.") || t.Contains(".bg") || t.Contains(".com"));
    }

    private async Task<GeoOutcome> FallbackAsync(StoreGeoTask store, string settlement, CancellationToken ct)
    {
        // Единственият обект на марката в OpenStreetMap е този обект само ако и КЗП има един обект на веригата тук.
        var brand = directory.BrandForChain(store.ChainName);
        if (brand is null || store.ChainStoresHere != 1)
            return GeoOutcome.NotFound;

        // Районът на населеното място е неговият boundingbox от Nominatim.
        var town = await nominatim.SearchAsync(PlaceNames.WithoutPrefix(settlement), GeocodeQueue.Background, ct);
        if (town?.BoundingBox is not { } area
            || town.Settlement is null
            || PlaceNames.Normalize(town.Settlement) != PlaceNames.Normalize(settlement))
            return GeoOutcome.NotFound;

        var stores = await overpass.FindBrandStoresAsync(brand, area, ct);
        return stores.Count == 1 ? GeoOutcome.Found(stores[0]) : GeoOutcome.NotFound;
    }
}
