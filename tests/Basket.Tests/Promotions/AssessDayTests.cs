using System.Net.Http.Json;
using System.Text.Json;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Domain.Promotions;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Basket.Tests.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Promotions;

/// <summary>PromoAnalyzer.AssessDayAsync with a mocked repository (architecture 4.1.4).</summary>
public class AssessDayTests
{
    private static readonly DateOnly T = new(2026, 12, 18);

    [Fact]
    public async Task AssessDayAsync_AssessesEveryCandidateAndSavesTheDay()
    {
        var days = Enumerable.Range(0, 41).Select(i => T.AddDays(i - 40)).ToList();
        var repository = new Mock<IPromoRepository>();
        repository.Setup(r => r.GetPromoCandidatesAsync(T, It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new PromoCandidate(1, 10, 1.80m, new PriceHistorySource(false,
                [new(T.AddDays(-40), T.AddDays(-1), 2.00m, null), new(T, null, 2.00m, 1.80m)], days)),
            new PromoCandidate(2, 20, 1.50m, new PriceHistorySource(false, [new(T.AddDays(-5), null, 2.00m, 1.50m)], days)),
        ]);
        IReadOnlyList<StoredPromoAssessment>? saved = null;
        repository.Setup(r => r.SaveAssessmentsAsync(T, It.IsAny<IReadOnlyList<StoredPromoAssessment>>(), It.IsAny<CancellationToken>()))
            .Callback((DateOnly _, IReadOnlyList<StoredPromoAssessment> a, CancellationToken _) => saved = a)
            .Returns(Task.CompletedTask);

        var count = await new PromoAnalyzer(repository.Object).AssessDayAsync(T, CancellationToken.None);

        Assert.Equal(2, count);
        Assert.NotNull(saved);
        var real = saved!.Single(s => s.StoreId == 1);
        Assert.Equal((10, PromoClass.Real, 0.10m), (real.ChainProductId, real.Assessment.Class, real.Assessment.Delta));
        // The second promotion started on t−5 and has no observation before it.
        Assert.Equal(PromoClass.InsufficientData, saved.Single(s => s.StoreId == 2).Assessment.Class);
    }

