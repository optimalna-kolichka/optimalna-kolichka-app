using System.Globalization;
using System.Text.Json;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Infrastructure.ExternalClients;

/// <summary>
/// OSM Overpass API, само резерва за обекти (т. 4.3): POST api/interpreter с Overpass QL
/// за node/way/relation с shop и brand в района на населеното място.
/// </summary>
public sealed class OverpassClient(HttpClient http) : IOverpassClient
{
    public async Task<IReadOnlyList<GeoPoint>> FindBrandStoresAsync(string brand, GeoBox area, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brand);

        using var content = new FormUrlEncodedContent([new KeyValuePair<string, string>("data", BuildQuery(brand, area))]);

        HttpResponseMessage response;
        try
        {
            response = await http.PostAsync("api/interpreter", content, ct);
        }
        catch (HttpRequestException e)
        {
            throw new GeocodingUnavailableException("Overpass не отговаря.", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new GeocodingUnavailableException("Overpass не отговори навреме.", e);
        }

        using (response)
        {
            // 429 и 504 са най-честите откази: обектът остава „чака“ до следващия внос.
            if (!response.IsSuccessStatusCode)
                throw new GeocodingUnavailableException($"Overpass върна HTTP {(int)response.StatusCode}.");

            try
            {
                await using var body = await response.Content.ReadAsStreamAsync(ct);
                using var json = await JsonDocument.ParseAsync(body, cancellationToken: ct);
                return Parse(json.RootElement);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                throw new GeocodingUnavailableException("Overpass върна неразбираем отговор.", e);
            }
        }
    }

    public static string BuildQuery(string brand, GeoBox area)
    {
        var escaped = brand.Replace("\\", "\\\\").Replace("\"", "\\\"");
        var bbox = string.Join(",",
            new[] { area.South, area.West, area.North, area.East }
                .Select(x => x.ToString("0.#######", CultureInfo.InvariantCulture)));

        return $"""
            [out:json][timeout:25];
            nwr["shop"]["brand"="{escaped}"]({bbox});
            out center;
            """;
    }

    /// <summary>
    /// Точката е lat/lon за node и center за way и relation. При таймаут или липса на памет Overpass връща
    /// HTTP 200 с поле remark и непълен списък: това е отказ, а не отговор.
    /// </summary>
    public static IReadOnlyList<GeoPoint> Parse(JsonElement root)
    {
        if (root.TryGetProperty("remark", out var remark))
            throw new GeocodingUnavailableException($"Overpass не довърши заявката: {remark.GetString()}");

        if (!root.TryGetProperty("elements", out var elements) || elements.ValueKind != JsonValueKind.Array)
            return [];

        var points = new List<GeoPoint>();
        foreach (var e in elements.EnumerateArray())
        {
            if (e.TryGetProperty("lat", out var lat) && e.TryGetProperty("lon", out var lon))
                points.Add(new GeoPoint(lat.GetDouble(), lon.GetDouble()));
            else if (e.TryGetProperty("center", out var c))
                points.Add(new GeoPoint(c.GetProperty("lat").GetDouble(), c.GetProperty("lon").GetDouble()));
        }

        return points;
    }
}
