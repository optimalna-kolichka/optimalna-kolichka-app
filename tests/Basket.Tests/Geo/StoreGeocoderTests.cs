using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Geo;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Basket.Tests.Geo;

public class StoreGeocoderTests
{
    private static readonly GeoPoint Shop = new(42.6955, 23.3285);
    private static readonly GeoBox SofiaBox = new(42.60, 42.80, 23.20, 23.45);
    private static readonly StoreGeoTask Task1 = new(1, "Лидл_България_131071587", "бул. Витоша 10", "68134");

    private readonly Mock<INominatimClient> _nominatim = new();
    private readonly Mock<IOverpassClient> _overpass = new();

    private StoreGeocoder Create() => new(
        new GeoDirectory(
            new Dictionary<string, string> { ["68134"] = "гр. София" },
            [],
            new Dictionary<string, string> { ["131071587"] = "Lidl" }),
        _nominatim.Object,
        _overpass.Object,
        NullLogger<StoreGeocoder>.Instance);

    private static NominatimPlace Place(string category, string type, string addressType, string? settlement = "София", GeoBox? box = null)
        => new(Shop, "x", category, type, addressType, settlement, box);

    private void AddressReturns(NominatimPlace? place)
        => _nominatim.Setup(n => n.SearchAsync("Витоша 10, София", GeocodeQueue.Background, It.IsAny<CancellationToken>()))
            .ReturnsAsync(place);

    private void TownReturns(NominatimPlace? place)
        => _nominatim.Setup(n => n.SearchAsync("София", GeocodeQueue.Background, It.IsAny<CancellationToken>()))
            .ReturnsAsync(place);

    [Fact]
    public async Task LocateAsync_AcceptsBuildingInTheSameSettlement()
    {
        AddressReturns(Place("building", "yes", "building"));

        var outcome = await Create().LocateAsync(Task1, CancellationToken.None);

        Assert.Equal(GeoOutcome.Found(Shop), outcome);
        _overpass.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("place", "city", "city")]          // цялото населено място
    [InlineData("place", "suburb", "suburb")]      // район
    [InlineData("highway", "primary", "road")]     // само улицата
    [InlineData("boundary", "administrative", "municipality")]
    public void IsAcceptedForStore_RejectsAreasAndStreets(string category, string type, string addressType)
        => Assert.False(StoreGeocoder.IsAcceptedForStore(Place(category, type, addressType), "гр. София"));

    [Fact]
    public void IsAcceptedForStore_RejectsOtherSettlement()
        => Assert.False(StoreGeocoder.IsAcceptedForStore(Place("shop", "supermarket", "shop", "Перник"), "гр. София"));

    [Fact]
    public void IsAcceptedForStore_AcceptsHouseAddressAndShop()
    {
        Assert.True(StoreGeocoder.IsAcceptedForStore(Place("place", "house", "place"), "гр. София"));
        Assert.True(StoreGeocoder.IsAcceptedForStore(Place("shop", "supermarket", "shop"), "гр. София"));
    }

    [Fact]
    public async Task LocateAsync_FallsBackToOverpass_AndAcceptsTheOnlyChainStore()
    {
        AddressReturns(Place("place", "city", "city"));
        TownReturns(Place("boundary", "administrative", "city", "София", SofiaBox));
        _overpass.Setup(o => o.FindBrandStoresAsync("Lidl", SofiaBox, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new GeoPoint(42.70, 23.30)]);

        var outcome = await Create().LocateAsync(Task1, CancellationToken.None);

        Assert.Equal(GeoOutcome.Found(new GeoPoint(42.70, 23.30)), outcome);
    }

    [Fact]
    public async Task LocateAsync_IsNotFound_WhenTheChainHasSeveralStoresInTheSettlement()
    {
        AddressReturns(null);
        TownReturns(Place("boundary", "administrative", "city", "София", SofiaBox));
        _overpass.Setup(o => o.FindBrandStoresAsync("Lidl", SofiaBox, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new GeoPoint(42.70, 23.30), new GeoPoint(42.66, 23.35)]);

        var outcome = await Create().LocateAsync(Task1, CancellationToken.None);

        Assert.Equal(GeoOutcome.NotFound, outcome);
    }

