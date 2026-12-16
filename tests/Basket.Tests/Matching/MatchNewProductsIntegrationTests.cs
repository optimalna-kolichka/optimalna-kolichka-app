using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Matching;

/// <summary>MatchNewProductsAsync с истинска база и регистрациите от AddInfrastructure.</summary>
public sealed class MatchNewProductsIntegrationTests : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 12, 15);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var config = new ConfigurationManager { ["ConnectionStrings:Db"] = _postgres.GetConnectionString() };
        _services = new ServiceCollection().AddInfrastructure(config).BuildServiceProvider();
        await InDb(db => db.Database.MigrateAsync());
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task Every_new_product_gets_a_group_and_the_next_day_joins_it()
    {
        await AddProducts("Мляко Верея 1 л", "Мляко Верея 1л", "абвгдежзик", "абвгдежзлм");

        Assert.Equal(new MatchRunSummary(4, Merged: 1, ToReview: 1, Distinct: 3), await Match());

        var first = await Products();
        Assert.Equal(first[0].CanonicalId, first[1].CanonicalId);
        Assert.Equal(3, first.Select(p => p.CanonicalId).Distinct().Count());
        Assert.Equal(1m, first[0].Qty);
        var review = Assert.Single(await InDb(db => db.MatchReviews.ToListAsync()));
        Assert.Equal((first[2].Id, first[3].Id, 0.64m, MatchReviewStatus.Pending),
            (review.ProductAId, review.ProductBId, review.Sim, review.Status));

        // char(2) връща „л “ с интервал: без махането му вторият ден не би намерил същата мерна единица.
        await AddProducts("Мляко Верея 1 л.", "Мляко Верея 2 л");

        Assert.Equal(new MatchRunSummary(2, Merged: 1, ToReview: 0, Distinct: 1), await Match());

        var second = await Products();
        Assert.Equal(first[0].CanonicalId, second[4].CanonicalId);
        Assert.NotEqual(first[0].CanonicalId, second[5].CanonicalId);
        Assert.Equal(new MatchRunSummary(0, 0, 0, 0), await Match());
    }

    [Fact]
    public async Task Group_unit_is_set_when_the_first_known_quantity_arrives()
    {
        const string barcode = "3800000000010";
        await AddProducts(("Мляко", barcode));
        await Match();
        Assert.Equal("оп", (await InDb(db => db.CanonicalProducts.SingleAsync())).Unit);

        await AddProducts(("Мляко 1 л", barcode));
        await Match();

        var group = await InDb(db => db.CanonicalProducts.SingleAsync());
        Assert.Equal(("Мляко", "л"), (group.DisplayName, group.Unit.TrimEnd()));
    }

    private async Task<MatchRunSummary> Match()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IProductMatcher>()
            .MatchNewProductsAsync(Day, CancellationToken.None);
    }

    private Task AddProducts(params string[] names) => AddProducts(names.Select(n => (n, "1")).ToArray());

    private Task AddProducts(params (string Name, string Code)[] products) => InDb(async db =>
    {
        foreach (var (name, code) in products)
        {
            // Всеки продукт е в своя верига; името ѝ завършва с уникален ЕИК.
            var chain = new ChainEntity { Name = $"Верига_{await db.Chains.CountAsync() + 100000000}" };
            db.Chains.Add(chain);
            await db.SaveChangesAsync();
            db.ChainProducts.Add(new ChainProductEntity { ChainId = chain.Id, Code = code, Name = name, Category = 1 });
            await db.SaveChangesAsync();
        }
        return true;
    });

    private Task<List<ChainProductEntity>> Products()
        => InDb(db => db.ChainProducts.OrderBy(p => p.Id).ToListAsync());

    private Task InDb(Func<AppDbContext, Task> action) => InDb(async db => { await action(db); return true; });

    private async Task<T> InDb<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
