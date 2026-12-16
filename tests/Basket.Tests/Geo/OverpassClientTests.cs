using System.Net;
using System.Text.Json;
using Basket.Domain.Models;
using Basket.Infrastructure.ExternalClients;

namespace Basket.Tests.Geo;

public class OverpassClientTests
{
    private static readonly GeoBox Area = new(42.60, 42.75, 23.20, 23.45);

    private static (OverpassClient Client, FakeHttpHandler Handler) Create(HttpStatusCode status, string body)
    {
        var handler = new FakeHttpHandler(status, body);
        return (new OverpassClient(new HttpClient(handler) { BaseAddress = new Uri("https://overpass.test/") }), handler);
    }

    [Fact]
    public async Task FindBrandStoresAsync_ReadsNodesAndWayCenters()
    {
        var (client, handler) = Create(HttpStatusCode.OK, """
            { "elements": [
                { "type": "node", "id": 1, "lat": 42.70, "lon": 23.30 },
                { "type": "way", "id": 2, "center": { "lat": 42.71, "lon": 23.31 } }
            ] }
            """);

        var points = await client.FindBrandStoresAsync("Lidl", Area, CancellationToken.None);

        Assert.Equal([new GeoPoint(42.70, 23.30), new GeoPoint(42.71, 23.31)], points);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("https://overpass.test/api/interpreter", handler.LastRequest.RequestUri!.ToString());
    }

    [Fact]
    public void BuildQuery_FiltersByShopBrandAndBox()
    {
        var query = OverpassClient.BuildQuery("Lidl", Area);

        Assert.Contains("[out:json]", query);
        Assert.Contains("nwr[\"shop\"][\"brand\"=\"Lidl\"](42.6,23.2,42.75,23.45);", query);
        Assert.Contains("out center;", query);
    }

    [Fact]
    public void BuildQuery_EscapesQuotesInBrand()
    {
        var query = OverpassClient.BuildQuery("Bro \"X\"", Area);

        Assert.Contains("[\"brand\"=\"Bro \\\"X\\\"\"]", query);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task FindBrandStoresAsync_Throws_WhenServiceRefuses(HttpStatusCode status)
    {
        var (client, _) = Create(status, "");

        await Assert.ThrowsAsync<GeocodingUnavailableException>(
            () => client.FindBrandStoresAsync("Lidl", Area, CancellationToken.None));
    }

    [Fact]
    public void Parse_ReturnsEmpty_WhenNoElements()
    {
        using var json = JsonDocument.Parse("{}");

        Assert.Empty(OverpassClient.Parse(json.RootElement));
    }

    [Fact]
    public async Task FindBrandStoresAsync_Throws_WhenOverpassReportsRuntimeError()
    {
        // Overpass връща 200 с remark при таймаут: обектът трябва да остане „чака“, а не „ненамерен“.
        var (client, _) = Create(HttpStatusCode.OK, """
            { "elements": [ { "type": "node", "id": 1, "lat": 42.70, "lon": 23.30 } ],
              "remark": "runtime error: Query timed out in \"query\" at line 2 after 25 seconds." }
            """);

        await Assert.ThrowsAsync<GeocodingUnavailableException>(
            () => client.FindBrandStoresAsync("Lidl", Area, CancellationToken.None));
    }
}
