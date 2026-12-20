using System.Globalization;
using System.Text.Json;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Geo;

namespace Basket.Infrastructure.ExternalClients;

/// <summary>
/// OSM Nominatim (т. 4.3): само България, User-Agent от Nominatim__UserAgent, таймаут 10 s.
/// Всяка заявка минава през NominatimGate: една наведнъж и 1 s пауза, общо за двете опашки.
/// </summary>
public sealed class NominatimClient(HttpClient http, NominatimGate gate) : INominatimClient
{
    public async Task<NominatimPlace?> SearchAsync(string query, GeocodeQueue queue, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        using var turn = await gate.EnterAsync(queue, ct);

        var url = "search?q=" + Uri.EscapeDataString(query)
                  + "&format=jsonv2&countrycodes=bg&limit=1&addressdetails=1";

        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync(url, ct);
        }
        catch (HttpRequestException e)
        {
            throw new GeocodingUnavailableException("Nominatim не отговаря.", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new GeocodingUnavailableException("Nominatim не отговори за 10 секунди.", e);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new GeocodingUnavailableException($"Nominatim върна HTTP {(int)response.StatusCode}.");

            try
            {
                await using var body = await response.Content.ReadAsStreamAsync(ct);
                using var json = await JsonDocument.ParseAsync(body, cancellationToken: ct);
                return Parse(json.RootElement);
            }
            catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or KeyNotFoundException)
            {
                throw new GeocodingUnavailableException("Nominatim върна неразбираем отговор.", e);
            }
        }
    }

    /// <summary>Чете първия елемент от масива на jsonv2; празен масив означава „няма резултат“.</summary>
    public static NominatimPlace? Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            return null;

        var first = root[0];
        var location = new GeoPoint(Number(first, "lat"), Number(first, "lon"));

        string? settlement = null;
        if (first.TryGetProperty("address", out var address))
        {
            // В Пловдив OSM няма „city“: градът е само в state_district (областта със същото име).
            // Към него се стига, само ако няма град, село или махала.
            foreach (var key in new[] { "city", "town", "village", "hamlet", "state_district" })
            {
                if (address.TryGetProperty(key, out var value) && value.GetString() is { Length: > 0 } name)
                {
                    settlement = name;
                    break;
                }
            }
        }

        GeoBox? box = null;
        if (first.TryGetProperty("boundingbox", out var bb) && bb.ValueKind == JsonValueKind.Array && bb.GetArrayLength() == 4)
        {
            // Редът при Nominatim е [юг, север, запад, изток].
            box = new GeoBox(Number(bb[0]), Number(bb[1]), Number(bb[2]), Number(bb[3]));
        }

        return new NominatimPlace(
            location,
            Text(first, "display_name"),
            Text(first, "category"),
            Text(first, "type"),
            Text(first, "addresstype"),
            settlement,
            box);
    }

    private static string Text(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static double Number(JsonElement e, string name) => Number(e.GetProperty(name));

    // Nominatim връща координатите като низове, например "42.6977".
    private static double Number(JsonElement v)
        => v.ValueKind == JsonValueKind.Number
            ? v.GetDouble()
            : double.Parse(v.GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture);
}
