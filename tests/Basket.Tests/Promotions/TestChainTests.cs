using System.Net.Http.Json;
using System.Text.Json;
using Basket.Domain.Models;
using Basket.Domain.Promotions;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.TestData;
using Basket.Tests.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Promotions;

/// <summary>The labelled test set: every case gets the class it is named after (СЦ-4, КП-2).</summary>
public class TestChainCasesTests
{
    private static readonly DateOnly E = new(2026, 12, 19);
    private readonly PromoAnalyzer _analyzer = new();

    public static TheoryData<int> CaseIndexes()
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < TestChainCases.All.Count; i++)
            data.Add(i);
        return data;
    }

    private static PriceHistorySource Source(TestChainCases.Case testCase) => new(true,
        TestChainCases.Intervals(testCase, E),
        Enumerable.Range(0, TestChainCases.HistoryDays + 1).Select(k => E.AddDays(-k)).Order().ToList());

    [Theory]
    [MemberData(nameof(CaseIndexes))]
    public void EveryCase_GetsItsExpectedClass(int index)
    {
        var testCase = TestChainCases.All[index];

        var history = PriceHistoryReport.Build(Source(testCase), 60, _analyzer);

        Assert.Equal(testCase.Expected?.ToString(), history.PromoClass);
        Assert.True(history.IsTestData);
    }

    [Fact]
    public void Sc4_HasTheNumbersOfTheSpecification()
    {
        var h = PriceHistoryReport.Build(Source(TestChainCases.All[0]), 60, _analyzer);

        Assert.Equal(2.00m, h.P30);
        Assert.Equal(-0.04m, h.Delta);
        Assert.True(h.H);
        Assert.Equal([new DayRange(E.AddDays(-7), E.AddDays(-1))], h.InflatedPeriods);
        Assert.Equal(38, h.Points.Count); // 30 + 7 days and E
    }

    [Fact]
    public void FifthDayCase_StartsFourDaysBeforeE()
        => Assert.Equal(E.AddDays(-4),
            PriceHistoryReport.Build(Source(TestChainCases.All.Single(c => c.Name.Contains("петия"))), 60, _analyzer).PromoStart);

    [Fact]
    public void JumpCase_ShowsAnAnomaly()
        => Assert.Contains(E.AddDays(-10),
            PriceHistoryReport.Build(Source(TestChainCases.All.Single(c => c.Name.Contains("скок"))), 60, _analyzer).Anomalies);

    [Fact]
    public void Intervals_JoinEqualDaysAndSkipDaysNotOffered()
    {
        var sc4 = TestChainCases.Intervals(TestChainCases.All[0], E);
        Assert.Equal(
        [
            new PriceIntervalRow(E.AddDays(-37), E.AddDays(-8), 2.00m, null),
            new PriceIntervalRow(E.AddDays(-7), E.AddDays(-1), 2.60m, null),
            new PriceIntervalRow(E, null, 2.60m, 2.08m),
        ], sc4);

        // Two days not offered split the history into two intervals.
        var gaps = TestChainCases.Intervals(TestChainCases.All.Single(c => c.Name.Contains("2 дни")), E);
        Assert.Equal(E.AddDays(-12), gaps[0].ToDay);
        Assert.Equal(E.AddDays(-9), gaps[1].FromDay);
    }

    [Fact]
    public void PromotionalPrices_AreBelowRetail()
    {
        // Otherwise the import validation would treat them as "no promotion" (FR-02).
        foreach (var testCase in TestChainCases.All)
            foreach (var interval in TestChainCases.Intervals(testCase, E))
                Assert.True(interval.Promo is null || interval.Promo < interval.Retail, testCase.Name);
    }
}

/// <summary>Loading the test chain into a real PostgreSQL and seeing it through the API.</summary>
public sealed class TestChainSeederTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private AuthTestFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _factory = new AuthTestFactory(_postgres.GetConnectionString());
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private async Task<T> InScope<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    [Fact]
    public async Task Seed_LoadsOnceAndAssessesEveryPromotion()
    {
        Assert.True(await InScope(sp => sp.GetRequiredService<TestChainSeeder>().SeedAsync(CancellationToken.None)));
        Assert.False(await InScope(sp => sp.GetRequiredService<TestChainSeeder>().SeedAsync(CancellationToken.None)));

        var classes = await InScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            return await (from a in db.PromoAssessments
                          join p in db.ChainProducts on a.ChainProductId equals p.Id
                          select new { p.Name, a.Class }).ToDictionaryAsync(x => x.Name, x => x.Class);
        });

        var promotions = TestChainCases.All.Where(c => c.Expected is not null).ToList();
        Assert.Equal(promotions.Count, classes.Count);
        Assert.All(promotions, c => Assert.Equal(c.Expected, classes[c.Name]));
    }

    [Fact]
    public async Task TestChain_IsShownAsTestDataAndDoesNotCountAsRealPrices()
    {
        await InScope(sp => sp.GetRequiredService<TestChainSeeder>().SeedAsync(CancellationToken.None));

        // Search: the СЦ-4 product with its class and the test label.
        var product = Assert.Single((await _client.GetFromJsonAsync<JsonElement>("/api/products?q=ТЕСТ кафе")).EnumerateArray());
        var offer = Assert.Single(product.GetProperty("offers").EnumerateArray());
        Assert.Equal("Inflated", offer.GetProperty("promoClass").GetString());
        Assert.True(offer.GetProperty("isTestData").GetBoolean());

        // History of the same offer.
        var history = await _client.GetFromJsonAsync<JsonElement>(
            $"/api/chain-products/{offer.GetProperty("chainProductId").GetInt32()}/history?storeId={offer.GetProperty("storeId").GetInt32()}");
        Assert.Equal("Inflated", history.GetProperty("promoClass").GetString());
        Assert.Equal(-0.04m, history.GetProperty("delta").GetDecimal());
        Assert.True(history.GetProperty("isTestData").GetBoolean());

        // Status: there are no real prices yet, so there is no prices date.
        var status = await _client.GetFromJsonAsync<JsonElement>("/api/status");
        Assert.Equal(JsonValueKind.Null, status.GetProperty("pricesDate").ValueKind);
        Assert.Equal(0, status.GetProperty("staleChains").GetInt32());
    }
}
