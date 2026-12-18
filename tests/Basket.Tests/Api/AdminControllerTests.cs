using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Basket.Api.Controllers;
using Basket.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Testcontainers.PostgreSql;
using System.Text.Json;
using Basket.Domain.Models;
using Basket.Infrastructure.Data.Entities;
using Basket.Api.Services;
using Moq;
namespace Basket.Tests.Api;

public sealed class AdminControllerTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres =
        new PostgreSqlBuilder("postgres:16-alpine").Build();

    private AppDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .Options;

        _db = new AppDbContext(options);

        await _db.Database.MigrateAsync();
    }
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task FuelPrice_ReturnsBadRequest_WhenPriceIsInvalid(decimal price)
    {
        var controller = new AdminController();

        var result = await controller.FuelPrice(
            new FuelPriceRequest(price),
            _db,
            CancellationToken.None);

        var response = Assert.IsType<ObjectResult>(result);

        Assert.Equal(400, response.StatusCode);
    }
    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _postgres.DisposeAsync();
    }
    [Fact]
    public async Task FuelPrice_SavesNewPrice_WhenValid()
    {
        var controller = new AdminController();

        var result = await controller.FuelPrice(
            new FuelPriceRequest(1.75m),
            _db,
            CancellationToken.None);

        var response = Assert.IsType<OkObjectResult>(result);

        Assert.NotNull(response.Value);

        var setting = await _db.AppSettings
            .SingleAsync(x => x.Key == "FuelPriceEur");

        Assert.Equal("1.75", setting.Value);
    }
    [Fact]
    public async Task Imports_ReturnsBadRequest_WhenFromIsAfterTo()
    {
        var controller = new AdminController();

        var result = await controller.Imports(
            new DateOnly(2026, 12, 16),
            new DateOnly(2026, 12, 15),
            _db,
            CancellationToken.None);

        var response = Assert.IsType<ObjectResult>(result);

        Assert.Equal(400, response.StatusCode);
    }
    [Fact]
    public async Task FuelPrice_UpdatesExistingPrice()
    {
        var controller = new AdminController();

        await controller.FuelPrice(
            new FuelPriceRequest(1.75m),
            _db,
            CancellationToken.None);

        await controller.FuelPrice(
            new FuelPriceRequest(1.90m),
            _db,
            CancellationToken.None);

        var settings = await _db.AppSettings
            .Where(x => x.Key == "FuelPriceEur")
            .ToListAsync();

        Assert.Single(settings);
        Assert.Equal("1.90", settings[0].Value);
    }

    [Fact]
    public async Task FuelPrice_CreatesSetting_WhenItDoesNotExist()
    {
        // Uklanjamo početnu cenu koju migracija može da ubaci.
        var existingSetting = await _db.AppSettings
            .SingleOrDefaultAsync(x => x.Key == "FuelPriceEur");

        if (existingSetting is not null)
        {
            _db.AppSettings.Remove(existingSetting);
            await _db.SaveChangesAsync();
        }

        var controller = new AdminController();

        var result = await controller.FuelPrice(
            new FuelPriceRequest(1.75m),
            _db,
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);

        var settings = await _db.AppSettings
            .Where(x => x.Key == "FuelPriceEur")
            .ToListAsync();

        Assert.Single(settings);
        Assert.Equal("1.75", settings[0].Value);
    }

    [Fact]
    public async Task FuelPrice_UpdatesExistingSetting()
    {
        var controller = new AdminController();

        var result = await controller.FuelPrice(
            new FuelPriceRequest(1.90m),
            _db,
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);

        var settings = await _db.AppSettings
            .Where(x => x.Key == "FuelPriceEur")
            .ToListAsync();

        Assert.Single(settings);
        Assert.Equal("1.90", settings[0].Value);
    }

    [Theory]
    [InlineData(0.01)]
    [InlineData(1000)]
    public async Task FuelPrice_AcceptsValidBoundaryPrices(decimal price)
    {
        var controller = new AdminController();

        var result = await controller.FuelPrice(
            new FuelPriceRequest(price),
            _db,
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);

        var setting = await _db.AppSettings
            .SingleAsync(x => x.Key == "FuelPriceEur");

        Assert.Equal(
            price.ToString("0.00", CultureInfo.InvariantCulture),
            setting.Value);
    }

    [Fact]
    public async Task Imports_ReturnsEmptyList_WhenNoImportsExist()
    {
        var controller = new AdminController();

        var result = await controller.Imports(
            null,
            null,
            _db,
            CancellationToken.None);

        var response = Assert.IsType<OkObjectResult>(result);

        Assert.NotNull(response.Value);
        Assert.Empty(Assert.IsAssignableFrom<IEnumerable<object>>(response.Value));
    }

    private async Task SeedImportAsync(
        DateOnly day,
        string rejected = "{}",
        short attempts = 0,
        int chains = 1,
        int stores = 2,
        int rows = 100,
        int storesNoGeo = 0,
        string? error = null,
        ImportStatus status = ImportStatus.Pending,
        DateTimeOffset? nextAttemptAt = null)
    {
        _db.ImportRuns.Add(new ImportRunEntity
        {
            Day = day,
            Status = status,
            Attempts = attempts,
            Chains = chains,
            Stores = stores,
            Rows = rows,
            Rejected = rejected,
            StoresNoGeo = storesNoGeo,
            Error = error,
            NextAttemptAt = nextAttemptAt
        });

        await _db.SaveChangesAsync();
    }

    private async Task<JsonDocument> GetImportsJsonAsync(
        DateOnly? from = null,
        DateOnly? to = null)
    {
        var controller = new AdminController();

        var result = await controller.Imports(
            from,
            to,
            _db,
            CancellationToken.None);

        var response = Assert.IsType<OkObjectResult>(result);

        Assert.NotNull(response.Value);

        return JsonDocument.Parse(
            JsonSerializer.Serialize(response.Value));
    }

    [Fact]
    public async Task Imports_ReturnsAllRecords()
    {
        await SeedImportAsync(new DateOnly(2026, 12, 10));
        await SeedImportAsync(new DateOnly(2026, 12, 11));
        await SeedImportAsync(new DateOnly(2026, 12, 12));

        using var json = await GetImportsJsonAsync();

        Assert.Equal(3, json.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Imports_FiltersByFromDate()
    {
        await SeedImportAsync(new DateOnly(2026, 12, 10));
        await SeedImportAsync(new DateOnly(2026, 12, 11));
        await SeedImportAsync(new DateOnly(2026, 12, 12));

        using var json = await GetImportsJsonAsync(
            from: new DateOnly(2026, 12, 11));

        var dates = json.RootElement
            .EnumerateArray()
            .Select(x => x.GetProperty("Day").GetDateTime())
            .ToList();

        Assert.Equal(2, dates.Count);
        Assert.All(dates, date =>
            Assert.True(date.Date >= new DateTime(2026, 12, 11)));
    }

    [Fact]
    public async Task Imports_FiltersByToDate()
    {
        await SeedImportAsync(new DateOnly(2026, 12, 10));
        await SeedImportAsync(new DateOnly(2026, 12, 11));
        await SeedImportAsync(new DateOnly(2026, 12, 12));

        using var json = await GetImportsJsonAsync(
            to: new DateOnly(2026, 12, 11));

        Assert.Equal(2, json.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Imports_FiltersByBothDates()
    {
        await SeedImportAsync(new DateOnly(2026, 12, 10));
        await SeedImportAsync(new DateOnly(2026, 12, 11));
        await SeedImportAsync(new DateOnly(2026, 12, 12));
        await SeedImportAsync(new DateOnly(2026, 12, 13));

        using var json = await GetImportsJsonAsync(
            from: new DateOnly(2026, 12, 11),
            to: new DateOnly(2026, 12, 12));

        Assert.Equal(2, json.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Imports_ReturnsRecordsInDescendingDateOrder()
    {
        await SeedImportAsync(new DateOnly(2026, 12, 10));
        await SeedImportAsync(new DateOnly(2026, 12, 12));
        await SeedImportAsync(new DateOnly(2026, 12, 11));

        using var json = await GetImportsJsonAsync();

        var dates = json.RootElement
            .EnumerateArray()
            .Select(x => DateOnly.Parse(x.GetProperty("Day").GetString()!))
            .ToList();

        Assert.Equal(
            dates.OrderByDescending(x => x),
            dates);
    }

    [Fact]
    public async Task Imports_ReturnsAllImportStatistics()
    {
        await SeedImportAsync(
            new DateOnly(2026, 12, 12),
            attempts: 2,
            chains: 5,
            stores: 20,
            rows: 1500,
            storesNoGeo: 3,
            error: "Test import error",
            status: ImportStatus.Pending,
            nextAttemptAt: DateTimeOffset.UtcNow);

        using var json = await GetImportsJsonAsync();

        var item = json.RootElement[0];

        Assert.Equal(2, item.GetProperty("Attempts").GetInt16());
        Assert.Equal(5, item.GetProperty("Chains").GetInt32());
        Assert.Equal(20, item.GetProperty("Stores").GetInt32());
        Assert.Equal(1500, item.GetProperty("Rows").GetInt32());
        Assert.Equal(3, item.GetProperty("StoresNoGeo").GetInt32());
        Assert.Equal("Test import error", item.GetProperty("Error").GetString());

        Assert.NotEqual(
            JsonValueKind.Null,
            item.GetProperty("NextAttemptAt").ValueKind);

        Assert.Equal(
            ImportStatus.Pending.ToString(),
            item.GetProperty("Status").GetString());
    }


    [Fact]
    public async Task Imports_DeserializesRejectedJson()
    {
        await SeedImportAsync(
            new DateOnly(2026, 12, 12),
            rejected: """{"invalid_price":5,"missing_product":3}""");

        using var json = await GetImportsJsonAsync();

        var rejected = json.RootElement[0]
            .GetProperty("Rejected");

        Assert.Equal(5, rejected.GetProperty("invalid_price").GetInt32());
        Assert.Equal(3, rejected.GetProperty("missing_product").GetInt32());
    }

    [Fact]
    public void DeserializeRejected_ReturnsEmptyDictionary_WhenJsonIsInvalid()
    {
        var method = typeof(AdminController).GetMethod(
            "DeserializeRejected",
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Static);

        Assert.NotNull(method);

        var result = method.Invoke(null, ["not-valid-json"]);

        var rejected = Assert.IsType<Dictionary<string, int>>(result);

        Assert.Empty(rejected);
    }

    [Fact]
    public async Task RetryImport_RetriesFailedImport_AndResetsAttempts()
    {
        var day = new DateOnly(2026, 12, 17);

        await SeedImportAsync(
            day,
            attempts: 4,
            error: "Previous import failed",
            status: ImportStatus.Failed);

        var retryService = new Mock<IImportRetryService>();

        var controller = new AdminController();

        var result = await controller.RetryImport(
            day,
            _db,
            retryService.Object,
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);

        var run = await _db.ImportRuns
            .SingleAsync(x => x.Day == day);

        Assert.Equal(ImportStatus.Pending, run.Status);
        Assert.Equal((short)0, run.Attempts);
        Assert.Null(run.NextAttemptAt);
        Assert.Null(run.Error);

        retryService.Verify(
            x => x.ExecuteAttemptAsync(day, It.IsAny<CancellationToken>()),
            Times.Once);
    }


}
