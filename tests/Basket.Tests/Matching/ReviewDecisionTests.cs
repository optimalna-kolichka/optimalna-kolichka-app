using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Basket.Tests.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Matching;

/// <summary>Опашката за ръчна проверка и решенията по нея (FR-10, т. 5.2.3).</summary>
public sealed class ReviewDecisionTests(ReviewFixture fixture) : IClassFixture<ReviewFixture>
{
    [Fact]
    public async Task Confirming_moves_all_members_to_the_older_group()
    {
        var (older, newer) = (await Group("Мляко"), await Group("Прясно мляко", "л"));
        var a = await Product(newer, "Прясно мляко 1 л", 1);
        var mate = await Product(newer, "Пр. мляко 1 л", 1);
        var b = await Product(older, "Мляко");
        var review = await Review(a, b);

        var response = await Decide(review, confirm: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Confirmed", (await Json(response)).GetProperty("status").GetString());
        await fixture.InDb(async db =>
        {
            Assert.All(await db.ChainProducts.Where(p => p.Id == a || p.Id == b || p.Id == mate).ToListAsync(),
                p => Assert.Equal(older, p.CanonicalId));
            Assert.False(await db.CanonicalProducts.AnyAsync(c => c.Id == newer));
            // Запазеният беше „оп“; вече има член с разпознато количество.
            Assert.Equal("л", (await db.CanonicalProducts.SingleAsync(c => c.Id == older)).Unit.TrimEnd());
            var row = await db.MatchReviews.SingleAsync(r => r.Id == review);
            Assert.Equal((MatchReviewStatus.Confirmed, fixture.AdminId), (row.Status, row.DecidedBy));
            Assert.NotNull(row.DecidedAt);
        });
    }

    [Fact]
    public async Task Rejecting_keeps_the_groups_and_a_decided_pair_cannot_be_decided_again()
    {
        var (first, second) = (await Group("А"), await Group("Б"));
        var review = await Review(await Product(first, "А"), await Product(second, "Б"));

        Assert.Equal("Rejected", (await Json(await Decide(review, confirm: false))).GetProperty("status").GetString());
        await AssertConflict(await Decide(review, confirm: true), second);
    }

    [Fact]
    public async Task Different_barcodes_cannot_be_merged()
    {
        var (first, second) = (await Group("А"), await Group("Б"));
        // Баркодовете са на други членове, а не на самата двойка.
        await Product(first, "А1", gtin: "3800000000010");
        await Product(second, "Б1", gtin: "3800000000027");
        await AssertConflict(await Decide(await Review(await Product(first, "А"), await Product(second, "Б")), true), second);
    }

    [Fact]
    public async Task Different_units_cannot_be_merged()
    {
        var (first, second) = (await Group("А"), await Group("Б"));
        await Product(first, "А1", 1, "кг");
        await Product(second, "Б1", 1);
        await AssertConflict(await Decide(await Review(await Product(first, "А"), await Product(second, "Б")), true), second);
    }

    [Fact]
    public async Task Rejected_pair_between_the_groups_blocks_the_merge()
    {
        var (first, second) = (await Group("А"), await Group("Б"));
        await Review(await Product(first, "А1"), await Product(second, "Б1"), MatchReviewStatus.Rejected);
        await AssertConflict(await Decide(await Review(await Product(first, "А"), await Product(second, "Б")), true), second);
    }

    [Fact]
    public async Task Pair_already_in_one_group_can_be_confirmed_but_not_rejected()
    {
        var group = await Group("А");
        var review = await Review(await Product(group, "А"), await Product(group, "Б"));

        await AssertConflict(await Decide(review, confirm: false), group);
        Assert.Equal(HttpStatusCode.OK, (await Decide(review, confirm: true)).StatusCode);
    }

    [Fact]
    public async Task List_items_follow_the_merged_group()
    {
        var (older, newer) = (await Group("Мляко", "л"), await Group("Прясно мляко", "л"));
        var a = await Product(older, "Мляко 1 л", 1);
        var b = await Product(newer, "Прясно мляко 0,5 л", 0.5m);
        var unknown = await Product(newer, "Прясно мляко");

        var onlyOld = await List((newer, null, 3));
        var duplicate = await List((older, null, 2), (newer, null, 3));
        var withProducts = await List((older, null, 2), (null, b, 4), (null, unknown, 5));
        var onlyProducts = await List((null, a, 1), (null, b, 1));
        var before = await Versions(onlyOld, duplicate, withProducts, onlyProducts);

        Assert.Equal(HttpStatusCode.OK, (await Decide(await Review(a, b), true)).StatusCode);

        Assert.Equal([(older, null, 3m)], await Items(onlyOld));
        Assert.Equal([(older, null, 5m)], await Items(duplicate));
        // 2 л + 4 опаковки по 0,5 л; опаковките без количество се махат.
        Assert.Equal([(older, null, 4m)], await Items(withProducts));
        // Два конкретни продукта от един общ са позволени (FR-11).
        Assert.Equal([(null, a, 1m), (null, b, 1m)], await Items(onlyProducts));

        var after = await Versions(onlyOld, duplicate, withProducts, onlyProducts);
        Assert.Equal([true, true, true, false], before.Zip(after, (x, y) => x != y));
    }

    [Fact]
    public async Task Queue_is_filtered_by_status_and_shows_both_products()
    {
        var (first, second) = (await Group("А"), await Group("Б"));
        var (a, b) = (await Product(first, "Айран 0.5 л", 0.5m), await Product(second, "Бира"));
        var pending = await Review(a, b, sim: 0.799m);
        var rejected = await Review(a, await Product(second, "Боза"), MatchReviewStatus.Rejected);

        var queue = (await fixture.Client.GetFromJsonAsync<JsonElement>("/api/admin/match-reviews?status=Pending"))
            .EnumerateArray().ToList();

        Assert.DoesNotContain(queue, r => r.GetProperty("id").GetInt32() == rejected);
        var row = queue.Single(r => r.GetProperty("id").GetInt32() == pending);
        Assert.Equal(0.799m, row.GetProperty("sim").GetDecimal());
        Assert.Equal("Pending", row.GetProperty("status").GetString());
        var product = row.GetProperty("a");
        Assert.Equal(("Айран 0.5 л", 0.5m, "л"), (product.GetProperty("name").GetString(),
            product.GetProperty("qty").GetDecimal(), product.GetProperty("unit").GetString()));
        Assert.StartsWith("Верига", product.GetProperty("chain").GetString());
        Assert.DoesNotContain("_", product.GetProperty("chain").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("b").GetProperty("qty").ValueKind);
    }

    [Fact]
    public async Task Unknown_review_is_404_missing_decision_is_400_and_visitor_is_401()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Decide(999_999, true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Post("/api/admin/match-reviews/1", new { })).StatusCode);
        using var visitor = fixture.NewClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/admin/match-reviews")).StatusCode);
    }

    private Task<HttpResponseMessage> Decide(int review, bool confirm)
        => fixture.Post($"/api/admin/match-reviews/{review}", new { confirm });

    private static async Task<JsonElement> Json(HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<JsonElement>();

    private async Task AssertConflict(HttpResponseMessage response, int groupStillThere)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("MERGE_CONFLICT", body.GetProperty("errorCode").GetString());
        Assert.NotEmpty(body.GetProperty("title").GetString()!);
        await fixture.InDb(async db => Assert.True(await db.CanonicalProducts.AnyAsync(c => c.Id == groupStillThere)));
    }

    private Task<int> Group(string name, string unit = "оп")
        => Add(new CanonicalProductEntity { DisplayName = name, Category = 1, Unit = unit }, g => g.Id);

    private async Task<int> Product(int group, string name, decimal? qty = null, string unit = "л", string? gtin = null)
    {
        var n = fixture.Next();
        var chain = await Add(new ChainEntity { Name = $"Верига {n}_{100000000 + n}" }, c => c.Id);
        return await Add(new ChainProductEntity
        {
            ChainId = chain, Code = "1", Name = name, Category = 1, CanonicalId = group,
            Qty = qty, Unit = qty is null ? null : unit, Gtin = gtin,
        }, p => p.Id);
    }

    private Task<int> Review(int a, int b, MatchReviewStatus status = MatchReviewStatus.Pending, decimal sim = 0.7m)
        => Add(new MatchReviewEntity { ProductAId = Math.Min(a, b), ProductBId = Math.Max(a, b), Sim = sim, Status = status }, r => r.Id);

    private Task<int> List(params (int? Canonical, int? Product, decimal Qty)[] items) => Add(new ShoppingListEntity
    {
        OwnerId = fixture.AdminId, Name = "Списък",
        Items = items.Select(i => new ShoppingListItemEntity
            { CanonicalId = i.Canonical, ChainProductId = i.Product, AnyEquivalent = i.Canonical is not null, Qty = i.Qty }).ToList(),
    }, l => l.Id);

    private async Task<int> Add<T>(T entity, Func<T, int> id) where T : class
    {
        await fixture.InDb(async db => { db.Add(entity); await db.SaveChangesAsync(); });
        return id(entity);
    }

    private async Task<List<(int?, int?, decimal)>> Items(int list)
    {
        List<(int?, int?, decimal)> result = [];
        await fixture.InDb(async db => result = (await db.ShoppingListItems.Where(i => i.ListId == list).OrderBy(i => i.Id).ToListAsync())
            .ConvertAll(i => (i.CanonicalId, i.ChainProductId, i.Qty)));
        return result;
    }

    private async Task<List<uint>> Versions(params int[] lists)
    {
        List<uint> result = [];
        await fixture.InDb(async db =>
        {
            foreach (var id in lists)
                result.Add((await db.ShoppingLists.SingleAsync(l => l.Id == id)).Version);
        });
        return result;
    }
}

