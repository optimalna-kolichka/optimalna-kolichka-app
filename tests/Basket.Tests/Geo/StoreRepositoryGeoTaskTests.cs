using Basket.Domain.Interfaces;
using Basket.Infrastructure;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Geo;

/// <summary>Задачата за геокодиране брои обектите на същата верига в същото населено място.</summary>
public sealed class StoreRepositoryGeoTaskTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var config = new ConfigurationManager { ["ConnectionStrings:Db"] = _postgres.GetConnectionString() };
        _services = new ServiceCollection().AddLogging().AddInfrastructure(config).BuildServiceProvider();

        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        db.Chains.AddRange(
            new ChainEntity { Id = 1, Name = "Минимарт_207064349" },
            new ChainEntity { Id = 2, Name = "Кауфланд_131129282" });
        db.Stores.AddRange(
            new StoreEntity { Id = 10, ChainId = 1, KzpObjectName = "А", Ekatte = "68134" },
            new StoreEntity { Id = 11, ChainId = 1, KzpObjectName = "Б", Ekatte = "68134" },
            new StoreEntity { Id = 12, ChainId = 1, KzpObjectName = "В", Ekatte = "35239" },
            new StoreEntity { Id = 20, ChainId = 2, KzpObjectName = "Г", Ekatte = "68134" });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Theory]
    [InlineData(10, 2)]   // два обекта на веригата в София
    [InlineData(12, 1)]   // единственият в Казичене
    [InlineData(20, 1)]   // друга верига в София не се брои
    public async Task GetGeoTaskAsync_CountsTheChainStoresInTheSameSettlement(int storeId, int expected)
    {
        await using var scope = _services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IStoreRepository>();

        var task = await repository.GetGeoTaskAsync(storeId, CancellationToken.None);

        Assert.Equal(expected, task!.ChainStoresHere);
    }
}