    [Fact]
    public async Task LocateAsync_IsNotFound_WhenTheChainHasNoOsmBrand()
    {
        AddressReturns(null);

        var outcome = await Create().LocateAsync(Task1 with { ChainName = "Друга_000000000" }, CancellationToken.None);

        Assert.Equal(GeoOutcome.NotFound, outcome);
        _overpass.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("1")]
    [InlineData("https://shop.example.bg")]
    [InlineData("www.example.com")]
    public async Task LocateAsync_OnlineShopWithoutAddress_IsNotFoundWithoutRequests(string objectName)
    {
        var outcome = await Create().LocateAsync(Task1 with { KzpObjectName = objectName }, CancellationToken.None);

        Assert.Equal(GeoOutcome.NotFound, outcome);
        _nominatim.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task LocateAsync_StaysPending_WhenOverpassRefuses()
    {
        AddressReturns(null);
        TownReturns(Place("boundary", "administrative", "city", "София", SofiaBox));
        _overpass.Setup(o => o.FindBrandStoresAsync("Lidl", SofiaBox, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new GeocodingUnavailableException("Overpass върна HTTP 429."));

        var outcome = await Create().LocateAsync(Task1, CancellationToken.None);

        Assert.Equal(GeoOutcome.Pending, outcome);
    }

    [Theory]
    [InlineData("142 - София/ул. Ботевградско шосе")]   // улица без номер
    [InlineData("Магазин София 2")]                      // без улица: само името на обекта
    public async Task LocateAsync_DoesNotAskNominatimForTheAddress_WithoutStreetAndNumber(string objectName)
    {
        TownReturns(Place("boundary", "administrative", "city", "София", SofiaBox));
        _overpass.Setup(o => o.FindBrandStoresAsync("Lidl", SofiaBox, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new GeoPoint(42.70, 23.30)]);

        var outcome = await Create().LocateAsync(Task1 with { KzpObjectName = objectName }, CancellationToken.None);

        // Резервното търсене по марката остава: веригата има един обект тук и в КЗП, и в OpenStreetMap.
        Assert.Equal(GeoOutcome.Found(new GeoPoint(42.70, 23.30)), outcome);
        _nominatim.Verify(n => n.SearchAsync("София", GeocodeQueue.Background, It.IsAny<CancellationToken>()), Times.Once);
        _nominatim.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task LocateAsync_SkipsTheBrandFallback_WhenKzpHasSeveralChainStoresInTheSettlement()
    {
        // Минимарт в Казичене: улицата без сграда, а КЗП има много обекти на веригата в София.
        AddressReturns(Place("highway", "tertiary", "road"));

        var outcome = await Create().LocateAsync(Task1 with { ChainStoresHere = 12 }, CancellationToken.None);

        Assert.Equal(GeoOutcome.NotFound, outcome);
        _nominatim.Verify(n => n.SearchAsync("Витоша 10, София", GeocodeQueue.Background, It.IsAny<CancellationToken>()), Times.Once);
        _nominatim.VerifyNoOtherCalls();
        _overpass.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("Ботевградско шосе 515", true)]
    [InlineData("Никола Петков 34", true)]
    [InlineData("Ботевградско шосе", false)]
    [InlineData(null, false)]
    public void HasHouseNumber_NeedsADigit(string? street, bool expected)
        => Assert.Equal(expected, StoreGeocoder.HasHouseNumber(street));

    [Fact]
    public async Task LocateAsync_StaysPending_WhenEkatteIsUnknown()
    {
        var outcome = await Create().LocateAsync(Task1 with { Ekatte = "99999" }, CancellationToken.None);

        Assert.Equal(GeoOutcome.Pending, outcome);
        _nominatim.VerifyNoOtherCalls();
    }
}