    [Fact]
    public async Task AssessDayAsync_NoPromotions_SavesAnEmptyDay()
    {
        var repository = new Mock<IPromoRepository>();
        repository.Setup(r => r.GetPromoCandidatesAsync(T, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        Assert.Equal(0, await new PromoAnalyzer(repository.Object).AssessDayAsync(T, CancellationToken.None));
        repository.Verify(r => r.SaveAssessmentsAsync(T, It.Is<IReadOnlyList<StoredPromoAssessment>>(a => a.Count == 0),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AssessDayAsync_WithoutRepository_Throws()
        => await Assert.ThrowsAsync<InvalidOperationException>(() => new PromoAnalyzer().AssessDayAsync(T, CancellationToken.None));
}

/// <summary>AssessDayAsync over a real PostgreSQL: what is assessed, what is replaced, and that search shows the class.</summary>
public sealed class AssessDayDatabaseTests : IAsyncLifetime
{
    private static readonly DateOnly T = new(2026, 12, 18);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private AuthTestFactory _factory = null!;
    private int _sc4Product, _sc4Store;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _factory = new AuthTestFactory(_postgres.GetConnectionString());
        _ = _factory.Server; // starts the app, which applies the migrations
        await Seed();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task AssessDayAsync_SavesOnlyTheDaysPromotionsAndReplacesOldRows()
    {
        var count = await InScope((IPromoAnalyzer analyzer) => analyzer.AssessDayAsync(T, CancellationToken.None));

        Assert.Equal(1, count);
        var rows = await InScope((AppDbContext db) => db.PromoAssessments.AsNoTracking().OrderBy(a => a.Day).ToListAsync());

        // The stale row of t is replaced; the row of another day stays.
        Assert.Equal(2, rows.Count);
        Assert.Equal(T.AddDays(-1), rows[0].Day);
        var sc4 = rows[1];
        Assert.Equal((_sc4Store, _sc4Product, T), (sc4.StoreId, sc4.ChainProductId, sc4.Day));
        Assert.Equal(2.08m, sc4.Current);
        Assert.Equal(2.00m, sc4.P30);
        Assert.Equal(-0.04m, sc4.Delta);
        Assert.True(sc4.H);
        Assert.Equal(PromoClass.Inflated, sc4.Class);
        Assert.NotNull(sc4.Z);

        // Running again for the same day gives the same rows.
        Assert.Equal(1, await InScope((IPromoAnalyzer analyzer) => analyzer.AssessDayAsync(T, CancellationToken.None)));
        Assert.Equal(2, await InScope((AppDbContext db) => db.PromoAssessments.CountAsync()));
    }

    [Fact]
    public async Task AfterAssessment_SearchShowsThePromoClass()
    {
        await InScope((IPromoAnalyzer analyzer) => analyzer.AssessDayAsync(T, CancellationToken.None));
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        var products = await client.GetFromJsonAsync<JsonElement>("/api/products?q=кафе");

        var offer = products.EnumerateArray().SelectMany(p => p.GetProperty("offers").EnumerateArray())
            .Single(o => o.GetProperty("storeId").GetInt32() == _sc4Store);
        Assert.Equal("Inflated", offer.GetProperty("promoClass").GetString());
        Assert.True(offer.GetProperty("isTestData").GetBoolean());
    }

    private async Task<TResult> InScope<TService, TResult>(Func<TService, Task<TResult>> action) where TService : notnull
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private async Task Seed()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var coffee = new CanonicalProductEntity { DisplayName = "Кафе", Category = 1, Unit = "оп" };
        ChainEntity test = new() { Name = "Тестова_100000003", IsTest = true },
            regular = new() { Name = "Редовна_100000004" }, late = new() { Name = "Късна_100000005" };
        db.AddRange(coffee, test, regular, late);
        await db.SaveChangesAsync();

        StoreEntity Store(ChainEntity chain) => new() { ChainId = chain.Id, KzpObjectName = "Обект", Address = "", Ekatte = "68134" };
        ChainProductEntity Product(ChainEntity chain, string name) =>
            new() { ChainId = chain.Id, Code = name, Name = name, Category = 1, CanonicalId = coffee.Id };
        StoreEntity sc4Store = Store(test), otherStore = Store(regular), lateStore = Store(late);
        ChainProductEntity sc4 = Product(test, "Кафе тест"), plain = Product(regular, "Кафе редовно"),
            ended = Product(regular, "Кафе свършила промоция"), notImported = Product(late, "Кафе невнесено");
        db.AddRange(sc4Store, otherStore, lateStore, sc4, plain, ended, notImported);
        await db.SaveChangesAsync();
        (_sc4Product, _sc4Store) = (sc4.Id, sc4Store.Id);

        db.PriceIntervals.AddRange(
            // СЦ-4: 30 days at 2,00 €, 7 days at 2,60 €, on t the promotion 2,08 €.
            new() { StoreId = sc4Store.Id, ChainProductId = sc4.Id, FromDay = T.AddDays(-37), ToDay = T.AddDays(-8), Retail = 2.00m },
            new() { StoreId = sc4Store.Id, ChainProductId = sc4.Id, FromDay = T.AddDays(-7), ToDay = T.AddDays(-1), Retail = 2.60m },
            new() { StoreId = sc4Store.Id, ChainProductId = sc4.Id, FromDay = T, Retail = 2.60m, Promo = 2.08m },
            // Not in promotion.
            new() { StoreId = otherStore.Id, ChainProductId = plain.Id, FromDay = T.AddDays(-37), Retail = 3.00m },
            // The promotion ended the day before.
            new() { StoreId = otherStore.Id, ChainProductId = ended.Id, FromDay = T.AddDays(-5), ToDay = T.AddDays(-1), Retail = 3.00m, Promo = 2.50m },
            new() { StoreId = otherStore.Id, ChainProductId = ended.Id, FromDay = T, Retail = 3.00m },
            // In promotion, but its chain was not imported on t (its prices stay in force, FR-03).
            new() { StoreId = lateStore.Id, ChainProductId = notImported.Id, FromDay = T.AddDays(-10), Retail = 3.00m, Promo = 2.00m });

        for (var d = T.AddDays(-37); d <= T; d = d.AddDays(1))
        {
            db.ChainImportDays.Add(new ChainImportDayEntity { ChainId = test.Id, Day = d, Rows = 1 });
            db.ChainImportDays.Add(new ChainImportDayEntity { ChainId = regular.Id, Day = d, Rows = 1 });
            if (d < T)
                db.ChainImportDays.Add(new ChainImportDayEntity { ChainId = late.Id, Day = d, Rows = 1 });
        }

        db.PromoAssessments.AddRange(
            // A stale row for t (the promotion has ended) and a row of the day before, which must stay.
            new() { StoreId = otherStore.Id, ChainProductId = ended.Id, Day = T, Current = 2.50m, Class = PromoClass.Real },
            new() { StoreId = otherStore.Id, ChainProductId = ended.Id, Day = T.AddDays(-1), Current = 2.50m, Class = PromoClass.Real });
        await db.SaveChangesAsync();
    }
}
