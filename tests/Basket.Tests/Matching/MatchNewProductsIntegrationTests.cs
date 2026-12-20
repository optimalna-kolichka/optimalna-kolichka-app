using Basket.Domain.Interfaces;
using Basket.Domain.Lists;
using Basket.Domain.Models;
using Basket.Infrastructure;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.AspNetCore.Identity;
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

    [Fact]
    public async Task Lists_follow_a_product_matched_again_after_a_category_change()
    {
        await AddProducts("Айран Верея 1 л", "Боза Радомир 1 л", "Боза Радомир 1 л.");
        await Match();
        var before = await Products();
        var (ayran, boza) = (before[0].CanonicalId!.Value, before[1].CanonicalId!.Value);
        Assert.Equal(boza, before[2].CanonicalId);

        // Айранът остава сам в групата си и тя изчезва; от двете бози се мести само едната.
        await AddProducts("Айран Верея 1 л", "Боза Радомир 1 л");
        await InDb(async db =>
        {
            var rows = await db.ChainProducts.OrderBy(p => p.Id).ToListAsync();
            foreach (var i in new[] { 0, 2, 3, 4 })
                rows[i].Category = 2;
            db.Users.Add(new IdentityUser("owner") { Id = "owner" });
            db.ShoppingLists.AddRange(
                List("айран", Any(ayran, 2)), List("боза", Any(boza, 3)), List("точно тази боза", Exact(rows[2].Id, 1)));
            await db.SaveChangesAsync();
        });

        Assert.Equal(new MatchRunSummary(4, Merged: 2, ToReview: 0, Distinct: 2), await Match());

        var after = await Products();
        Assert.Equal(boza, after[1].CanonicalId);
        Assert.Equal(after[0].CanonicalId, after[3].CanonicalId);
        Assert.Equal(after[2].CanonicalId, after[4].CanonicalId);
        Assert.NotEqual(boza, after[2].CanonicalId);
        Assert.False(await InDb(db => db.CanonicalProducts.AnyAsync(c => c.Id == ayran)));

        var items = await InDb(db => db.ShoppingLists.OrderBy(l => l.Id).SelectMany(l => l.Items).ToListAsync());
        Assert.Equal([(after[0].CanonicalId, null, 2m), (boza, null, 3m), (null, after[2].Id, 1m)],
            items.OrderBy(i => i.Id).Select(i => (i.CanonicalId, i.ChainProductId, i.Qty)));
        Assert.Equal(new MatchRunSummary(0, 0, 0, 0), await Match());
    }

    [Fact]
    public async Task Exact_product_joins_the_any_equivalent_item_of_its_new_group()
    {
        await AddProducts("Боза Радомир 1 л", "Боза Радомир 1 л.");
        await Match();
        var moved = (await Products())[1].Id;
        await AddProducts("Айран Верея 1 л");
        await InDb(db => db.ChainProducts.Where(p => p.Name.StartsWith("Айран"))
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.Category, (short)2).SetProperty(p => p.Name, "Боза Радомир 1 л")));
        await Match();
        var target = (await Products())[2].CanonicalId!.Value;
        await InDb(async db =>
        {
            (await db.ChainProducts.SingleAsync(p => p.Id == moved)).Category = 2;
            db.Users.Add(new IdentityUser("owner") { Id = "owner" });
            db.ShoppingLists.Add(List("и двете", Any(target, 2), Exact(moved, 3)));
            await db.SaveChangesAsync();
        });

        await Match();

        // Списък не може да съдържа „всеки еквивалент“ и конкретен продукт от същия общ (FR-11).
        var item = Assert.Single(await InDb(db => db.ShoppingListItems.ToListAsync()));
        Assert.Equal((target, null, 5m), (item.CanonicalId, item.ChainProductId, item.Qty));
    }

    [Fact]
    public async Task Renamed_product_gets_its_new_quantity_and_keeps_its_group()
    {
        await AddProducts("Шоколад Милка 100 г");
        await Match();
        var group = (await Products())[0].CanonicalId;
        await InDb(db => db.ChainProducts.ExecuteUpdateAsync(set => set.SetProperty(p => p.Name, "Шоколад Милка 90 г")));

        await Match();

        var product = Assert.Single(await Products());
        Assert.Equal((group, 0.09m), (product.CanonicalId, product.Qty));
        Assert.Equal(new MatchRunSummary(0, 0, 0, 0), await Match());
    }

    [Fact]
    public async Task Failed_save_leaves_no_changes_for_the_next_stage()
    {
        await AddProducts("Мляко Верея 1 л");
        var id = (await Products())[0].Id;
        var member = new ChainProduct(id, 0, "1", "Мляко Верея 1 л", 1, null, null, 1m, UnitOfMeasure.L, null);
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await Assert.ThrowsAsync<KeyNotFoundException>(() => scope.ServiceProvider.GetRequiredService<IProductRepository>()
            .SaveMatchesAsync([new MatchedGroup(null, "Мляко", 1, UnitOfMeasure.L, [member, member with { Id = id + 1000 }])],
                CancellationToken.None));

        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task List_item_of_a_removed_group_follows_a_product_with_the_same_unit()
    {
        await AddProducts("Круши Вилямс", "Ябълки Голден 1 кг");
        await Match();
        var apples = (await Products())[1].CanonicalId!.Value;
        await AddProducts("Ябълки Голден 1 кг");
        await InDb(async db =>
        {
            var rows = await db.ChainProducts.OrderBy(p => p.Id).ToListAsync();
            rows[0].CanonicalId = apples; // като след решение на администратор
            rows[2].Category = 2;
            await db.SaveChangesAsync();
        });
        await Match();
        var target = (await Products())[2].CanonicalId!.Value;
        await InDb(async db =>
        {
            foreach (var row in await db.ChainProducts.Where(p => p.CanonicalId == apples).ToListAsync())
                row.Category = 2;
            db.Users.Add(new IdentityUser("owner") { Id = "owner" });
            db.ShoppingLists.Add(List("ябълки", Any(apples, 2)));
            await db.SaveChangesAsync();
        });

        await Match();

        var item = Assert.Single(await InDb(db => db.ShoppingListItems.ToListAsync()));
        Assert.Equal((target, 2m), (item.CanonicalId, item.Qty));
    }

    [Fact]
    public async Task Merged_list_quantity_stays_within_the_list_limit()
    {
        await AddProducts("Боза Радомир 1 л", "Айран Верея 1 л");
        await Match();
        var products = await Products();
        var (boza, ayran) = (products[0].CanonicalId!.Value, products[1].CanonicalId!.Value);
        await InDb(async db =>
        {
            db.Users.Add(new IdentityUser("owner") { Id = "owner" });
            db.ShoppingLists.Add(List("много", Any(boza, 60000), Any(ayran, 50000)));
            await db.SaveChangesAsync();
        });

        await using (var scope = _services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IShoppingListRepository>()
                .RedirectCanonicalAsync(boza, ayran, CancellationToken.None);

        var item = Assert.Single(await InDb(db => db.ShoppingListItems.ToListAsync()));
        Assert.Equal(ShoppingListService.MaxQuantity, item.Qty);
    }

    private static ShoppingListEntity List(string name, params ShoppingListItemEntity[] items)
        => new() { OwnerId = "owner", Name = name, Items = items.ToList() };

    private static ShoppingListItemEntity Any(int canonicalId, decimal qty)
        => new() { CanonicalId = canonicalId, AnyEquivalent = true, Qty = qty };

    private static ShoppingListItemEntity Exact(int productId, decimal qty)
        => new() { ChainProductId = productId, Qty = qty };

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
