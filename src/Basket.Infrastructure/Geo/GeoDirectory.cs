using System.Text.Json;
using Basket.Domain.Models;

namespace Basket.Infrastructure.Geo;

/// <summary>Населено място или квартал от статичния списък, с координати (т. 4.1.2).</summary>
public record StaticPlace(string Name, double Lat, double Lon);

/// <summary>
/// Статичните файлове на геокодирането (StaticData, т. 4.1.2): класификаторът ЕКАТТЕ (код → име),
/// населените места и кварталите на областните градове с координати и марките на веригите в OSM (ЕИК → brand).
/// Липсващ файл означава празен списък.
/// </summary>
public sealed class GeoDirectory
{
    private readonly Dictionary<string, string> _ekatte;
    private readonly Dictionary<string, StaticPlace> _places;
    private readonly Dictionary<string, string> _brands;
    private readonly HashSet<string> _settlements;

    public GeoDirectory(
        IReadOnlyDictionary<string, string> ekatte,
        IEnumerable<StaticPlace> places,
        IReadOnlyDictionary<string, string> brandsByEik)
    {
        _ekatte = new Dictionary<string, string>(ekatte);
        _brands = new Dictionary<string, string>(brandsByEik);
        _places = new Dictionary<string, StaticPlace>();
        foreach (var p in places)
            _places.TryAdd(PlaceNames.Normalize(p.Name), p);

        // Имената на населените места: от ЕКАТТЕ и последната част на имената в статичния списък („Младост, София“ → „софия“).
        _settlements = _ekatte.Values.Select(PlaceNames.Normalize)
            .Concat(_places.Keys.Select(k => k.Split(", ")[^1]))
            .Where(n => n.Length > 0)
            .ToHashSet();
    }

    public static GeoDirectory Empty { get; } = new(
        new Dictionary<string, string>(), [], new Dictionary<string, string>());

    public int SettlementCount => _settlements.Count;

    /// <summary>Зарежда ekatte.json, places.json и osm-brands.json от папката.</summary>
    public static GeoDirectory Load(string folder)
    {
        return new GeoDirectory(
            Read<Dictionary<string, string>>(Path.Combine(folder, "ekatte.json")) ?? [],
            Read<List<StaticPlace>>(Path.Combine(folder, "places.json")) ?? [],
            Read<Dictionary<string, string>>(Path.Combine(folder, "osm-brands.json")) ?? []);

        static T? Read<T>(string path)
            => File.Exists(path)
                ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))
                : default;
    }

    /// <summary>Името на населеното място по кода по ЕКАТТЕ; null за непознат код.</summary>
    public string? SettlementName(string ekatte)
        => _ekatte.TryGetValue(ekatte.Trim(), out var name) ? name : null;

    /// <summary>Марката на веригата в OSM; ЕИК е след последния „_“ в името на файла на КЗП.</summary>
    public string? BrandForChain(string chainName)
    {
        var eik = chainName[(chainName.LastIndexOf('_') + 1)..].Trim();
        return _brands.TryGetValue(eik, out var brand) ? brand : null;
    }

    /// <summary>Търси адреса в статичния списък: както е въведен или с населеното място по подразбиране.</summary>
    public StaticPlace? FindPlace(string query, string defaultCity)
    {
        var key = PlaceNames.Normalize(query);
        if (_places.TryGetValue(key, out var place))
            return place;

        var withCity = PlaceNames.Normalize($"{query}, {defaultCity}");
        return _places.GetValueOrDefault(withCity);
    }

    /// <summary>
    /// Има ли в адреса населено място. Без зареден списък се приема, че има, ако адресът съдържа запетая
    /// (например „бул. Витоша 10, София“).
    /// </summary>
    public bool HasSettlement(string query)
    {
        var parts = PlaceNames.Parts(query).ToList();
        if (_settlements.Count == 0)
            return parts.Count > 1;

        return parts.Any(_settlements.Contains);
    }

    public static GeoPoint ToPoint(StaticPlace p) => new(p.Lat, p.Lon);
}
