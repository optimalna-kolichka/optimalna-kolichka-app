using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Basket.Infrastructure.TestData;

/// <summary>
/// Loads the labelled test chain once (specification 4.2, architecture 5.1 and 6). Its data is marked IsTest:
/// it is not in the price snapshot, the candidate stores, the completeness check or the freshness status,
/// and search and the price history show it as test data.
/// </summary>
public sealed class TestChainSeeder(AppDbContext db, IPromoAnalyzer analyzer, TimeProvider time, ILogger<TestChainSeeder> logger)
{
    /// <summary>The chain name ends with "_" and a 9-digit EIK, as the names of the KZP files.</summary>
    public const string ChainName = "Тестова верига_999999999";

    /// <summary>Loads the chain if it is not there yet. Returns false when it already exists.</summary>
    public async Task<bool> SeedAsync(CancellationToken ct)
    {
        if (await db.Chains.AnyAsync(c => c.Name == ChainName, ct))
            return false;

        var end = await LastDayAsync(ct);
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var chain = new ChainEntity { Name = ChainName, IsTest = true };
            db.Chains.Add(chain);
            await db.SaveChangesAsync(ct);

            // Coordinates are set so the store is not geocoded; test chains are never candidate stores.
            var store = new StoreEntity
            {
                ChainId = chain.Id,
                KzpObjectName = "Тестов обект",
                Address = "ул. Тестова 1, София",
                Ekatte = "68134",
                Lat = 42.6977,
                Lon = 23.3219,
                GeoStatus = GeoStatus.Found,
            };
            db.Stores.Add(store);

            // Each product has its own common product, so it is not matched with real products.
            var products = new List<(TestChainCases.Case Case, ChainProductEntity Product)>();
            for (var i = 0; i < TestChainCases.All.Count; i++)
            {
                var testCase = TestChainCases.All[i];
                var group = new CanonicalProductEntity { DisplayName = testCase.Name, Category = 1, Unit = "оп" };
                var product = new ChainProductEntity
                {
                    ChainId = chain.Id,
                    Code = $"TEST-{i + 1:00}",
                    Name = testCase.Name,
                    Category = 1,
                };
                db.Add(group);
                db.Add(product);
                await db.SaveChangesAsync(ct);
                product.CanonicalId = group.Id;
                products.Add((testCase, product));
            }
            await db.SaveChangesAsync(ct);

            foreach (var (testCase, product) in products)
                db.PriceIntervals.AddRange(TestChainCases.Intervals(testCase, end).Select(i => new PriceIntervalEntity
                {
                    StoreId = store.Id,
                    ChainProductId = product.Id,
                    FromDay = i.FromDay,
                    ToDay = i.ToDay,
                    Retail = i.Retail,
                    Promo = i.Promo,
                }));

            for (var k = TestChainCases.HistoryDays; k >= 0; k--)
                db.ChainImportDays.Add(new ChainImportDayEntity { ChainId = chain.Id, Day = end.AddDays(-k), Rows = products.Count });

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();

        // The promotions are assessed as after an import of the day E.
        var assessed = await analyzer.AssessDayAsync(end, ct);
        logger.LogInformation("Test chain loaded: {Products} products until {Day}; {Assessed} promotions assessed.",
            TestChainCases.All.Count, end, assessed);
        return true;
    }

    /// <summary>The last day of real prices, or yesterday in Sofia before the first import.</summary>
    private async Task<DateOnly> LastDayAsync(CancellationToken ct)
    {
        var lastReal = await (from d in db.ChainImportDays
                              join c in db.Chains on d.ChainId equals c.Id
                              where !c.IsTest
                              select (DateOnly?)d.Day).MaxAsync(ct);
        if (lastReal is { } day)
            return day;

        var sofia = TimeZoneInfo.FindSystemTimeZoneById("Europe/Sofia");
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), sofia).DateTime).AddDays(-1);
    }
}
