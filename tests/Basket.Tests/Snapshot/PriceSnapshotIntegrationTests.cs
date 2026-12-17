using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Domain.Snapshot;
using Basket.Infrastructure;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Snapshot;

/// <summary>Зареждането на снимката от истинска база с регистрациите от AddInfrastructure.</summary>
public sealed class PriceSnapshotIntegrationTests : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 12, 16);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var config = new ConfigurationManager { ["ConnectionStrings:Db"] = _postgres.GetConnectionString() };
        _services = new ServiceCollection().AddLogging().AddInfrastructure(config)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        await Seed(db);
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private static async Task Seed(AppDbContext db)
    {
        db.Chains.AddRange(
            new ChainEntity { Id = 1, Name = "Верига_111111111" },
            new ChainEntity { Id = 2, Name = "Тест_222222222", IsTest = true });
        db.Stores.AddRange(
            new StoreEntity { Id = 10, ChainId = 1, KzpObjectName = "А", Ekatte = "68134" },
            new StoreEntity { Id = 20, ChainId = 1, KzpObjectName = "Б", Ekatte = "68134" },
            new StoreEntity { Id = 30, ChainId = 2, KzpObjectName = "В", Ekatte = "68134" });
        db.CanonicalProducts.Add(new CanonicalProductEntity { Id = 100, DisplayName = "Мляко 1 л", Category = 1, Unit = "л" });
        db.ChainProducts.AddRange(
            new ChainProductEntity { Id = 1, ChainId = 1, Code = "1", Name = "Мляко 1 л", Category = 1, Qty = 1m, Unit = "л", CanonicalId = 100 },
            new ChainProductEntity { Id = 2, ChainId = 1, Code = "2", Name = "Хляб", Category = 1 },
            new ChainProductEntity { Id = 3, ChainId = 2, Code = "3", Name = "Мляко 1 л", Category = 1, Qty = 1m, Unit = "л", CanonicalId = 100 });
        await db.SaveChangesAsync();

        db.PriceIntervals.AddRange(
            // Затворен стар интервал и отворен нов: в снимката е само новият.
            new PriceIntervalEntity { StoreId = 10, ChainProductId = 1, FromDay = Day.AddDays(-5), ToDay = Day.AddDays(-1), Retail = 2.00m },
            new PriceIntervalEntity { StoreId = 10, ChainProductId = 1, FromDay = Day, Retail = 2.20m, Promo = 1.80m },
            new PriceIntervalEntity { StoreId = 20, ChainProductId = 1, FromDay = Day.AddDays(-3), Retail = 2.10m },
            new PriceIntervalEntity { StoreId = 20, ChainProductId = 2, FromDay = Day.AddDays(-3), Retail = 1.15m, Promo = 0.99m },
            new PriceIntervalEntity { StoreId = 30, ChainProductId = 3, FromDay = Day, Retail = 0.01m });
        db.ChainImportDays.AddRange(
            new ChainImportDayEntity { ChainId = 1, Day = Day, Rows = 3 },
            new ChainImportDayEntity { ChainId = 2, Day = Day, Rows = 1 });
        db.PromoAssessments.AddRange(
            new PromoAssessmentEntity { StoreId = 10, ChainProductId = 1, Day = Day, Current = 1.80m, Class = PromoClass.Real },
            // Стара оценка: не е за текущата цена.
            new PromoAssessmentEntity { StoreId = 20, ChainProductId = 2, Day = Day.AddDays(-1), Current = 0.99m, Class = PromoClass.Fictitious },
            // Оценка без промоция в интервала: класът не се показва.
            new PromoAssessmentEntity { StoreId = 20, ChainProductId = 1, Day = Day, Current = 2.10m, Class = PromoClass.InsufficientData });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Reload_LoadsOpenIntervalsWithoutTestChains()
    {
        var cache = _services.GetRequiredService<PriceSnapshotCache>();

        await cache.ReloadAsync(CancellationToken.None);

        var snapshot = cache.Current;
        Assert.Equal(Day, snapshot.PricesDate);
        Assert.Equal(3, snapshot.PriceCount);

        var milkIn10 = snapshot.Cell(10, new BasketItem(1, null, false, 1))!;
        Assert.Equal(1.80m, milkIn10.PackPrice);
        Assert.Equal(1.80m, milkIn10.UnitPrice);
        Assert.Equal(PromoClass.Real, milkIn10.PromoClass);

        var milkIn20 = snapshot.Cell(20, new BasketItem(1, null, false, 1))!;
        Assert.Equal(2.10m, milkIn20.PackPrice);
        Assert.Null(milkIn20.PromoClass);

        var bread = snapshot.Cell(20, new BasketItem(2, null, false, 2))!;
        Assert.Equal(1.98m, bread.Cost);
        Assert.Null(bread.UnitPrice);
        Assert.Null(bread.PromoClass);

        Assert.Null(snapshot.Cell(30, new BasketItem(3, null, false, 1)));
        Assert.Equal([10, 20], snapshot.StoresOffering(new BasketItem(null, 100, true, 1)));
        Assert.Equal(2.10m, snapshot.Cell(20, new BasketItem(null, 100, true, 1))!.Cost);
    }

    [Fact]
    public async Task ImportStamp_CountsChainDaysAndRows()
    {
        await using var scope = _services.CreateAsyncScope();
        var prices = scope.ServiceProvider.GetRequiredService<IPriceRepository>();

        Assert.Equal(new ImportStamp(Day, 2, 4), await prices.GetImportStampAsync(CancellationToken.None));
    }
}
