using Basket.Api.Controllers;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Geo;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Basket.Tests.Api;

public class GeoEndpointsTests
{
    private static readonly GeoPoint Center = new(42.6977, 23.3219);

    private readonly Mock<IStoreRepository> _repository = new();
    private readonly Mock<INominatimClient> _nominatim = new();

    private AddressResolver Resolver() => new(
        GeoDirectory.Empty, _repository.Object, _nominatim.Object, new GeocodeSettings("София"), TimeProvider.System);

    private static string? ErrorCode(IActionResult result)
        => ((result as ObjectResult)?.Value as ProblemDetails)?.Extensions["errorCode"] as string;

    private static int? Status(IActionResult result) => (result as ObjectResult)?.StatusCode;

    [Fact]
    public async Task Geocode_ReturnsCoordinatesAndDisplayName()
    {
        _nominatim.Setup(n => n.SearchAsync("бул. Витоша 10, София", GeocodeQueue.Priority, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new NominatimPlace(Center, "бул. Витоша 10, София", "building", "yes", "building", "София", null));

        var result = await new GeoController().Geocode("бул. Витоша 10, София", Resolver(), CancellationToken.None);

        var body = Assert.IsType<GeocodeResponse>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(new GeocodeResponse(Center.Lat, Center.Lon, "бул. Витоша 10, София"), body);
    }

    [Fact]
    public async Task Geocode_UnknownAddress_Is404()
    {
        var result = await new GeoController().Geocode("ул. Няма 1, София", Resolver(), CancellationToken.None);

        Assert.Equal(404, Status(result));
        Assert.Equal("ADDRESS_NOT_FOUND", ErrorCode(result));
    }

    [Fact]
    public async Task Geocode_NominatimDown_Is503()
    {
        _nominatim.Setup(n => n.SearchAsync(It.IsAny<string>(), It.IsAny<GeocodeQueue>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new GeocodingUnavailableException("Nominatim върна HTTP 503."));

        var result = await new GeoController().Geocode("София, Витоша 1", Resolver(), CancellationToken.None);

        Assert.Equal(503, Status(result));
        Assert.Equal("GEOCODER_UNAVAILABLE", ErrorCode(result));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Geocode_EmptyQuery_Is400(string? q)
    {
        var result = await new GeoController().Geocode(q, Resolver(), CancellationToken.None);

        Assert.Equal(400, Status(result));
        Assert.Equal("INVALID_ADDRESS", ErrorCode(result));
    }

    [Fact]
    public async Task Geocode_TooLongQuery_Is400()
    {
        var result = await new GeoController().Geocode(new string('а', 201), Resolver(), CancellationToken.None);

        Assert.Equal(400, Status(result));
    }

    private static StoresController StoresWith(params GridStore[] stores)
    {
        var locator = new StoreLocator(Mock.Of<IServiceScopeFactory>(), new StoreGeocodingQueue());
        locator.Load(stores);
        return new StoresController(locator);
    }

    [Fact]
    public void Stores_ReturnsStoresInRadius()
    {
        var controller = StoresWith(
            new GridStore(1, 1, "Лидл", "бул. Витоша 10", new GeoPoint(42.70, 23.32)),
            new GridStore(2, 2, "Билла", "Пловдив", new GeoPoint(42.15, 24.75)));

        var result = controller.Get(Center.Lat, Center.Lon, 5);

        var body = Assert.IsAssignableFrom<IEnumerable<StoreResponse>>(Assert.IsType<OkObjectResult>(result).Value).ToList();
        Assert.Equal([new StoreResponse(1, "Лидл", "бул. Витоша 10", 42.70, 23.32)], body);
    }

    [Theory]
    [InlineData(0.4)]
    [InlineData(20.1)]
    [InlineData(-1)]
    public void Stores_RadiusOutside05To20_Is400(double radius)
    {
        var result = StoresWith().Get(Center.Lat, Center.Lon, radius);

        Assert.Equal(400, Status(result));
        Assert.Equal("INVALID_RADIUS", ErrorCode(result));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(20)]
    public void Stores_RadiusOnTheLimits_IsAccepted(double radius)
        => Assert.IsType<OkObjectResult>(StoresWith().Get(Center.Lat, Center.Lon, radius));

    [Fact]
    public void Stores_MissingOrigin_Is400()
    {
        var result = StoresWith().Get(null, Center.Lon, 5);

        Assert.Equal(400, Status(result));
        Assert.Equal("INVALID_ORIGIN", ErrorCode(result));
    }

    [Fact]
    public async Task AdminStores_FiltersByGeoStatus()
    {
        var rows = new List<StoreAdminRow> { new(5, "Лидл", "1", "68134", GeoStatus.NotFound, null, null) };
        _repository.Setup(r => r.ListStoresAsync(GeoStatus.NotFound, It.IsAny<CancellationToken>())).ReturnsAsync(rows);

        var result = await new AdminController().Stores(GeoStatus.NotFound, _repository.Object, CancellationToken.None);

        Assert.Same(rows, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task AdminStores_UnknownGeoStatus_Is400()
    {
        var result = await new AdminController().Stores((GeoStatus)7, _repository.Object, CancellationToken.None);

        Assert.Equal(400, Status(result));
        Assert.Equal("INVALID_GEO_STATUS", ErrorCode(result));
    }
}