/// <summary>Приложението с една база и влязъл администратор.</summary>
public sealed class ReviewFixture : IAsyncLifetime
{
    private const string Password = "StrongPassword123!";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private AuthTestFactory _factory = null!;
    private int _next;

    public HttpClient Client { get; private set; } = null!;
    public string AdminId { get; private set; } = "";

    public int Next() => Interlocked.Increment(ref _next);

    public HttpClient NewClient()
        => _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _factory = new AuthTestFactory(_postgres.GetConnectionString());
        Client = NewClient();

        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var admin = new IdentityUser("reviewer"); // „admin“ се създава при стартиране (InitialAdmin)
        Assert.True((await users.CreateAsync(admin, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        AdminId = admin.Id;
        Assert.Equal(HttpStatusCode.NoContent,
            (await Post("/api/auth/login", new { userName = "reviewer", password = Password })).StatusCode);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    public async Task<HttpResponseMessage> Post(string url, object body)
    {
        // Токенът се сменя след вход, затова се взема преди всяка заявка.
        var probe = await Client.GetAsync("/__csrf-token-probe");
        var token = probe.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN="))
            .Split(';')[0]["XSRF-TOKEN=".Length..];
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", token);
        return await Client.SendAsync(request);
    }

    public async Task InDb(Func<AppDbContext, Task> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
