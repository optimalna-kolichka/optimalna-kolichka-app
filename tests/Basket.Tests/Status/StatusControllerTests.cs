
using System.Net;
using System.Net.Http.Json;
using Basket.Tests.Auth;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Status;

public sealed class StatusControllerTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _database =
        new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase("basket_status_tests")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();

    private AuthTestFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _database.StartAsync();

        _factory = new AuthTestFactory(_database.GetConnectionString());
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        _factory?.Dispose();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task Defaults_Returns200AndExpectedValues()
    {
        var response = await _client.GetAsync("/api/settings/defaults");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<DefaultsResponse>();

        Assert.NotNull(result);
        Assert.Equal(5, result.RadiusKm);
        Assert.Equal(2, result.K);
        Assert.Equal("Car", result.Mode);
        Assert.Equal(7, result.ConsumptionL100);
        Assert.True(result.FuelPriceEur > 0);
        Assert.Equal(3, result.MaxTourKm);
    }

    [Fact]
    public async Task Status_WithoutImport_Returns200()
    {
        var response = await _client.GetAsync("/api/status");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<StatusResponse>();

        Assert.NotNull(result);
        Assert.Null(result.PricesDate);
        Assert.True(result.IsStale);
        Assert.Null(result.LastImportStatus);
        Assert.Equal(0, result.StaleChains);
    }

    private sealed record DefaultsResponse(
        double RadiusKm,
        int K,
        string Mode,
        double ConsumptionL100,
        decimal FuelPriceEur,
        double MaxTourKm);

    private sealed record StatusResponse(
        DateOnly? PricesDate,
        bool IsStale,
        string? LastImportStatus,
        int StaleChains);
}
