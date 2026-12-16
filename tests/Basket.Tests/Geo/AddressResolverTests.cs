using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Geo;
using Moq;

namespace Basket.Tests.Geo;

public class AddressResolverTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
    private static readonly GeoPoint Vitosha = new(42.6955, 23.3285);

    private readonly Mock<IStoreRepository> _repository = new();
    private readonly Mock<INominatimClient> _nominatim = new();

    private AddressResolver Create() => new(
        new GeoDirectory(
            new Dictionary<string, string> { ["68134"] = "София" },
            [new StaticPlace("Младост, София", 42.65, 23.38)],
            new Dictionary<string, string>()),
        _repository.Object,
        _nominatim.Object,
        new GeocodeSettings("София"),
        new FixedTime(Now));

    [Fact]
    public async Task ResolveAsync_UsesStaticList_WithoutCacheOrNominatim()
    {
        var hit = await Create().ResolveAsync("ж.к. Младост", CancellationToken.None);

        Assert.Equal(new AddressHit(new GeoPoint(42.65, 23.38), "Младост, София"), hit);
        _repository.VerifyNoOtherCalls();
        _nominatim.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ResolveAsync_UsesCacheFromTheLast30Days()
    {
        _repository.Setup(r => r.GetCachedAddressAsync("бул. витоша 10, софия", Now.AddDays(-30), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CachedAddress("бул. витоша 10, софия", Vitosha, Now.AddDays(-3)));

        var hit = await Create().ResolveAsync("бул. Витоша 10, София", CancellationToken.None);

        Assert.Equal(Vitosha, hit!.Location);
        _nominatim.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ResolveAsync_CachedNotFound_ReturnsNullWithoutNominatim()
    {
        _repository.Setup(r => r.GetCachedAddressAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CachedAddress("x", null, Now.AddDays(-1)));

        Assert.Null(await Create().ResolveAsync("няма такъв, София", CancellationToken.None));
        _nominatim.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ResolveAsync_AddsDefaultCity_AndAsksThePriorityQueue_ThenCaches()
    {
        _nominatim.Setup(n => n.SearchAsync("бул. Витоша 10, София", GeocodeQueue.Priority, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new NominatimPlace(Vitosha, "10, бул. Витоша, София", "building", "yes", "building", "София", null));

        var hit = await Create().ResolveAsync("бул. Витоша 10", CancellationToken.None);

        Assert.Equal(new AddressHit(Vitosha, "10, бул. Витоша, София"), hit);
        _repository.Verify(r => r.CacheAddressAsync("бул. витоша 10", Vitosha, Now, It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task ResolveAsync_CachesNotFound()
    {
        var hit = await Create().ResolveAsync("ул. Несъществуваща 99, София", CancellationToken.None);

        Assert.Null(hit);
        _repository.Verify(r => r.CacheAddressAsync("ул. несъществуваща 99, софия", null, Now, It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task ResolveAsync_DoesNotCache_WhenNominatimIsDown()
    {
        _nominatim.Setup(n => n.SearchAsync(It.IsAny<string>(), GeocodeQueue.Priority, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new GeocodingUnavailableException("Nominatim върна HTTP 503."));

        await Assert.ThrowsAsync<GeocodingUnavailableException>(
            () => Create().ResolveAsync("бул. Витоша 10, София", CancellationToken.None));
        _repository.Verify(r => r.CacheAddressAsync(It.IsAny<string>(), It.IsAny<GeoPoint?>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ResolveAsync_EmptyQuery_ReturnsNull()
        => Assert.Null(await Create().ResolveAsync("   ", CancellationToken.None));

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
