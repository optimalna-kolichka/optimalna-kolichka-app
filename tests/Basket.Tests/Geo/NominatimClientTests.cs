using System.Net;
using Basket.Domain.Models;
using Basket.Infrastructure.ExternalClients;
using Basket.Infrastructure.Geo;

namespace Basket.Tests.Geo;

public class NominatimClientTests
{
    private const string BuildingJson = """
        [{
          "lat": "42.6955", "lon": "23.3285",
          "display_name": "10, бул. Витоша, София",
          "category": "building", "type": "yes", "addresstype": "building",
          "address": { "house_number": "10", "road": "бул. Витоша", "city": "София" },
          "boundingbox": ["42.6950", "42.6960", "23.3280", "23.3290"]
        }]
        """;

    private static (NominatimClient Client, FakeHttpHandler Handler) Create(HttpStatusCode status, string body)
    {
        var handler = new FakeHttpHandler(status, body);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://nominatim.test/") };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OptimalnaKolichka/1.0");
        return (new NominatimClient(http, new NominatimGate(TimeSpan.Zero)), handler);
    }

    [Fact]
    public async Task SearchAsync_ParsesFirstResult()
    {
        var (client, _) = Create(HttpStatusCode.OK, BuildingJson);

        var place = await client.SearchAsync("бул. Витоша 10, София", GeocodeQueue.Priority, CancellationToken.None);

        Assert.NotNull(place);
        Assert.Equal(42.6955, place.Location.Lat, 6);
        Assert.Equal(23.3285, place.Location.Lon, 6);
        Assert.Equal("building", place.Category);
        Assert.Equal("building", place.AddressType);
        Assert.Equal("София", place.Settlement);
        Assert.Equal(new GeoBox(42.6950, 42.6960, 23.3280, 23.3290), place.BoundingBox);
    }

    [Fact]
    public async Task SearchAsync_SendsBulgariaOnlyJsonV2Request()
    {
        var (client, handler) = Create(HttpStatusCode.OK, "[]");

        await client.SearchAsync("Младост 1, София", GeocodeQueue.Background, CancellationToken.None);

        var uri = handler.LastRequest!.RequestUri!.ToString();
        Assert.StartsWith("https://nominatim.test/search?q=", uri);
        Assert.Contains("format=jsonv2", uri);
        Assert.Contains("countrycodes=bg", uri);
        Assert.Contains("limit=1", uri);
        Assert.Contains("addressdetails=1", uri);
        Assert.Contains("OptimalnaKolichka/1.0", handler.LastRequest.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task SearchAsync_ReturnsNull_WhenNothingFound()
    {
        var (client, _) = Create(HttpStatusCode.OK, "[]");

        Assert.Null(await client.SearchAsync("няма такъв адрес", GeocodeQueue.Priority, CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task SearchAsync_Throws_WhenServiceRefuses(HttpStatusCode status)
    {
        var (client, _) = Create(status, "");

        await Assert.ThrowsAsync<GeocodingUnavailableException>(
            () => client.SearchAsync("София", GeocodeQueue.Priority, CancellationToken.None));
    }

    [Fact]
    public void Parse_TakesTownOrVillage_WhenThereIsNoCity()
    {
        using var json = System.Text.Json.JsonDocument.Parse("""
            [{ "lat": "42.1", "lon": "24.7", "display_name": "x", "category": "shop", "type": "supermarket",
               "addresstype": "shop", "address": { "village": "Труд" } }]
            """);

        var place = NominatimClient.Parse(json.RootElement);

        Assert.Equal("Труд", place!.Settlement);
        Assert.Null(place.BoundingBox);
    }

    [Fact]
    public void Parse_TakesStateDistrict_ForPlovdiv_WhereOsmHasNoCity()
    {
        // Истински отговор за „Черешово топче 2, Пловдив“ (Billa 326): градът е само в state_district.
        using var json = System.Text.Json.JsonDocument.Parse("""
            [{ "lat": "42.162", "lon": "24.75", "display_name": "x", "category": "shop", "type": "supermarket",
               "addresstype": "shop", "address": { "shop": "Billa", "house_number": "2", "road": "Черешово топче",
               "suburb": "Филипово", "county": "Район Северен", "state_district": "Пловдив", "state": "Пловдив" } }]
            """);

        Assert.Equal("Пловдив", NominatimClient.Parse(json.RootElement)!.Settlement);
    }

    [Fact]
    public void Parse_PrefersTheVillage_OverTheStateDistrict()
    {
        using var json = System.Text.Json.JsonDocument.Parse("""
            [{ "lat": "42.1", "lon": "24.7", "display_name": "x", "category": "shop", "type": "supermarket",
               "addresstype": "shop", "address": { "village": "Труд", "state_district": "Пловдив" } }]
            """);

        Assert.Equal("Труд", NominatimClient.Parse(json.RootElement)!.Settlement);
    }

    [Fact]
    public async Task SearchAsync_Throws_WhenResponseIsNotJson()
    {
        var (client, _) = Create(HttpStatusCode.OK, "<html>Bad gateway</html>");

        await Assert.ThrowsAsync<GeocodingUnavailableException>(
            () => client.SearchAsync("София", GeocodeQueue.Priority, CancellationToken.None));
    }
}
