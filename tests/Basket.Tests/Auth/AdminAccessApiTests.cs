using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Auth;

/// <summary>NFR-05: директен HTTP достъп до администрацията с отделни cookie сесии.</summary>
public sealed class AdminAccessApiTests : IAsyncLifetime
{
    // Само за временния Testcontainers PostgreSQL; не е парола на реален акаунт.
    private const string AdminPassword = "Admin-Test-2026!";
    private readonly PostgreSqlContainer _database =
        new PostgreSqlBuilder("postgres:16-alpine").Build();
    private AuthTestFactory _factory = null!;

    public async Task InitializeAsync()
    {
        await _database.StartAsync();
        _factory = new AuthTestFactory(_database.GetConnectionString(), AdminPassword);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = true,
        AllowAutoRedirect = false,
    });

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string path, object? body = null)
    {
        using var probe = await client.GetAsync("/api/status");
        probe.EnsureSuccessStatusCode();
        var cookie = probe.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal));
        var token = Uri.UnescapeDataString(cookie.Split(';')[0]["XSRF-TOKEN=".Length..]);
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-CSRF-TOKEN", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task AdminEndpoints_RejectGuestAndUser_AllowAdminWithCsrf()
    {
        using var guest = Client();
        using var user = Client();
        using var admin = Client();

        using (var registered = await SendAsync(user, HttpMethod.Post, "/api/auth/register",
            new { userName = "regular-user", email = "regular@example.test", password = "User-Test-2026!" }))
            Assert.Equal(HttpStatusCode.NoContent, registered.StatusCode);

        using (var logged = await SendAsync(admin, HttpMethod.Post, "/api/auth/login",
            new { userName = "admin", password = AdminPassword }))
            Assert.Equal(HttpStatusCode.NoContent, logged.StatusCode);

        string[] readPaths =
        [
            "/api/admin/imports",
            "/api/admin/match-reviews?status=Pending",
            "/api/admin/stores?geoStatus=2",
        ];
        foreach (var path in readPaths)
        {
            using var anonymous = await guest.GetAsync(path);
            using var forbidden = await user.GetAsync(path);
            using var allowed = await admin.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        // Заявките са с валиден CSRF за съответната сесия: отказът е заради ролята.
        var mutations = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Put, "/api/admin/settings/fuel-price", new { priceEur = 999m }),
            (HttpMethod.Post, "/api/admin/match-reviews/1", new { confirm = true }),
            (HttpMethod.Post, "/api/admin/imports/2026-12-15/retry", null),
        };
        var original = await guest.GetFromJsonAsync<JsonElement>("/api/settings/defaults");
        foreach (var (method, path, body) in mutations)
        {
            using var anonymous = await SendAsync(guest, method, path, body);
            using var forbidden = await SendAsync(user, method, path, body);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
        var unchanged = await guest.GetFromJsonAsync<JsonElement>("/api/settings/defaults");
        Assert.Equal(original.GetProperty("fuelPriceEur").GetDecimal(),
            unchanged.GetProperty("fuelPriceEur").GetDecimal());

        // Дори Admin не може да пише при липсващ CSRF header.
        using (var noCsrf = await admin.PutAsJsonAsync("/api/admin/settings/fuel-price", new { priceEur = 2m }))
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);

        using (var changed = await SendAsync(admin, HttpMethod.Put, "/api/admin/settings/fuel-price",
            new { priceEur = 1.47m }))
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var actual = await guest.GetFromJsonAsync<JsonElement>("/api/settings/defaults");
        Assert.Equal(1.47m, actual.GetProperty("fuelPriceEur").GetDecimal());
    }
}
