using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Basket.Tests.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Lists;

/// <summary>HTTP, Identity, CSRF, истински PostgreSQL и сценарий СЦ-6.</summary>
public sealed class ShoppingListsApiTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _database =
        new PostgreSqlBuilder("postgres:16-alpine").Build();
    private AuthTestFactory _factory = null!;

    public async Task InitializeAsync()
    {
        await _database.StartAsync();
        _factory = new AuthTestFactory(_database.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        _factory?.Dispose();
        await _database.DisposeAsync();
    }

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = true,
        AllowAutoRedirect = false
    });

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string url, object? body = null)
    {
        using var probe = await client.GetAsync("/api/status");
        probe.EnsureSuccessStatusCode();

        var cookie = probe.Headers.GetValues("Set-Cookie")
            .Single(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal));
        var token = Uri.UnescapeDataString(cookie.Split(';')[0]["XSRF-TOKEN=".Length..]);

        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-CSRF-TOKEN", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    private async Task<HttpClient> RegisterAsync(string name)
    {
        var client = Client();
        using var response = await SendAsync(client, HttpMethod.Post, "/api/auth/register",
            new { userName = name, email = name + "@example.test", password = "StrongPassword123!" });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return client;
    }

    private static async Task<ShoppingListDto> ReadListAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ShoppingListDto>())!;
    }

    private static async Task<ShoppingListDto> CreateAsync(HttpClient client, string name = "Пазар")
    {
        using var response = await SendAsync(client, HttpMethod.Post, "/api/lists", new { name });
        return await ReadListAsync(response);
    }

    private static async Task<ShoppingListDto> GetAsync(HttpClient client, int id)
    {
        using var response = await client.GetAsync($"/api/lists/{id}");
        return await ReadListAsync(response);
    }

    private static async Task<string> InviteAsync(HttpClient owner, int id, string userName)
    {
        using var response = await SendAsync(owner, HttpMethod.Post, $"/api/lists/{id}/members", new { userName });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var member = result.RootElement.GetProperty("members").EnumerateArray()
            .Single(m => m.GetProperty("userName").GetString()!.Equals(userName, StringComparison.OrdinalIgnoreCase));
        return member.GetProperty("userId").GetString()!;
    }

    private async Task<int> AddCanonicalAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var product = new CanonicalProductEntity { DisplayName = "Мляко", Category = 1, Unit = "л" };
        db.CanonicalProducts.Add(product);
        await db.SaveChangesAsync();
        return product.Id;
    }

    [Fact]
    public async Task AnonymousUser_CannotReadLists()
    {
        using var client = Client();
        using var response = await client.GetAsync("/api/lists");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CrudSharingAndPermissions()
    {
        using var owner = await RegisterAsync("owner");
        using var member = await RegisterAsync("member");
        using var stranger = await RegisterAsync("stranger");

        using (var noCsrf = await owner.PostAsJsonAsync("/api/lists", new { name = "Без токен" }))
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);

        var created = await CreateAsync(owner);
        var ownerDto = Assert.Single(created.Members);
        Assert.True(ownerDto.IsOwner);
        Assert.Empty(created.Items);

        using (var foreign = await stranger.GetAsync($"/api/lists/{created.Id}"))
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Empty((await stranger.GetFromJsonAsync<ShoppingListSummary[]>("/api/lists"))!);

        var memberId = await InviteAsync(owner, created.Id, "MEMBER");
        var shared = await GetAsync(member, created.Id);
        Assert.Equal(created.Id, shared.Id);
        Assert.Equal(2, shared.Members.Count);
        Assert.Single(shared.Members.Where(m => m.IsOwner));

        var summary = Assert.Single((await member.GetFromJsonAsync<ShoppingListSummary[]>("/api/lists"))!);
        Assert.False(summary.IsOwner);
        Assert.Equal(created.Id, summary.Id);

        using (var forbidden = await SendAsync(member, HttpMethod.Delete, $"/api/lists/{created.Id}"))
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using (var forbidden = await SendAsync(member, HttpMethod.Post, $"/api/lists/{created.Id}/members", new { userName = "stranger" }))
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using (var forbidden = await SendAsync(owner, HttpMethod.Delete, $"/api/lists/{created.Id}/members/{ownerDto.UserId}"))
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using (var update = await SendAsync(member, HttpMethod.Put, $"/api/lists/{created.Id}",
            new { name = "Променен", items = Array.Empty<ShoppingListItemDto>(), version = shared.Version }))
            Assert.Equal("Променен", (await ReadListAsync(update)).Name);

        // Самият член напуска. След това членството вече не дава достъп.
        using (var leave = await SendAsync(member, HttpMethod.Delete, $"/api/lists/{created.Id}/members/{memberId}"))
        {
            Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
            using var json = JsonDocument.Parse(await leave.Content.ReadAsStringAsync());
            Assert.Equal(0, json.RootElement.GetProperty("members").GetArrayLength());
        }
        using (var foreign = await member.GetAsync($"/api/lists/{created.Id}"))
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        using (var delete = await SendAsync(owner, HttpMethod.Delete, $"/api/lists/{created.Id}"))
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        using (var missing = await owner.GetAsync($"/api/lists/{created.Id}"))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task SC6_ConcurrentItemOnlyUpdates_OneWins_AndOtherGets409()
    {
        using var owner = await RegisterAsync("owner");
        using var member = await RegisterAsync("member");
        var productId = await AddCanonicalAsync();
        var list = await CreateAsync(owner);
        await InviteAsync(owner, list.Id, "member");

        var first = await GetAsync(owner, list.Id);
        var second = await GetAsync(member, list.Id);
        Assert.Equal(first.Version, second.Version);

        object Body(decimal qty, uint version) => new
        {
            name = list.Name,
            items = new ShoppingListItemDto[] { new(productId, null, true, qty) },
            version
        };

        // Два HTTP клиента с различни cookie сесии и една версия.
        var results = await Task.WhenAll(
            SendAsync(owner, HttpMethod.Put, $"/api/lists/{list.Id}", Body(1.25m, first.Version)),
            SendAsync(member, HttpMethod.Put, $"/api/lists/{list.Id}", Body(2m, second.Version)));

        using var a = results[0];
        using var b = results[1];
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var winner = await ReadListAsync(results.Single(r => r.StatusCode == HttpStatusCode.OK));
        var actual = await GetAsync(owner, list.Id);
        Assert.NotEqual(first.Version, actual.Version);
        Assert.Equal(winner.Version, actual.Version);
        Assert.Equal(Assert.Single(winner.Items), Assert.Single(actual.Items));

        var loser = results.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        using var problem = JsonDocument.Parse(await loser.Content.ReadAsStringAsync());
        Assert.Equal("LIST_CONFLICT", problem.RootElement.GetProperty("errorCode").GetString());
        var current = problem.RootElement.GetProperty("current")
            .Deserialize<ShoppingListDto>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(actual.Version, current.Version);
        Assert.Equal(Assert.Single(actual.Items), Assert.Single(current.Items));

        var retryClient = a.StatusCode == HttpStatusCode.Conflict ? owner : member;
        var intendedQty = a.StatusCode == HttpStatusCode.Conflict ? 1.25m : 2m;
        using var retry = await SendAsync(retryClient, HttpMethod.Put, $"/api/lists/{list.Id}",
            Body(intendedQty, current.Version));
        var reapplied = await ReadListAsync(retry);
        Assert.NotEqual(current.Version, reapplied.Version);
        Assert.Equal(intendedQty, Assert.Single(reapplied.Items).Qty);
    }

    [Fact]
    public async Task RepositoryGuard_TwoWritersWithSameVersion_CannotBothWrite()
    {
        using var client = await RegisterAsync("owner");
        var list = await CreateAsync(client);
        var ownerId = Assert.Single(list.Members).UserId;

        // Два отделни DbContext-а. Извикваме директно слоя за запис,
        // без предварителната проверка в ShoppingListService.
        async Task<ShoppingListDto?> WriteAsync(string name)
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IShoppingListStore>();
            try
            {
                return await store.UpdateAsync(list.Id, ownerId, new UpdateListCommand(name, []),
                    list.Version, CancellationToken.None);
            }
            catch (ConcurrencyConflictException conflict)
            {
                Assert.NotEqual(list.Version, conflict.Current.Version);
                return null;
            }
        }

        var writes = await Task.WhenAll(WriteAsync("Първа промяна"), WriteAsync("Втора промяна"));
        var winner = Assert.Single(writes.Where(x => x is not null))!;
        var actual = await GetAsync(client, list.Id);
        Assert.Equal(winner.Name, actual.Name);
        Assert.Equal(winner.Version, actual.Version);
    }

    [Fact]
    public async Task ReadItems_UsesCatalogNamesAndUnits_NotClientLabels()
    {
        using var owner = await RegisterAsync("owner");
        var milkId = await AddCanonicalAsync();
        int breadId;
        int breadGroupId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var chain = new ChainEntity { Name = "Верига_123456789" };
            var breadGroup = new CanonicalProductEntity { DisplayName = "Хляб", Category = 1, Unit = "кг" };
            db.Chains.Add(chain);
            db.CanonicalProducts.Add(breadGroup);
            await db.SaveChangesAsync();
            var bread = new ChainProductEntity { ChainId = chain.Id, CanonicalId = breadGroup.Id,
                Name = "Хляб 500 г", Code = "test-bread", Category = 1, Qty = .5m, Unit = "кг" };
            db.ChainProducts.Add(bread);
            await db.SaveChangesAsync();
            breadId = bread.Id;
            breadGroupId = breadGroup.Id;
        }
        var created = await CreateAsync(owner);
        using var updated = await SendAsync(owner, HttpMethod.Put, $"/api/lists/{created.Id}", new
        {
            name = created.Name,
            version = created.Version,
            items = new ShoppingListItemDto[]
            {
                new(milkId, null, true, 1.5m) { ProductName = "Подменено", Unit = "оп" },
                new(null, breadId, false, 2) { ProductName = "Подменено", GroupId = milkId }
            }
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var read = await GetAsync(owner, created.Id);
        var milk = Assert.Single(read.Items.Where(i => i.AnyEquivalent));
        Assert.Equal("Мляко", milk.ProductName);
        Assert.Equal("л", milk.Unit);
        Assert.Equal<int?>(milkId, milk.GroupId);
        var breadItem = Assert.Single(read.Items.Where(i => !i.AnyEquivalent));
        Assert.Equal("Хляб 500 г", breadItem.ProductName);
        Assert.Equal("оп", breadItem.Unit);
        Assert.Equal<int?>(breadGroupId, breadItem.GroupId);
        Assert.Equal("Верига_123456789", breadItem.ChainName);
    }

    [Fact]
    public async Task InvalidItems_Return400_AndLeaveVersionUnchanged()
    {
        using var owner = await RegisterAsync("owner");
        var productId = await AddCanonicalAsync();
        var list = await CreateAsync(owner);
        var item = new ShoppingListItemDto(productId, null, true, 1);

        using var response = await SendAsync(owner, HttpMethod.Put, $"/api/lists/{list.Id}",
            new { name = list.Name, items = new[] { item, item }, version = list.Version });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("DUPLICATE_ITEM", json.RootElement.GetProperty("errorCode").GetString());

        var current = await GetAsync(owner, list.Id);
        Assert.Equal(list.Version, current.Version);
        Assert.Empty(current.Items);
    }
}
